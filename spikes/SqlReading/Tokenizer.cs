/// <summary>
/// Table names from whole or partial SQL, by looking at the words around them. A part of the string
/// that is built at run time is passed in as <see cref="Hole"/>. A table of "?" means "used, name unknown".
/// </summary>
static class Tokenizer
{
    public const char Hole = '\u0001';

    public sealed record Use(string Op, string Table)
    {
        public override string ToString() => $"{Op}:{Table}";
    }

    sealed record Token(string Text, bool Name, bool Glued)
    {
        public bool Is(string word) => !Glued && Text.Equals(word, StringComparison.OrdinalIgnoreCase);
    }

    static readonly HashSet<string> Starts = new(StringComparer.OrdinalIgnoreCase)
        { "SELECT", "INSERT", "UPDATE", "DELETE", "MERGE", "TRUNCATE", "WITH", "EXEC", "EXECUTE", "BEGIN", "DECLARE", "IF", "SET" };

    /// <summary>Starts of a fragment. Only in capitals, or prose such as "from the list" would count.</summary>
    static readonly HashSet<string> Fragments = new(StringComparer.Ordinal)
        { "FROM", "JOIN", "INNER", "LEFT", "RIGHT", "FULL", "CROSS", "INTO", "UNION", "WHERE" };

    static readonly HashSet<string> Clause = new(StringComparer.OrdinalIgnoreCase)
    {
        "WHERE", "JOIN", "INNER", "LEFT", "RIGHT", "FULL", "CROSS", "OUTER", "ON", "GROUP", "ORDER", "HAVING", "UNION", "MINUS",
        "INTERSECT", "EXCEPT", "SET", "VALUES", "SELECT", "OUTPUT", "USING", "WHEN", "PIVOT", "UNPIVOT", "CONNECT", "START",
        "FOR", "OPTION", "OFFSET", "FETCH", "LIMIT", "DEFAULT", "WITH", "FROM", "INSERT", "UPDATE", "DELETE", "END", "ELSE",
    };

    static List<Token> Read(string sql)
    {
        var tokens = new List<Token>();
        var i = 0;
        var glued = false;
        while (i < sql.Length)
        {
            var c = sql[i];
            if (char.IsWhiteSpace(c)) { i++; glued = false; continue; }
            if (c == '-' && i + 1 < sql.Length && sql[i + 1] == '-') { while (i < sql.Length && sql[i] != '\n') i++; continue; }
            if (c == '/' && i + 1 < sql.Length && sql[i + 1] == '*')
            {
                var end = sql.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? sql.Length : end + 2;
                continue;
            }

            if (c == '\'')
            {
                var j = i + 1;
                while (j < sql.Length && sql[j] != '\'') j++;
                tokens.Add(new Token("'", false, false));
                i = j + 1;
            }
            else if (IsPart(c) || c is '[' or '"' or '`')
            {
                var text = new System.Text.StringBuilder();
                while (i < sql.Length)
                {
                    c = sql[i];
                    if (c is '[' or '"' or '`')
                    {
                        var close = sql.IndexOf(c == '[' ? ']' : c, i + 1);
                        if (close < 0) { i = sql.Length; break; }
                        text.Append(sql, i + 1, close - i - 1);
                        i = close + 1;
                    }
                    else if (IsPart(c) || c == '.') { text.Append(c); i++; }
                    else break;
                }

                tokens.Add(new Token(text.ToString(), true, glued));
            }
            else { tokens.Add(new Token(c.ToString(), false, false)); i++; }

            glued = false;
        }

        return tokens;

        static bool IsPart(char c) => char.IsLetterOrDigit(c) || c is '_' or '#' or '@' or ':' or '$' or Hole;
    }

