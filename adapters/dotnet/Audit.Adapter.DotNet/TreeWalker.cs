using Audit.Schema;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Audit.Adapter.DotNet;

/// <summary>Walks one file: declarations become nodes, names become CALLS, USES_API and inheritance edges.</summary>
sealed class TreeWalker(
    GraphBuilder graph, SemanticModel model, IReadOnlyDictionary<string, string> modules, string module, string file) : CSharpSyntaxWalker
{
    static readonly SymbolDisplayFormat Qualified = new(
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces);

    readonly SourceSql _strings = new(model);

    /// <summary>The innermost declared type or method; the module outside any type.</summary>
    string _owner = "";

    public override void VisitCompilationUnit(CompilationUnitSyntax node)
    {
        _owner = module;
        base.VisitCompilationUnit(node);
    }

    public override void VisitUsingDirective(UsingDirectiveSyntax node) { }

    public override void VisitNamespaceDeclaration(NamespaceDeclarationSyntax node)
    {
        foreach (var member in node.Members) Visit(member);
    }

    public override void VisitFileScopedNamespaceDeclaration(FileScopedNamespaceDeclarationSyntax node)
    {
        foreach (var member in node.Members) Visit(member);
    }

    public override void VisitClassDeclaration(ClassDeclarationSyntax node) => Type(node, () => base.VisitClassDeclaration(node));
    public override void VisitStructDeclaration(StructDeclarationSyntax node) => Type(node, () => base.VisitStructDeclaration(node));
    public override void VisitInterfaceDeclaration(InterfaceDeclarationSyntax node) => Type(node, () => base.VisitInterfaceDeclaration(node));
    public override void VisitRecordDeclaration(RecordDeclarationSyntax node) => Type(node, () => base.VisitRecordDeclaration(node));
    public override void VisitEnumDeclaration(EnumDeclarationSyntax node) => Type(node, () => base.VisitEnumDeclaration(node));

    public override void VisitMethodDeclaration(MethodDeclarationSyntax node) => Method(node, () => base.VisitMethodDeclaration(node));
    public override void VisitConstructorDeclaration(ConstructorDeclarationSyntax node) => Method(node, () => base.VisitConstructorDeclaration(node));

    void Type(BaseTypeDeclarationSyntax node, Action walk)
    {
        if (model.GetDeclaredSymbol(node) is not { } symbol) { walk(); return; }

        var id = TypeNode(symbol, node.Identifier.GetLocation());
        graph.SourceType(id);
        var parent = symbol.ContainingType is { } outer ? InternalTypeId(outer) : module;
        graph.Edge(EdgeType.Contains, parent, id, At(node.Identifier.GetLocation()));

        foreach (var entry in node.BaseList?.Types ?? [])
        {
            var location = entry.Type.GetLocation();
            if (model.GetTypeInfo(entry.Type).Type is not INamedTypeSymbol type) continue;

            // Roslyn reports an unresolved base name as a class, so a missing interface reads as INHERITS.
            var kind = type.TypeKind == TypeKind.Interface && symbol.TypeKind != TypeKind.Interface
                ? EdgeType.Implements
                : EdgeType.Inherits;

            if (type.TypeKind == TypeKind.Error)
                graph.Edge(kind, id, Unresolved(entry.Type, location), At(location, Confidence.Inferred));
            else if (type.Locations.Any(l => l.IsInSource) || type.ContainingAssembly is ISourceAssemblySymbol)
                graph.Edge(kind, id, InternalTypeId(type.OriginalDefinition), At(location));
            else
                graph.Edge(kind, id, External(Name(type), location), At(location));
        }

        Within(id, walk);
    }

    void Method(BaseMethodDeclarationSyntax node, Action walk)
    {
        if (model.GetDeclaredSymbol(node) is not { } symbol) { walk(); return; }

        var location = node is MethodDeclarationSyntax m ? m.Identifier.GetLocation() : ((ConstructorDeclarationSyntax)node).Identifier.GetLocation();
        var id = MethodNode(symbol, location);
        var typeId = InternalTypeId(symbol.ContainingType);
        graph.SourceMethod(typeId, symbol.MetadataName, symbol.Parameters.Length, id,
            symbol.Parameters.Any(p => p.Type.TypeKind == TypeKind.Error));
        graph.Edge(EdgeType.Contains, typeId, id, At(location));
        graph.SetIfAbsent(id, Props.Complexity, Complexity(node).ToString(System.Globalization.CultureInfo.InvariantCulture));
        Within(id, walk);
    }

    static int Complexity(SyntaxNode method) => 1 + method.DescendantNodes().Count(n => n.Kind() is
        SyntaxKind.IfStatement or SyntaxKind.ForStatement or SyntaxKind.ForEachStatement or SyntaxKind.ForEachVariableStatement
        or SyntaxKind.WhileStatement or SyntaxKind.DoStatement or SyntaxKind.CaseSwitchLabel or SyntaxKind.CasePatternSwitchLabel
        or SyntaxKind.SwitchExpressionArm or SyntaxKind.CatchClause or SyntaxKind.ConditionalExpression
        or SyntaxKind.LogicalAndExpression or SyntaxKind.LogicalOrExpression or SyntaxKind.CoalesceExpression);

    void Within(string owner, Action walk)
    {
        var previous = _owner;
        _owner = owner;
        walk();
        _owner = previous;
    }

    public override void VisitFieldDeclaration(FieldDeclarationSyntax node)
    {
        foreach (var variable in node.Declaration.Variables)
            if (model.GetDeclaredSymbol(variable) is IFieldSymbol { IsStatic: true, IsConst: false } field
                && (!field.IsReadOnly || IsCollection(field.Type))
                && !IsGeneratedCode(node))
                graph.Has(_owner, Constructs.StaticMutableState, At(variable.Identifier.GetLocation()));
        base.VisitFieldDeclaration(node);
    }

    // What a generator writes, such as a resource cache, is not the application's state. It is read from
    // the declaration that holds the field, so the hand-written part of a partial class still counts.
    static bool IsGeneratedCode(SyntaxNode node) => node.Ancestors().OfType<TypeDeclarationSyntax>()
        .SelectMany(t => t.AttributeLists).SelectMany(l => l.Attributes)
        .Any(a => a.Name.ToString().Split('.', ':')[^1] is "GeneratedCode" or "GeneratedCodeAttribute");

    // Collections that stay writable behind a readonly field. Immutable and concurrent ones are left out.
    static bool IsCollection(ITypeSymbol type) =>
        type is INamedTypeSymbol { Name: "Dictionary" or "List" or "HashSet" or "Queue" or "Stack" or "Hashtable" or "ArrayList" };

    public override void VisitCatchClause(CatchClauseSyntax node)
    {
        if (node.Block.Statements.Count == 0)
            graph.Has(_owner, Constructs.EmptyCatch, At(node.CatchKeyword.GetLocation()));
        else if (!UsesException(node) && !node.Block.DescendantNodes().Any(n => n is ThrowStatementSyntax or ThrowExpressionSyntax
            || n is InvocationExpressionSyntax call && Patterns.Logs(call.Expression.ToString())))
            graph.Has(_owner, Constructs.SilentCatch, At(node.CatchKeyword.GetLocation()));
        base.VisitCatchClause(node);
    }

    // A block that stores, passes on or reads what it caught has not dropped it.
    static bool UsesException(CatchClauseSyntax node) =>
        node.Declaration?.Identifier.ValueText is { Length: > 0 } name
        && node.Block.DescendantNodes().OfType<IdentifierNameSyntax>().Any(i => i.Identifier.ValueText == name);

    public override void VisitBinaryExpression(BinaryExpressionSyntax node)
    {
        // Only the top of a chain of '+', so that one statement is one match.
        if (node.IsKind(SyntaxKind.AddExpression) && !(node.Parent?.IsKind(SyntaxKind.AddExpression) ?? false)
            && !model.GetConstantValue(node).HasValue)
        {
            if (Patterns.SqlWithValue(Parts(node).ToList()))
                graph.Has(_owner, Constructs.SqlConcatenation, At(node.GetLocation()));
        }

        base.VisitBinaryExpression(node);
    }

    public override void VisitInterpolatedStringExpression(InterpolatedStringExpressionSyntax node)
    {
        if (!model.GetConstantValue(node).HasValue && node.Contents.OfType<InterpolationSyntax>().Any()
            && Patterns.SqlWithValue(Parts(node).ToList()))
            graph.Has(_owner, Constructs.SqlConcatenation, At(node.GetLocation()));
        base.VisitInterpolatedStringExpression(node);
    }

    /// <summary>A string being put together: its text in order, with null for what is not known here.</summary>
    IEnumerable<string?> Parts(ExpressionSyntax expression) => expression switch
    {
        BinaryExpressionSyntax add when add.IsKind(SyntaxKind.AddExpression) => Parts(add.Left).Concat(Parts(add.Right)),
        ParenthesizedExpressionSyntax inner => Parts(inner.Expression),
        InterpolatedStringExpressionSyntax text => text.Contents.SelectMany(c => c is InterpolationSyntax hole
            ? Parts(hole.Expression)
            : [((InterpolatedStringTextSyntax)c).TextToken.ValueText]),
        _ => [model.GetConstantValue(expression).Value as string],
    };

    // SQL is read where a string is put to use: passed on, returned or stored outside a local. Read there,
    // a string built up over several statements is one string, and belongs to the method that runs it.
    public override void VisitArgument(ArgumentSyntax node)
    {
        if (node.Parent?.Parent is not { } call || !BuildsStrings(call)) Sql(node.Expression);
        base.VisitArgument(node);
    }

    public override void VisitReturnStatement(ReturnStatementSyntax node)
    {
        if (node.Expression is { } value) Sql(value);
        base.VisitReturnStatement(node);
    }

    public override void VisitArrowExpressionClause(ArrowExpressionClauseSyntax node)
    {
        Sql(node.Expression);
        base.VisitArrowExpressionClause(node);
    }

    public override void VisitInitializerExpression(InitializerExpressionSyntax node)
    {
        foreach (var element in node.Expressions.Where(e => e is not AssignmentExpressionSyntax)) Sql(element);
        base.VisitInitializerExpression(node);
    }

    public override void VisitAssignmentExpression(AssignmentExpressionSyntax node)
    {
        if (node.IsKind(SyntaxKind.SimpleAssignmentExpression) && model.GetSymbolInfo(node.Left).Symbol is not ILocalSymbol)
            Sql(node.Right);
        if (node.Right is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "StoredProcedure" })
            StoredProcedure(node);
        base.VisitAssignmentExpression(node);
    }

    // A read-only field or constant is read where it is used; other fields and properties, where they are set up.
    public override void VisitEqualsValueClause(EqualsValueClauseSyntax node)
    {
        if (node.Parent is PropertyDeclarationSyntax
            || node.Parent is VariableDeclaratorSyntax variable
                && model.GetDeclaredSymbol(variable) is IFieldSymbol { IsConst: false, IsReadOnly: false })
            Sql(node.Value);
        base.VisitEqualsValueClause(node);
    }

    // string.Format and StringBuilder.Append make a string; what they are given is not yet put to use.
    bool BuildsStrings(SyntaxNode call) => call switch
    {
        InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access } =>
            access.Expression.ToString() is "string" or "String" or "System.String"
            || access.Name.Identifier.ValueText.StartsWith("Append", StringComparison.Ordinal)
                && model.GetTypeInfo(access.Expression).Type?.Name == "StringBuilder",
        BaseObjectCreationExpressionSyntax created => model.GetTypeInfo(created).Type?.Name == "StringBuilder",
        _ => false,
    };

    void Sql(ExpressionSyntax expression)
    {
        // Only strings, so that other arguments are not traced through their methods.
        if (expression is not ConditionalExpressionSyntax && model.GetTypeInfo(expression).Type?.SpecialType != SpecialType.System_String)
            return;

        switch (expression)
        {
            case ConditionalExpressionSyntax either:
                Sql(either.WhenTrue);
                Sql(either.WhenFalse);
                break;
            case LiteralExpressionSyntax or InterpolatedStringExpressionSyntax or BinaryExpressionSyntax or ParenthesizedExpressionSyntax
                or IdentifierNameSyntax or MemberAccessExpressionSyntax or InvocationExpressionSyntax:
                graph.Sql(_owner, _strings.Value(expression), At(expression.GetLocation()));
                break;
        }
    }

    /// <summary>"CommandType = CommandType.StoredProcedure", in an initializer or on a command already made.</summary>
    void StoredProcedure(AssignmentExpressionSyntax assignment)
    {
        ExpressionSyntax? text = null;
        if (assignment.Parent is InitializerExpressionSyntax { Parent: BaseObjectCreationExpressionSyntax created } initializer)
        {
            text = initializer.Expressions.OfType<AssignmentExpressionSyntax>().FirstOrDefault(a => a.Left.ToString() == "CommandText")?.Right
                ?? created.ArgumentList?.Arguments.FirstOrDefault()?.Expression;
        }
        else if (assignment.Left is MemberAccessExpressionSyntax { Expression: { } command })
        {
            var method = assignment.Ancestors().FirstOrDefault(a => a is BaseMethodDeclarationSyntax) ?? assignment.SyntaxTree.GetRoot();
            var declared = model.GetSymbolInfo(command).Symbol?.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() as VariableDeclaratorSyntax;
            text = method.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                    .LastOrDefault(a => a.Left is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "CommandText" } m
                        && m.Expression.ToString() == command.ToString())?.Right
                ?? (declared?.Initializer?.Value as BaseObjectCreationExpressionSyntax)?.ArgumentList?.Arguments.FirstOrDefault()?.Expression;
        }

        // A text from another file cannot be read here, and counts as not known.
        graph.Procedure(_owner, text is null || text.SyntaxTree != model.SyntaxTree ? null : _strings.Value(text), At(assignment.GetLocation()));
    }

    public override void VisitObjectCreationExpression(ObjectCreationExpressionSyntax node)
    {
        FileWriter(node);
        base.VisitObjectCreationExpression(node);
    }

    public override void VisitImplicitObjectCreationExpression(ImplicitObjectCreationExpressionSyntax node)
    {
        FileWriter(node);
        base.VisitImplicitObjectCreationExpression(node);
    }

    void FileWriter(BaseObjectCreationExpressionSyntax node)
    {
        if (model.GetTypeInfo(node).Type is not { Name: "StreamWriter" } type) return;
        if (type.TypeKind != TypeKind.Error && type.ContainingNamespace?.ToDisplayString() != "System.IO") return;
        if (node.ArgumentList?.Arguments.FirstOrDefault()?.Expression is { } target && !LeadsElsewhere(target))
            graph.Has(_owner, Constructs.FileWriter, At(node.GetLocation()));
    }

    /// <summary>Whether a stream is evidently not a file. A local is followed back to what it was given first.</summary>
    bool LeadsElsewhere(ExpressionSyntax target)
    {
        if (model.GetSymbolInfo(target).Symbol is ILocalSymbol local
            && local.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() is VariableDeclaratorSyntax { Initializer.Value: { } value })
            target = value;

        if (model.GetTypeInfo(target).Type is { } type && Patterns.IsNotAFileStream(type.Name)) return true;
        return target switch
        {
            InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax call } => Patterns.OpensNetworkStream(call.Name.Identifier.ValueText),
            MemberAccessExpressionSyntax access => Patterns.OpensNetworkStream(access.Name.Identifier.ValueText),
            ObjectCreationExpressionSyntax created => Patterns.IsNotAFileStream(created.Type.ToString().Split('.')[^1]),
            _ => false,
        };
    }

    public override void VisitLiteralExpression(LiteralExpressionSyntax node)
    {
        if (node.IsKind(SyntaxKind.StringLiteralExpression) && Patterns.Secret(AssignedTo(node), node.Token.ValueText))
            graph.Has(_owner, Constructs.HardcodedSecret, At(node.GetLocation()));
    }

    /// <summary>The variable, field or property a literal is stored in, if it is stored directly.</summary>
    static string? AssignedTo(LiteralExpressionSyntax literal) => literal.Parent switch
    {
        EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax variable } => variable.Identifier.Text,
        EqualsValueClauseSyntax { Parent: PropertyDeclarationSyntax property } => property.Identifier.Text,
        AssignmentExpressionSyntax { Left: IdentifierNameSyntax name } => name.Identifier.Text,
        AssignmentExpressionSyntax { Left: MemberAccessExpressionSyntax access } => access.Name.Identifier.Text,
        _ => null,
    };

    public override void VisitIdentifierName(IdentifierNameSyntax node) => Reference(node);

    public override void VisitGenericName(GenericNameSyntax node)
    {
        Reference(node);
        base.VisitGenericName(node);
    }

    void Reference(SimpleNameSyntax node)
    {
        if (node.IsVar) return;
        var info = model.GetSymbolInfo(node);
        var symbol = info.Symbol ?? info.CandidateSymbols.FirstOrDefault();

        if (symbol is null or IErrorTypeSymbol)
        {
            // A qualified name is kept whole, or its namespace would be lost.
            TypeSyntax written = node.Parent is QualifiedNameSyntax qualified && qualified.Right == node ? qualified : node;
            if (LooksLikeType(node)) graph.Edge(EdgeType.UsesApi, _owner, Unresolved(written, node.GetLocation()), At(node.GetLocation(), Confidence.Inferred));
            return;
        }

        var location = node.GetLocation();
        switch (symbol)
        {
            case INamedTypeSymbol type:
                Use(type, location);
                break;

            // A constructor or attribute name stands for its type.
            case IMethodSymbol { MethodKind: MethodKind.Constructor } constructor:
                Use(constructor.ContainingType, location);
                break;

            case IMethodSymbol { ContainingType: { } owner } method when method.MethodKind is MethodKind.Ordinary or MethodKind.ReducedExtension:
                var definition = (method.ReducedFrom ?? method).OriginalDefinition;
                if (definition.Locations.Any(l => l.IsInSource) || definition.ContainingAssembly is ISourceAssemblySymbol)
                    graph.Edge(EdgeType.Calls, _owner, MethodId(definition), At(location));
                else
                {
                    Use(owner, location);
                    Member(definition, location);
                }
                break;

            case IPropertySymbol { ContainingType: { } owner } property when property.ContainingAssembly is not ISourceAssemblySymbol:
                Use(owner, location);
                Member(property, location);
                break;
        }
    }

    // Names in type positions, attributes, and a capitalised receiver such as Registry.LocalMachine.
    bool LooksLikeType(SimpleNameSyntax node)
    {
        ExpressionSyntax whole = node.Parent is QualifiedNameSyntax q && q.Right == node ? q : node;
        if (node.Parent is QualifiedNameSyntax left && left.Left == node) return false;
        if (SyntaxFacts.IsInTypeOnlyContext(whole)) return !node.Ancestors().Any(a => a is BaseListSyntax);
        return node.Parent is MemberAccessExpressionSyntax access && access.Expression == node
            && char.IsUpper(node.Identifier.Text[0]);
    }

    /// <summary>A name that does not resolve, with every qualified name the file's usings allow for it.</summary>
    string Unresolved(TypeSyntax syntax, Location location)
    {
        var written = syntax.ToString().Replace("global::", "");
        var generic = written.IndexOf('<');
        if (generic >= 0) written = written[..generic];

        var names = new List<string> { written };
        if (syntax.Parent is AttributeSyntax || syntax.Parent?.Parent is AttributeSyntax) names.Add(written + "Attribute");

        var namespaces = syntax.SyntaxTree.GetRoot().DescendantNodes().OfType<UsingDirectiveSyntax>()
            .Where(u => u.Alias is null && u.StaticKeyword == default && u.Name is not null)
            .Select(u => u.Name!.ToString());
        var candidates = namespaces.SelectMany(ns => names.Select(n => $"{ns}.{n}")).Concat(names)
            .Distinct().Order(StringComparer.Ordinal).ToList();
        var joined = string.Join(';', candidates);

        return graph.Node(NodeType.ExternalApi, Identity.NodeId(NodeType.ExternalApi, "unresolved", written, joined), written,
            At(location, Confidence.Inferred), (Props.Unresolved, "true"), (Props.Candidates, joined));
    }

    void Use(INamedTypeSymbol type, Location location)
    {
        if (type.TypeKind == TypeKind.Error || type.SpecialType != SpecialType.None) return;
        if (type.ContainingAssembly is ISourceAssemblySymbol || type.Locations.Any(l => l.IsInSource)) return;
        graph.Edge(EdgeType.UsesApi, _owner, External(Name(type), location), At(location));
    }

    void Member(ISymbol member, Location location) =>
        graph.Edge(EdgeType.UsesApi, _owner, External($"{Name(member.ContainingType)}.{member.Name}", location), At(location));

    static string Name(INamedTypeSymbol type) => type.OriginalDefinition.ToDisplayString(Qualified);

    string External(string qualifiedName, Location location) =>
        graph.Node(NodeType.ExternalApi, Identity.NodeId(NodeType.ExternalApi, qualifiedName), qualifiedName,
            At(location), (Props.QualifiedName, qualifiedName));

    string Module(IAssemblySymbol assembly) => modules.GetValueOrDefault(assembly.Name, assembly.Name);

    string InternalTypeId(INamedTypeSymbol type) =>
        Names.TypeId(Module(type.ContainingAssembly), Names.Key(type));

    string TypeNode(INamedTypeSymbol type, Location location) =>
        graph.Node(NodeType.Type, InternalTypeId(type), type.ToDisplayString(), At(location),
            (Props.QualifiedName, type.ToDisplayString()), (Props.Language, "dotnet"));

    // The declaring file emits the node. Ingest drops calls to methods that have none, such as implicit ones.
    string MethodId(IMethodSymbol method) =>
        Names.MethodId(Module(method.ContainingAssembly), Names.Key(method));

    string MethodNode(IMethodSymbol method, Location location) =>
        graph.Node(NodeType.Method, MethodId(method), method.ToDisplayString(), At(location), (Props.Language, "dotnet"));

    Evidence At(Location location, Confidence confidence = Confidence.Source)
    {
        var start = location.GetLineSpan().StartLinePosition;
        return new Evidence(file, start.Line + 1, start.Character + 1, confidence);
    }
}
