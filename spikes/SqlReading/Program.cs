// Spike 1: can table names be read from whole and partial SQL?
//   SqlReading corpus spikes/SqlReading/corpus.tsv
//   SqlReading source <folder> [--show]
using System.Text.RegularExpressions;

if (args is ["corpus", var file])
{
    var score = new Dictionary<string, (int Rows, int Tokens, int Dom, int TokenExtra, int DomExtra)>();
    foreach (var line in File.ReadLines(file))
    {
        var fields = line.Split('\t');
        var sql = fields[1].Replace("{?}", Tokenizer.Hole.ToString());
        var expected = fields[2].Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var tokens = Tokenizer.Tables(sql).Select(u => u.ToString()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var dom = Parser.Tables(sql).Uses.Select(u => u.ToString()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var s = score.GetValueOrDefault(fields[0]);
        score[fields[0]] = (s.Rows + 1, s.Tokens + (tokens.SetEquals(expected) ? 1 : 0), s.Dom + (dom.SetEquals(expected) ? 1 : 0),
            s.TokenExtra + tokens.Except(expected, StringComparer.OrdinalIgnoreCase).Count(),
            s.DomExtra + dom.Except(expected, StringComparer.OrdinalIgnoreCase).Count());
        if (!tokens.SetEquals(expected)) Console.WriteLine($"tokenizer  {fields[1]}\n    got  {string.Join(",", tokens)}\n    want {fields[2]}");
        if (!dom.SetEquals(expected)) Console.WriteLine($"scriptdom  {fields[1]}\n    got  {string.Join(",", dom)}\n    want {fields[2]}");
    }

    Console.WriteLine("\ngroup      rows  tokenizer-exact  scriptdom-exact  wrong-tables(tok/dom)");
    foreach (var (group, s) in score) Console.WriteLine($"{group,-10} {s.Rows,4}  {s.Tokens,15}  {s.Dom,15}  {s.TokenExtra}/{s.DomExtra}");
}
else if (args is ["source", var folder, ..])
{
    var looksSql = new Regex(@"^\s*(SELECT|INSERT|UPDATE|DELETE|MERGE|TRUNCATE|WITH|EXEC|BEGIN|IF)\b", RegexOptions.IgnoreCase);
    int strings = 0, candidates = 0, parsed = 0, byTokens = 0, byDom = 0, same = 0;
    foreach (var (method, text) in Strings.Under(folder))
    {
        strings++;
        // ScriptDom reads a lone word as a procedure call, so it is asked only about text that starts like SQL.
        if (!looksSql.IsMatch(text) && Tokenizer.Tables(text).Count == 0) continue;
        var tokens = Tokenizer.Tables(text);
        var (dom, ok) = Parser.Tables(text);
        candidates++;
        if (ok) parsed++;
        if (tokens.Count > 0) byTokens++;
        if (dom.Count > 0) byDom++;
        var a = string.Join(",", tokens.Select(u => u.ToString().ToLowerInvariant()).Order());
        var b = string.Join(",", dom.Select(u => u.ToString().ToLowerInvariant()).Order());
        if (a == b) same++;
        if (args.Contains("--show"))
            Console.WriteLine($"{(a == b ? " " : "!")} {method}: {Regex.Replace(text.Replace(Tokenizer.Hole, '?'), @"\s+", " ")}\n      tok [{a}]  dom [{b}]");
    }

    Console.WriteLine($"strings {strings}, sql-like {candidates}, parsed by scriptdom {parsed}, "
        + $"tables found: tokenizer {byTokens}, scriptdom {byDom}; same answer {same}");
}
