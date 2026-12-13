using Microsoft.SqlServer.TransactSql.ScriptDom;

/// <summary>The same question, asked of Microsoft's T-SQL parser. It needs statements that parse.</summary>
static class Parser
{
    public static (List<Tokenizer.Use> Uses, bool Parsed) Tables(string sql)
    {
        var parser = new TSql170Parser(initialQuotedIdentifiers: true);
        sql = System.Text.RegularExpressions.Regex.Replace(sql, @"\{\d+[^{}]*\}", Tokenizer.Hole.ToString());
        sql = System.Text.RegularExpressions.Regex.Replace(sql, "\u0001(?=[A-Za-z])", "");
        var fragment = parser.Parse(new StringReader(sql.Replace(Tokenizer.Hole.ToString(), "@hole")), out var errors);
        var visitor = new Visitor();
        fragment?.Accept(visitor);
        return (visitor.Result(), errors.Count == 0);
    }

    sealed class Visitor : TSqlFragmentVisitor
    {
        readonly List<NamedTableReference> _reads = [];
        readonly List<TableReference> _targets = [];
        readonly List<string> _other = [];
        readonly List<Tokenizer.Use> _calls = [];
        readonly HashSet<string> _local = new(StringComparer.OrdinalIgnoreCase);

        public override void Visit(NamedTableReference node) => _reads.Add(node);
        public override void Visit(CommonTableExpression node) => _local.Add(node.ExpressionName.Value);
        public override void Visit(InsertSpecification node) => _targets.Add(node.Target);
        public override void Visit(UpdateSpecification node) => _targets.Add(node.Target);
        public override void Visit(DeleteSpecification node) => _targets.Add(node.Target);
        public override void Visit(MergeSpecification node) => _targets.Add(node.Target);
        public override void Visit(TruncateTableStatement node) => _other.Add(Name(node.TableName));
        public override void Visit(SelectStatement node) { if (node.Into is { } into) _other.Add(Name(into)); }
        public override void Visit(ExecutableProcedureReference node)
        {
            if (node.ProcedureReference?.ProcedureReference?.Name is { } name) _calls.Add(new("CALLS", Name(name)));
        }

        static string Name(SchemaObjectName name) => string.Join(".", name.Identifiers.Select(i => i.Value));

        public List<Tokenizer.Use> Result()
        {
            var written = new List<string>(_other);
            var targets = new HashSet<NamedTableReference>();
            foreach (var target in _targets.OfType<NamedTableReference>())
            {
                var name = Name(target.SchemaObject);
                var aliased = _reads.FirstOrDefault(r => r != target && r.Alias?.Value.Equals(name, StringComparison.OrdinalIgnoreCase) == true);
                written.Add(aliased is null ? name : Name(aliased.SchemaObject));
                targets.Add(target);
                if (aliased is not null) targets.Add(aliased);
            }

            var reads = _reads.Where(r => !targets.Contains(r)).Select(r => Name(r.SchemaObject));
            return reads.Select(n => new Tokenizer.Use("READS", n)).Concat(written.Select(n => new Tokenizer.Use("WRITES", n)))
                .Concat(_calls)
                .Where(u => !u.Table.StartsWith('#') && !u.Table.StartsWith('@') && !_local.Contains(u.Table)
                    && !u.Table.Equals("dual", StringComparison.OrdinalIgnoreCase))
                .Distinct().ToList();
        }
    }
}
