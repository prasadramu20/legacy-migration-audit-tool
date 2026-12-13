namespace Audit.Schema;

/// <summary>A group of types that refer to each other more than to the rest.</summary>
/// <param name="Inside">References between its types. <paramref name="Across"/> counts those leaving it.</param>
/// <param name="HeldTogether">The share of its pairs still grouped when types are visited in other orders, 0 to 100.</param>
/// <param name="SharedTables">Those of its tables that types outside it use too.</param>
/// <param name="Members">The node IDs of its types, so that an add-on can say what ties a group to the rest.</param>
public sealed record SeamGroup(
    int Number, int Types, IReadOnlyList<string> Modules, IReadOnlyList<string> MainTypes, int Inside, int Across,
    int HeldTogether, IReadOnlyList<string> Tables, IReadOnlyList<string> SharedTables, IReadOnlyList<string> Members);

/// <summary>A type or table so widely used that it was set aside before grouping.</summary>
public sealed record SeamHub(string Name, int UsedBy, string Id);

/// <summary>A type that much of the way between other types leads through.</summary>
public sealed record SeamConnector(string Type, string Module, int Groups);

/// <summary>Places where an estate might be split. Suggestions: other groupings of the same code can be as good.</summary>
/// <param name="GroupsHidden">Groups found beyond those listed.</param>
public sealed record SeamAnalysis(
    int Types, int Grouped, IReadOnlyList<SeamGroup> Groups, int GroupsHidden, IReadOnlyList<SeamHub> Hubs,
    IReadOnlyList<SeamConnector> Connectors, bool UsesTables, IReadOnlyList<string> TestModules);
