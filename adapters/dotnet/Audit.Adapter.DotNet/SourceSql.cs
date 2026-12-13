using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Audit.Adapter.DotNet;

/// <summary>
/// The string an expression stands for, as far as one file shows it: constants, joins, string.Format,
/// read-only fields, and what a local or StringBuilder has been given so far. The rest is a hole.
/// Statements are taken in the order written, whatever branch they are in, as the binary path does.
/// </summary>
sealed class SourceSql(SemanticModel model)
{
    const int Depth = 8, Longest = 20_000;
    static readonly string Hole = SqlText.Hole.ToString();

    readonly Dictionary<(ISymbol, int), string> _locals = new(new Key());

    sealed class Key : IEqualityComparer<(ISymbol Symbol, int At)>
    {
        public bool Equals((ISymbol Symbol, int At) a, (ISymbol Symbol, int At) b) =>
            a.At == b.At && SymbolEqualityComparer.Default.Equals(a.Symbol, b.Symbol);
        public int GetHashCode((ISymbol Symbol, int At) k) => HashCode.Combine(SymbolEqualityComparer.Default.GetHashCode(k.Symbol), k.At);
    }

    public string Value(ExpressionSyntax expression) => Value(expression, 0, null, null);

    /// <param name="self">A local being built up, and <paramref name="soFar"/> its value at this point.</param>
    string Value(ExpressionSyntax expression, int depth, ISymbol? self, string? soFar)
    {
        if (depth > Depth) return Hole;
        if (model.GetConstantValue(expression) is { HasValue: true, Value: { } constant }) return constant as string ?? Hole;

        string Of(ExpressionSyntax e) => Value(e, depth + 1, self, soFar);
        switch (expression)
        {
            case BinaryExpressionSyntax add when add.IsKind(SyntaxKind.AddExpression):
                // A long chain of '+' is one level, not one for each.
                return Cut(Value(add.Left, depth, self, soFar) + Of(add.Right));
            case ParenthesizedExpressionSyntax inner:
                return Of(inner.Expression);
            case InterpolatedStringExpressionSyntax text:
                return Cut(string.Concat(text.Contents.Select(c =>
                    c is InterpolatedStringTextSyntax plain ? plain.TextToken.ValueText : Of(((InterpolationSyntax)c).Expression))));
            case InvocationExpressionSyntax call:
                return Call(call, depth, self, soFar);
            case BaseObjectCreationExpressionSyntax created when IsBuilder(created):
                return First(created, Of);
            case IdentifierNameSyntax or MemberAccessExpressionSyntax:
                var symbol = model.GetSymbolInfo(expression).Symbol;
                if (self is not null && SymbolEqualityComparer.Default.Equals(symbol, self)) return soFar!;
                return symbol switch
                {
                    ILocalSymbol local when local.Type.SpecialType == SpecialType.System_String || local.Type.Name == "StringBuilder" =>
                        Local(local, expression.SpanStart, depth),
                    IFieldSymbol { IsReadOnly: true } field => Field(field, depth),
                    _ => Hole,
                };
            default:
                return Hole;
        }
    }

    string Call(InvocationExpressionSyntax call, int depth, ISymbol? self, string? soFar)
    {
        if (call.Expression is not MemberAccessExpressionSyntax access) return Hole;
        var arguments = call.ArgumentList.Arguments;
        var name = access.Name.Identifier.ValueText;
        var on = access.Expression.ToString();

        if (on is "string" or "String" or "System.String" && arguments.Count > 0)
        {
            if (name == "Format") return Value(arguments[0].Expression, depth + 1, self, soFar);
            if (name == "Concat") return Cut(string.Concat(arguments.Select(a => Value(a.Expression, depth + 1, self, soFar))));
        }

        // sb.ToString(), possibly after a chain of appends.
        if (name == "ToString" && arguments.Count == 0 && Root(access.Expression) is var root && IsBuilder(root))
            return Value(root, depth + 1, self, soFar);

        return Hole;
    }

    /// <summary>The builder an append chain starts from.</summary>
    static ExpressionSyntax Root(ExpressionSyntax expression)
    {
        while (expression is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access }
            && access.Name.Identifier.ValueText.StartsWith("Append", StringComparison.Ordinal))
            expression = access.Expression;
        return expression;
    }

    bool IsBuilder(ExpressionSyntax expression) => model.GetTypeInfo(expression).Type is { Name: "StringBuilder" };

    string First(BaseObjectCreationExpressionSyntax created, Func<ExpressionSyntax, string> value) =>
        created.ArgumentList?.Arguments.FirstOrDefault()?.Expression is { } start
            && model.GetTypeInfo(start).Type?.SpecialType == SpecialType.System_String
            ? value(start)
            : "";

    string Field(IFieldSymbol field, int depth) =>
        field.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() is VariableDeclaratorSyntax { Initializer.Value: { } value }
            && value.SyntaxTree == model.SyntaxTree
            ? Value(value, depth + 1, null, null)
            : Hole;

    /// <summary>What a local holds just before a position: its first value, then each change in turn.</summary>
    string Local(ILocalSymbol local, int before, int depth)
    {
        if (_locals.TryGetValue((local, before), out var known)) return known;
        if (depth > Depth
            || local.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() is not VariableDeclaratorSyntax declarator
            || declarator.SyntaxTree != model.SyntaxTree)
            return Hole;

        var scope = declarator.Ancestors().FirstOrDefault(a => a is BaseMethodDeclarationSyntax or AccessorDeclarationSyntax
            or LocalFunctionStatementSyntax or TypeDeclarationSyntax) ?? declarator.SyntaxTree.GetRoot();
        var builder = local.Type.Name == "StringBuilder";

        _locals[(local, before)] = Hole; // stops a cycle between two locals
        var value = declarator.Initializer?.Value is { } start ? Value(start, depth + 1, null, null) : "";

        foreach (var node in scope.DescendantNodes().Where(n => n.SpanStart > declarator.Span.End && n.SpanStart < before)
            .OrderBy(n => n is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax a } ? a.Name.SpanStart : n.SpanStart))
        {
            if (node is AssignmentExpressionSyntax assignment && Is(assignment.Left, local))
            {
                var right = Value(assignment.Right, depth + 1, local, value);
                value = assignment.IsKind(SyntaxKind.AddAssignmentExpression) ? value + right : right;
            }
            else if (builder && node is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access } call
                && access.Name.Identifier.ValueText.StartsWith("Append", StringComparison.Ordinal)
                && Is(Root(access.Expression), local))
            {
                if (call.ArgumentList.Arguments.FirstOrDefault()?.Expression is { } added)
                    value += Value(added, depth + 1, local, value);
                if (access.Name.Identifier.ValueText == "AppendLine") value += "\n";
            }

            value = Cut(value);
        }

        return _locals[(local, before)] = value;
    }

    bool Is(ExpressionSyntax expression, ILocalSymbol local) =>
        expression is IdentifierNameSyntax name && name.Identifier.ValueText == local.Name
        && SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(name).Symbol, local);

    static string Cut(string value) => value.Length > Longest ? value[..Longest] : value;
}
