using Audit.Schema;
using Mono.Cecil;
using Diagnostic = Audit.Schema.Diagnostic;

namespace Audit.Adapter.DotNet;

/// <summary>The binary path: assemblies are read as files with Mono.Cecil. Nothing is loaded or resolved.</summary>
static class BinaryExtractor
{
    /// <summary>
    /// Assemblies to read, and those left in skipped folders. Folders such as bin hold copies of
    /// build output and packages, so they are read only when audit.yml names them.
    /// </summary>
    public static (IReadOnlyList<string> Selected, IReadOnlyList<string> Skipped) Candidates(string root, AuditConfig config)
    {
        var selected = new List<string>();
        var skipped = new List<string>();
        var files = Discovery.Files(root, "*", includeSkipped: true)
            .Where(f => Path.GetExtension(f).ToLowerInvariant() is ".dll" or ".exe")
            .Where(f => !f.EndsWith(".resources.dll", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.OrdinalIgnoreCase);

        foreach (var file in files)
        {
            var relative = Discovery.Relative(root, file);
            if (config.IncludesBinary(relative)) selected.Add(file);
            else if (config.Excludes(relative)) continue;
            else if (Discovery.InSkippedFolder(relative)) skipped.Add(file);
            else selected.Add(file);
        }

        return (selected, skipped);
    }

    /// <returns>The number of assemblies read, the number that failed, and the names that need no further listing.</returns>
    public static (int Read, int Failed, IReadOnlySet<string> Names) Extract(
        string root, AuditConfig config, IReadOnlyDictionary<string, ProjectFile> projects, ModuleKeys keys,
        GraphBuilder graph, List<Diagnostic> diagnostics, Extending extending)
    {
        var (selected, skipped) = Candidates(root, config);
        var modules = new Dictionary<string, (ModuleDefinition Module, string Name, string File, string Display)>(StringComparer.OrdinalIgnoreCase);
        var libraries = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase); // node IDs by assembly name
        var failed = 0;

        // All are opened first: whether a reference is internal depends on the whole set.
        foreach (var path in selected)
        {
            var file = Discovery.Relative(root, path);
            try
            {
                var module = Open(path, file, diagnostics);
                if (module.Assembly is not { } assembly) { module.Dispose(); continue; }

                var name = assembly.Name.Name;
                if (IsPlatform(name))
                {
                    diagnostics.Add(new Diagnostic("info", file, "Platform assembly, not analysed."));
                    module.Dispose();
                    continue;
                }

                if (Libraries.ThirdParty(name, file, config, keys) is { } reason)
                {
                    var framework = new AssemblyWalker(graph, module, (name, name), file, new Dictionary<string, string>(), new Extending([], diagnostics)).TargetFramework();
                    var node = Libraries.Add(graph, name, assembly.Name.Version.ToString(), $"{file} ({reason})",
                        new Evidence(file, 0, 0, Confidence.Binary), framework);
                    if (!libraries.TryGetValue(name, out var nodes)) libraries[name] = nodes = [];
                    nodes.Add(node);
                    module.Dispose();
                    continue;
                }

                // Where several projects share the name, the folder tells which one a binary is.
                var (key, display) = (name, name);
                var named = keys.Named(name);
                if (named.Count == 1) (key, display) = keys.Of(named[0]);
                else if (named.Count > 1)
                {
                    if (Nearest(named, path) is not { } project)
                    {
                        diagnostics.Add(new Diagnostic("warning", file,
                            $"Not analysed: several projects build {name}, and which one this came from cannot be told."));
                        module.Dispose();
                        continue;
                    }

                    (key, display) = keys.Of(project);
                }

                if (!modules.TryAdd(key, (module, name, file, display)))
                {
                    diagnostics.Add(new Diagnostic("warning", file, $"Not analysed: another copy of {name} was read from {modules[key].File}."));
                    module.Dispose();
                }
            }
            catch (BadImageFormatException)
            {
                diagnostics.Add(new Diagnostic("info", file, "Not a .NET assembly."));
            }
            catch (Exception e) // One broken assembly never stops the scan.
            {
                failed++;
                diagnostics.Add(new Diagnostic("error", file, $"Assembly skipped: {e.Message}"));
            }
        }

        // The module each assembly name stands for. A name several projects share has no single one.
        var internalNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var assembly in keys.Assemblies.Where(a => keys.Named(a).Count == 1)) internalNames[assembly] = keys.Of(keys.Named(assembly)[0]).Key;
        foreach (var (key, found) in modules.Where(m => !keys.IsProject(m.Value.Name))) internalNames[found.Name] = key;
        bool Own(string name) => keys.IsProject(name) || internalNames.ContainsKey(name);

