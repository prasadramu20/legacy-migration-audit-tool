using Audit.Schema;
using Diagnostic = Audit.Schema.Diagnostic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Audit.Adapter.DotNet;

/// <summary>The source path: Roslyn over C# projects, without building them.</summary>
static class SourceExtractor
{
    /// <returns>The projects that were read, by path, and the number that could not be.</returns>
    public static (IReadOnlyDictionary<string, ProjectFile> Projects, ModuleKeys Keys, int FailedUnits) Extract(
        string root, AuditConfig config, GraphBuilder graph, List<Diagnostic> diagnostics, Extending extending)
    {
        var projects = new Dictionary<string, ProjectFile>(StringComparer.OrdinalIgnoreCase);
        var compilations = new Dictionary<string, CSharpCompilation>(StringComparer.OrdinalIgnoreCase);
        var failed = 0;
        string Relative(string path) => Discovery.Relative(root, path);

        void Fail(string path, Exception e)
        {
            failed++;
            diagnostics.Add(new Diagnostic("error", Relative(path), $"Project skipped: {e.Message}"));
        }

        foreach (var path in Discovery.Projects(root, config))
        {
            try { projects[path] = ProjectFile.Load(root, path); }
            catch (Exception e) { Fail(path, e); } // One broken project never stops the scan.
        }

        var keys = new ModuleKeys(root, projects.Values);
        foreach (var same in keys.Assemblies.Where(n => keys.Named(n).Count > 1))
            diagnostics.Add(new Diagnostic("info", same,
                $"{keys.Named(same).Count} projects build an assembly of this name. Each is reported as a module of its own, named with its folder."));

        // The module each assembly name stands for, as seen from one project and what it references.
        Dictionary<string, string> Seen(string path)
        {
            var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var pending = new Queue<string>([path]);
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (pending.TryDequeue(out var next))
            {
                if (!visited.Add(next) || !projects.TryGetValue(next, out var project)) continue;
                seen.TryAdd(project.AssemblyName, keys.Of(project).Key);
                foreach (var reference in project.ProjectReferences) pending.Enqueue(reference);
            }

            return seen;
        }

        var incomplete = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var inline = Inline(root, config, projects.Keys, diagnostics);

        CSharpCompilation? Compile(string path, HashSet<string> visiting)
        {
            if (compilations.TryGetValue(path, out var done)) return done;
            if (!projects.TryGetValue(path, out var project) || !visiting.Add(path)) return null;

            var (references, warnings) = ReferenceAssemblies.For(root, project);
            var all = references.ToList();
            foreach (var dependency in project.ProjectReferences)
            {
                if (Compile(dependency, visiting) is { } compiled) all.Add(compiled.ToMetadataReference());
                else diagnostics.Add(new Diagnostic("warning", Relative(path), $"Project reference not available: {Relative(dependency)}"));
            }

            var trees = project.SourceFiles.Select(f => CSharpSyntaxTree.ParseText(File.ReadAllText(f), path: f))
                .Concat(inline[path].Select(f => CSharpSyntaxTree.ParseText(f.Code, path: f.Path)));
            diagnostics.AddRange(project.Warnings.Concat(warnings).Select(w => new Diagnostic("warning", Relative(path), w)));
            if (warnings.Count > 0 || project.Warnings.Count > 0) incomplete.Add(path);
            return compilations[path] = CSharpCompilation.Create(
                project.AssemblyName, trees, all, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        }

        foreach (var (path, project) in projects)
        {
            try
            {
                var compilation = Compile(path, new HashSet<string>(StringComparer.OrdinalIgnoreCase))
                    ?? throw new InvalidDataException("it could not be compiled");
                var (key, name) = keys.Of(project);
                var module = graph.Module(key, name, project.TargetFramework,
                    compilation.SyntaxTrees.Sum(t => t.GetText().Lines.Count),
                    new Evidence(Relative(path), 1, 1, Confidence.Source));

                if (incomplete.Contains(path)) graph.MarkPartial(module);

                foreach (var reference in project.ProjectReferences)
                    if (projects.TryGetValue(reference, out var target))
                        graph.Edge(EdgeType.DependsOn, module, GraphBuilder.ModuleId(keys.Of(target).Key),
                            new Evidence(Relative(path), 1, 1, Confidence.Source));

                var seen = Seen(path);
                foreach (var tree in compilation.SyntaxTrees)
                {
                    var model = compilation.GetSemanticModel(tree);
                    var walker = new TreeWalker(graph, model, seen, module, Relative(tree.FilePath));
                    walker.Visit(tree.GetRoot());
                    if (extending.Any) extending.Run(Relative(tree.FilePath), e => e.Source(tree, model, walker));
                }
            }
            catch (Exception e) { Fail(path, e); }
        }

        var covered = projects.Values.SelectMany(p => p.SourceFiles).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var loose = Discovery.Files(root, "*.cs").Count(f => !covered.Contains(f) && !config.Excludes(Relative(f)));
        if (loose > 0) diagnostics.Add(new Diagnostic("warning", ".", $"{loose} C# files belong to no project and were not analysed."));

        return (projects, keys, failed);
    }

    /// <summary>
    /// The code inside web service and handler files, by the project whose folder holds them, nearest first.
    /// What cannot be read this way is reported.
    /// </summary>
    static ILookup<string, (string Path, string Code)> Inline(
        string root, AuditConfig config, IEnumerable<string> projects, List<Diagnostic> diagnostics)
    {
        var folders = projects.ToLookup(p => Path.GetDirectoryName(p)!, StringComparer.OrdinalIgnoreCase);
        string? Owner(string file)
        {
            for (var folder = Path.GetDirectoryName(file); folder is not null && folder.Length >= root.Length; folder = Path.GetDirectoryName(folder))
                if (folders[folder].FirstOrDefault() is { } project)
                    return project;
            return null;
        }

        var found = new List<(string Project, string Path, string Code)>();
        var unread = 0;
        foreach (var file in Discovery.Files(root, "*").Where(InlineCode.CanHold).Order(StringComparer.OrdinalIgnoreCase))
        {
            if (config.Excludes(Discovery.Relative(root, file))) continue;

            string? code;
            bool csharp;
            try { (code, csharp) = InlineCode.Read(file); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; } // Reported with the markup.

            if (code is null) continue;
            if (csharp && Owner(file) is { } project) found.Add((project, file, code));
            else unread++;
        }

        if (unread > 0)
            diagnostics.Add(new Diagnostic("warning", ".",
                $"{unread} .asmx, .ashx or .svc files hold code that was not analysed: not C#, or in no project."));

        return found.ToLookup(f => f.Project, f => (f.Path, f.Code), StringComparer.OrdinalIgnoreCase);
    }
}
