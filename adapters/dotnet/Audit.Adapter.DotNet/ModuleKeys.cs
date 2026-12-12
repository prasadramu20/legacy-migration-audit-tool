namespace Audit.Adapter.DotNet;

/// <summary>
/// What each project is called in the graph. A module is known by its assembly name. Unrelated projects
/// often share one, such as Client or Server in a folder of samples, so those are told apart by where
/// they are (decision 0014).
/// </summary>
sealed class ModuleKeys
{
    readonly Dictionary<string, (string Key, string Name)> _keys = new(StringComparer.OrdinalIgnoreCase);
    readonly ILookup<string, ProjectFile> _byAssembly;

    public ModuleKeys(string root, IEnumerable<ProjectFile> projects)
    {
        _byAssembly = projects.ToLookup(p => p.AssemblyName, StringComparer.OrdinalIgnoreCase);
        foreach (var same in _byAssembly)
        {
            var folders = same.ToLookup(p => Folder(p), StringComparer.OrdinalIgnoreCase);
            foreach (var project in same)
            {
                if (same.Count() == 1)
                {
                    _keys[project.Path] = (project.AssemblyName, project.AssemblyName);
                    continue;
                }

                // Two such projects in one folder need the file name as well.
                var where = folders[Folder(project)].Count() == 1 ? Folder(project) : Discovery.Relative(root, project.Path);
                _keys[project.Path] = ($"{project.AssemblyName}@{where.ToLowerInvariant()}", $"{project.AssemblyName} ({where})");
            }
        }

        string Folder(ProjectFile project) => Discovery.Relative(root, System.IO.Path.GetDirectoryName(project.Path)!);
    }

    public (string Key, string Name) Of(ProjectFile project) => _keys[project.Path];

    public bool IsProject(string assembly) => _byAssembly.Contains(assembly);

    public IEnumerable<string> Assemblies => _byAssembly.Select(g => g.Key);

    /// <summary>The projects that build an assembly of this name.</summary>
    public IReadOnlyList<ProjectFile> Named(string assembly) => [.. _byAssembly[assembly]];
}