        // A binary that references a shared name means the one its own project references.
        Dictionary<string, string> SeenBy(string key)
        {
            var seen = new Dictionary<string, string>(internalNames, StringComparer.OrdinalIgnoreCase);
            foreach (var project in projects.Values.Where(p => keys.Of(p).Key == key))
                foreach (var reference in project.ProjectReferences)
                    if (projects.TryGetValue(reference, out var target)) seen[target.AssemblyName] = keys.Of(target).Key;
            return seen;
        }

        void DependsOnLibrary(string moduleId, string name, Evidence at)
        {
            foreach (var node in libraries.GetValueOrDefault(name) ?? []) graph.Edge(EdgeType.DependsOn, moduleId, node, at);
        }

        foreach (var (key, (module, _, file, display)) in modules)
        {
            using (module)
            {
                try
                {
                    new AssemblyWalker(graph, module, (key, display), file, SeenBy(key), extending).Walk();
                    graph.MarkComplete(GraphBuilder.ModuleId(key));
                    foreach (var reference in module.AssemblyReferences)
                    {
                        DependsOnLibrary(GraphBuilder.ModuleId(key), reference.Name, new Evidence(file, 0, 0, Confidence.Binary, display));
                        if (!Own(reference.Name) && !libraries.ContainsKey(reference.Name) && !IsPlatform(reference.Name))
                            diagnostics.Add(new Diagnostic("warning", file, $"Referenced assembly not analysed: {reference.Name}"));
                    }
                }
                catch (Exception e)
                {
                    failed++;
                    diagnostics.Add(new Diagnostic("error", file, $"Assembly partly analysed: {e.Message}"));
                }
            }
        }

        foreach (var project in projects.Values)
            foreach (var hint in project.HintPaths)
                DependsOnLibrary(GraphBuilder.ModuleId(keys.Of(project).Key), Path.GetFileNameWithoutExtension(hint),
                    new Evidence(Discovery.Relative(root, project.Path), 1, 1, Confidence.Source));

        if (libraries.Count > 0)
            diagnostics.Add(new Diagnostic("info", ".",
                $"DLLs taken to be third-party libraries: {libraries.Count}. They are listed, not audited. If one is your own code, list it under 'firstParty' in {AuditConfig.FileName}."));

        // A skipped copy of something already analysed is no gap.
        var unread = skipped.Select(f => Path.GetFileNameWithoutExtension(f))
            .Count(n => !Own(n) && !libraries.ContainsKey(n) && !IsPlatform(n));
        if (unread > 0)
            diagnostics.Add(new Diagnostic("info", ".",
                $"{unread} assemblies in bin, obj or packages folders were not read. List the ones to audit under 'binaries' in {AuditConfig.FileName}."));

        var names = internalNames.Keys.Concat(libraries.Keys).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return (modules.Count + libraries.Count, failed, names);
    }

    /// <summary>The one project whose folder is the closest above a file, or null if there is none or several.</summary>
    static ProjectFile? Nearest(IReadOnlyList<ProjectFile> projects, string file)
    {
        var above = projects.Where(p => file.StartsWith(Path.GetDirectoryName(p.Path)! + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            .GroupBy(p => Path.GetDirectoryName(p.Path)!.Length).MaxBy(g => g.Key)?.ToList();
        return above is [var only] ? only : null;
    }

    static bool IsPlatform(string name) =>
        name is "mscorlib" or "netstandard" or "System" or "WindowsBase" or "PresentationCore" or "PresentationFramework"
        || name.StartsWith("System.", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase);

    static ModuleDefinition Open(string path, string file, List<Diagnostic> diagnostics)
    {
        var pdb = new FileInfo(Path.ChangeExtension(path, ".pdb"));
        if (pdb.Exists && !pdb.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            try
            {
                return ModuleDefinition.ReadModule(path, new ReaderParameters { ReadSymbols = true, AssemblyResolver = new NoResolver() });
            }
            catch (Exception e) when (e is not BadImageFormatException)
            {
                diagnostics.Add(new Diagnostic("warning", file, "Symbols could not be read, so there are no line numbers."));
            }
        }

        return ModuleDefinition.ReadModule(path, new ReaderParameters { AssemblyResolver = new NoResolver() });
    }

    /// <summary>Stops Cecil from going to look for references on this machine.</summary>
    sealed class NoResolver : IAssemblyResolver
    {
        public AssemblyDefinition Resolve(AssemblyNameReference name) => throw new AssemblyResolutionException(name);
        public AssemblyDefinition Resolve(AssemblyNameReference name, ReaderParameters parameters) => Resolve(name);
        public void Dispose() { }
    }
}
