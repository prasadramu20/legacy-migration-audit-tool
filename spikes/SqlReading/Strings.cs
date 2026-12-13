using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

/// <summary>The strings an estate builds: constants folded, parts known only at run time left as holes.</summary>
static class Strings
{
    public static IEnumerable<(string Method, string Text)> Under(string folder)
    {
        var trees = Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Replace('\\', '/').Contains("/obj/"))
            .Order(StringComparer.Ordinal)
            .Select(f => CSharpSyntaxTree.ParseText(File.ReadAllText(f), path: f)).ToList();
        var compilation = CSharpCompilation.Create("spike", trees,
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)]);

        foreach (var tree in trees)
        {
            var model = compilation.GetSemanticModel(tree);
            foreach (var node in tree.GetRoot().DescendantNodes().OfType<ExpressionSyntax>())
            {
                if (!IsString(node) || node.Parent is ExpressionSyntax outer && IsString(outer)) continue;
                var method = node.Ancestors().OfType<MethodDeclarationSyntax>().FirstOrDefault();
                var type = node.Ancestors().OfType<TypeDeclarationSyntax>().FirstOrDefault();
                yield return ($"{type?.Identifier.Text}.{method?.Identifier.Text}", Value(node, model));
            }
        }
    }

    static bool IsString(ExpressionSyntax node) => node is InterpolatedStringExpressionSyntax
        || node.IsKind(SyntaxKind.StringLiteralExpression)
        || node.IsKind(SyntaxKind.AddExpression) && node.DescendantNodes().OfType<ExpressionSyntax>()
            .Any(n => n.IsKind(SyntaxKind.StringLiteralExpression) || n is InterpolatedStringExpressionSyntax);

    static string Value(ExpressionSyntax node, SemanticModel model)
    {
        if (model.GetConstantValue(node) is { HasValue: true, Value: { } constant }) return constant.ToString()!;
        return node switch
        {
            BinaryExpressionSyntax b when b.IsKind(SyntaxKind.AddExpression) => Value(b.Left, model) + Value(b.Right, model),
            ParenthesizedExpressionSyntax p => Value(p.Expression, model),
            InterpolatedStringExpressionSyntax s => string.Concat(s.Contents.Select(c =>
                c is InterpolatedStringTextSyntax text ? text.TextToken.ValueText : Value(((InterpolationSyntax)c).Expression, model))),
            _ => Tokenizer.Hole.ToString(),
        };
    }
}