    public static List<Use> Tables(string sql)
    {
        // string.Format places are parts set at run time.
        var t = Read(System.Text.RegularExpressions.Regex.Replace(sql, @"\{\d+(,[^{}]*)?(:[^{}]*)?\}", Hole.ToString()));
        var uses = new List<Use>();
        var first = t.FindIndex(x => x.Text != "(");
        if (first < 0 || !Starts.Contains(t[first].Text) && !Fragments.Contains(t[first].Text)) return uses;

        var local = new HashSet<string>(StringComparer.OrdinalIgnoreCase); // WITH names
        var aliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var calls = new Stack<bool>(); // whether each open bracket belongs to a function, so its FROM is not a clause

        for (var i = 0; i + 2 < t.Count; i++)
            if (t[i].Name && t[i + 1].Is("AS") && t[i + 2].Text == "(" && (i == first + 1 || t[i - 1].Text == ",")) local.Add(t[i].Text);

        for (var i = 0; i < t.Count; i++)
        {
            var x = t[i];
            if (x.Text == "(") { calls.Push(i > 0 && t[i - 1].Name && t[i - 1].Text.ToUpperInvariant() is "EXTRACT" or "TRIM" or "SUBSTRING"); continue; }
            if (x.Text == ")") { if (calls.Count > 0) calls.Pop(); continue; }
            if (!x.Name) continue;

            if (x.Is("FROM") && !(calls.Count > 0 && calls.Peek()))
            {
                if (i > 0 && t[i - 1].Is("DELETE")) Target(i + 1, "WRITES", list: false);
                else if (i == first || Seen("SELECT", i)
                    || (t[first].Is("DELETE") || t[first].Is("UPDATE")) && (Seen("WHERE", t.Count) || Seen("JOIN", t.Count))) Target(i + 1, "READS", list: true);
            }
            else if (x.Is("JOIN") || x.Is("APPLY") || x.Is("USING")) Target(i + 1, "READS", list: false);
            else if (x.Is("INTO") && (i == first || t[i - 1].Is("INSERT") || t[i - 1].Is("MERGE") || t[i - 1].Is("ALL") || t[i - 1].Text == ")" || Seen("SELECT", i))) Target(i + 1, "WRITES", list: false, columns: true);
            else if (x.Is("UPDATE") && !(i > 0 && (t[i - 1].Is("FOR") || t[i - 1].Is("THEN"))) && Assigns(i)) Target(i + 1, "WRITES", list: false);
            else if (x.Is("DELETE") && i + 1 < t.Count && !t[i + 1].Is("FROM") && !(i > 0 && t[i - 1].Is("THEN")) && (i + 2 >= t.Count || Seen("WHERE", t.Count) || t[i + 2].Is("FROM") && Seen("WHERE", t.Count))) Target(i + 1, "WRITES", list: false);
            else if (x.Is("MERGE") && i + 1 < t.Count && !t[i + 1].Is("INTO")) Target(i + 1, "WRITES", list: false);
            else if (x.Is("TRUNCATE") && i + 1 < t.Count && t[i + 1].Is("TABLE")) Target(i + 2, "WRITES", list: false);
            else if ((x.Is("EXEC") || x.Is("EXECUTE")) && i + 1 < t.Count && t[i + 1].Name && !t[i + 1].Text.StartsWith('@'))
                uses.Add(new Use("CALLS", t[i + 1].Text.Contains(Hole) ? "?" : t[i + 1].Text));
        }

        // Oracle: BEGIN package.procedure(...); END;
        if (t[first].Is("BEGIN"))
            for (var i = first + 1; i + 1 < t.Count; i++)
                if (t[i].Name && t[i].Text.Contains('.') && t[i + 1].Text == "(" && (t[i - 1].Is("BEGIN") || t[i - 1].Text == ";"))
                    uses.Add(new Use("CALLS", t[i].Text));

        // UPDATE o SET ... FROM Orders o: the target is an alias, and the FROM is not a read of another table.
        foreach (var write in uses.Where(u => u.Op == "WRITES" && aliases.ContainsKey(u.Table)).ToList())
        {
            var table = aliases[write.Table];
            uses.Remove(write);
            uses.Remove(new Use("READS", table));
            uses.Add(new Use("WRITES", table));
        }

        return uses.Distinct().ToList();

        bool Seen(string word, int before) => t.Take(before).Any(x => x.Is(word));

        // UPDATE is followed by SET and an assignment, or the string stops before it gets there.
        bool Assigns(int update)
        {
            var set = t.FindIndex(update + 1, x => x.Is("SET"));
            if (set < 0) return update + 2 >= t.Count && t[update].Text == "UPDATE" || t.Skip(update).Any(x => x.Text.Contains(Hole));
            return set + 2 >= t.Count || t[set + 2].Text == "=" || t[set + 1].Text.Contains(Hole);
        }

        void Target(int i, string op, bool list, bool columns = false)
        {
            while (i < t.Count && (t[i].Is("TOP") || t[i].Is("ONLY"))) i++;
            if (i >= t.Count || !t[i].Name) return;

            var name = t[i].Text;
            var next = i + 1;
            var link = name.IndexOf('@', 1); // Oracle database link
            if (link > 0) name = name[..link];
            // A prefix set at run time, as in {prefix}Posts: the rest of the name is still worth having, marked "~".
            var prefixed = name.Length > 1 && name[0] == Hole && name.IndexOf(Hole, 1) < 0;
            if (prefixed) name = "~" + name[1..];
            if (name.Contains(Hole) || next < t.Count && t[next].Glued && t[next].Text.Contains(Hole)) name = "?";
            else if (name.StartsWith('@') || name.StartsWith('#') || name.StartsWith(':') || Clause.Contains(name)
                || local.Contains(name) || name.Equals("dual", StringComparison.OrdinalIgnoreCase) || char.IsDigit(name[0])) name = "";

            // A table function is not a table. After INTO a bracket holds the column list instead.
            if (!columns && next < t.Count && t[next].Text == "(") return;
            if (next < t.Count && t[next].Is("AS")) next++;
            string? alias = null;
            if (next < t.Count && t[next].Name && !Clause.Contains(t[next].Text) && !t[next].Text.Contains(Hole)) alias = t[next++].Text;

            // What follows must be able to follow a table, or this is prose.
            if (next < t.Count)
            {
                var after = t[next];
                var fits = after.Text is "," or ")" or "(" or ";" || Clause.Contains(after.Text) || after.Text.Contains(Hole);
                if (!fits) return;
            }

            if (name.Length > 0)
            {
                uses.Add(new Use(op, name));
                if (alias is not null) aliases[alias] = name;
            }

            if (list && next < t.Count && t[next].Text == ",") Target(next + 1, op, list: true);
        }
    }
}
