namespace Audit.Schema;

public enum NodeType { Repo, Module, Namespace, Type, Method, Package, ExternalApi, DataStore, Endpoint, Finding, Rule, Setting, Construct, Assessment, Table, Procedure }

public enum EdgeType { Contains, Calls, DependsOn, Inherits, Implements, UsesApi, Reads, Writes, Exposes, Violates, Affects, Has }

/// <summary>Ordered from strongest to weakest.</summary>
public enum Confidence { Source, Binary, Inferred }

public sealed record Evidence(string File, int Line, int Column, Confidence Confidence, string? Member = null);

public sealed record Node(NodeType Type, string Id, string Name, IReadOnlyDictionary<string, string> Props, IReadOnlyList<Evidence> Evidence);

public sealed record Edge(EdgeType Type, string From, string To, IReadOnlyList<Evidence> Evidence)
{
    /// <summary>Key under which the edge's evidence is stored.</summary>
    public string Key => $"{From}|{Type}|{To}";
}

public sealed record Diagnostic(string Level, string Unit, string Message);

/// <summary>
/// Code patterns an adapter recognises, each a Construct node that code HAS. They are named for what
/// the code does, not for a language, so that every adapter can report them.
/// </summary>
public static class Constructs
{
    public const string EmptyCatch = "emptyCatch";

    /// <summary>A catch block that does something, but neither logs, throws nor uses the exception.</summary>
    public const string SilentCatch = "silentCatch";

    /// <summary>State shared by the whole process that can be written to.</summary>
    public const string StaticMutableState = "staticMutableState";

    public const string SqlConcatenation = "sqlConcatenation";

    /// <summary>A writer opened on a file, or on a stream not known to lead somewhere else.</summary>
    public const string FileWriter = "fileWriter";

    /// <summary>A password or key written in the code. The value is never recorded.</summary>
    public const string HardcodedSecret = "hardcodedSecret";

    /// <summary>SQL that reads or writes a table whose name the code does not show.</summary>
    public const string UnknownTable = "unknownTable";

    /// <summary>A stored procedure call whose name the code does not show.</summary>
    public const string UnknownProcedure = "unknownProcedure";
}

/// <summary>Property names that adapters and analyzers share.</summary>
public static class Props
{
    public const string QualifiedName = "qualifiedName";
    public const string Language = "language";
    public const string TargetFramework = "targetFramework";
    public const string Loc = "loc";

    /// <summary>On a Method: cyclomatic complexity, one plus the number of decision points.</summary>
    public const string Complexity = "complexity";

    /// <summary>On a DataStore: the provider named in configuration.</summary>
    public const string Provider = "provider";

    /// <summary>On a DataStore: the database name. Server, user and password are never stored.</summary>
    public const string Database = "database";

    /// <summary>"partial" on a Module whose code could not all be read, so nothing can be concluded from an absence.</summary>
    public const string Analysis = "analysis";

    /// <summary>On an Endpoint: webforms, asmx, wcf and so on.</summary>
    public const string Protocol = "protocol";
    public const string Route = "route";

    /// <summary>On a Package.</summary>
    public const string Version = "version";

    /// <summary><see cref="Library"/> on a Package that is a DLL rather than a declared package.</summary>
    public const string Kind = "kind";
    public const string Library = "library";

    /// <summary>On a Package: where it was learned of, such as packages.config or the path of a DLL.</summary>
    public const string Source = "source";

    /// <summary>On a Setting: the configuration element, such as "system.web/sessionState".</summary>
    public const string Element = "element";

    /// <summary>"true" on a Setting or DataStore whose configured value holds a secret. The value is never stored.</summary>
    public const string ContainsSecret = "containsSecret";

    /// <summary>"true" on an ExternalApi whose reference could not be resolved. Name is then as written.</summary>
    public const string Unresolved = "unresolved";

    /// <summary>For an unresolved ExternalApi: ';' separated qualified names it could stand for.</summary>
    public const string Candidates = "candidates";
}
