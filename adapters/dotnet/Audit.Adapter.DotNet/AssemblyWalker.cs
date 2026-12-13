using System.Text.RegularExpressions;
using Audit.Schema;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace Audit.Adapter.DotNet;

/// <summary>Walks one assembly into the same nodes and edges the source path produces.</summary>
sealed partial class AssemblyWalker(
    GraphBuilder graph, ModuleDefinition module, (string Key, string Name) self, string file, IReadOnlyDictionary<string, string> modules, Extending extending)
{
    sealed record MethodContext(IExtensionGraph Graph, string Owner, string Type, Func<Instruction, Evidence> Where) : IMethodContext
    {
        public Evidence At(Instruction instruction) => Where(instruction);
    }

    /// <summary>Types that say nothing about migration. The source path leaves them out too.</summary>
    static readonly HashSet<string> Basic = new(StringComparer.Ordinal)
    {
        "System.Object", "System.ValueType", "System.Enum", "System.Delegate", "System.MulticastDelegate", "System.Void",
        "System.Boolean", "System.Char", "System.SByte", "System.Byte", "System.Int16", "System.UInt16", "System.Int32",
        "System.UInt32", "System.Int64", "System.UInt64", "System.Decimal", "System.Single", "System.Double",
        "System.String", "System.IntPtr", "System.UIntPtr", "System.Array", "System.DateTime", "System.IDisposable",
    };

    string _moduleId = "";

    public void Walk()
    {
        _moduleId = graph.Module(self.Key, self.Name, TargetFramework(), null, At(self.Name));

        foreach (var reference in module.AssemblyReferences)
            if (modules.TryGetValue(reference.Name, out var known))
                graph.Edge(EdgeType.DependsOn, _moduleId, GraphBuilder.ModuleId(known), At(self.Name));

        foreach (var type in module.GetTypes())
        {
            if (Written(type) is not { } declared || IsEmbedded(declared)) continue;
            var generated = declared != type;
            var typeId = generated ? TypeIdOf(declared) : TypeNode(type);

            if (!generated)
            {
                var name = Names.Readable(Names.Key(type));
                if (type.BaseType is { } parent) Base(EdgeType.Inherits, typeId, parent, name);
                foreach (var implemented in type.Interfaces)
                    Base(type.IsInterface ? EdgeType.Inherits : EdgeType.Implements, typeId, implemented.InterfaceType, name);
                Attributes(typeId, type, name);
                // These are flags in metadata, not attributes, but source names them as attributes.
                if (type.IsImport) Api(typeId, typeId, "System.Runtime.InteropServices.ComImportAttribute", At(name));
                Security(typeId, type, name);
                foreach (var field in type.Fields.Where(f => !IsGenerated(f.Name)))
                {
                    if (type.IsEnum) continue;
                    if (field is { IsStatic: true, IsLiteral: false } && (!field.IsInitOnly || IsCollection(field.FieldType))
                        && !IsGeneratedCode(type))
                        graph.Has(typeId, Constructs.StaticMutableState, At(name));
                    if (field.HasConstant && field.Constant is string constant && Patterns.Secret(field.Name, constant))
                        graph.Has(typeId, Constructs.HardcodedSecret, At(name));
                    Use(typeId, field.FieldType, At(name));
                    Refer(typeId, field.FieldType, At(name));
                    Attributes(typeId, field, name);
                }
                foreach (var property in type.Properties) Attributes(typeId, property, name);
            }

            foreach (var method in type.Methods) Method(typeId, declared, method, generated || IsGenerated(method.Name));
        }
    }

    static bool IsGeneratedCode(TypeDefinition type) =>
        type.CustomAttributes.Any(a => a.AttributeType.FullName == "System.CodeDom.Compiler.GeneratedCodeAttribute");

    void Method(string typeId, TypeDefinition declared, MethodDefinition method, bool generated)
    {
        // Lambdas, iterators and async methods belong to the method that was written.
        var written = generated ? null : method;
        if (generated)
        {
            var hint = SourceName(method.Name) ?? SourceName(method.DeclaringType.Name);
            var matches = declared.Methods.Where(m => m.Name == hint).Take(2).ToList();
            if (matches.Count == 1) written = matches[0];
        }

        var owner = written is null ? typeId : Owner(typeId, written);
        var typeName = Names.Readable(Names.Key(declared));
        var member = written is null || owner == typeId ? typeName : $"{typeName}.{written.Name.TrimStart('.')}";

        if (!generated)
        {
            Attributes(owner, method, member);
            Security(owner, method, member);
            Use(owner, method.ReturnType, At(member));
            foreach (var parameter in method.Parameters) Use(owner, parameter.ParameterType, At(member));
            foreach (var used in method.Parameters.Select(p => p.ParameterType).Prepend(method.ReturnType)) Refer(typeId, used, At(member));
        }

        if (!method.HasBody) return;
        // Counted from IL, so it can differ from source. Bodies the compiler moved elsewhere are not counted.
        if (!generated && owner != typeId)
            graph.SetIfAbsent(owner, Props.Complexity, Complexity(method.Body).ToString(System.Globalization.CultureInfo.InvariantCulture));
        foreach (var handler in method.Body.ExceptionHandlers)
            if (handler.CatchType is { } caught) UseFrom(typeId, owner, caught, At(member));

        // Only a constructor can hold what source declares on the type, as a field initializer.
        var initializer = written?.IsConstructor == true;
        SequencePoint? line = null;
        var lines = new Dictionary<Instruction, SequencePoint?>();
        var literals = new List<string>(); // of the expression being built
        foreach (var instruction in method.Body.Instructions)
        {
            if (method.DebugInformation.GetSequencePoint(instruction) is { IsHidden: false } point) line = point;
            lines[instruction] = line;
            Literals(typeId, owner, initializer, instruction, literals, At(member, line));
            if (IsFileWriter(instruction)) Has(typeId, owner, initializer, Constructs.FileWriter, At(member, line));
            if (instruction.Operand is MemberReference operand)
            {
                Refer(typeId, operand as TypeReference ?? operand.DeclaringType, At(member, line));
                if (operand is GenericInstanceMethod made)
                    foreach (var argument in made.GenericArguments) Refer(typeId, argument, At(member, line));
            }

            switch (instruction.Operand)
            {
                case MethodReference call: Call(typeId, owner, call, At(member, line)); break;
                case FieldReference field: UseFrom(typeId, owner, field.DeclaringType, At(member, line)); break;
                case TypeReference type: UseFrom(typeId, owner, type, At(member, line)); break;
            }
        }

        Catches(typeId, owner, initializer, method, member, lines);
        if (extending.Any)
        {
            var context = new MethodContext(graph, owner, typeId, i => At(member, lines.GetValueOrDefault(i)));
            extending.Run(file, e => e.Method(method, context));
        }

        // A local has no line of its own, so it counts only where no instruction showed the type.
        foreach (var name in method.Body.Variables.SelectMany(v => ExternalTypes(v.VariableType)))
        {
            var to = External(name, At(member));
            if (!graph.HasEdge(EdgeType.UsesApi, owner, to) && !graph.HasEdge(EdgeType.UsesApi, typeId, to))
                Api(typeId, owner, name, At(member));
        }
    }

    static int Complexity(MethodBody body) => 1
        + body.Instructions.Sum(i => i.Operand is Instruction[] cases ? cases.Length : i.OpCode.FlowControl == FlowControl.Cond_Branch ? 1 : 0)
        + body.ExceptionHandlers.Count(h => h.HandlerType is ExceptionHandlerType.Catch or ExceptionHandlerType.Filter);

    /// <summary>Hard-coded secrets and SQL built from strings, read from the string literals of a method.</summary>
    void Literals(string typeId, string owner, bool initializer, Instruction instruction, List<string> literals, Evidence at)
    {
        if (instruction.Operand is string text)
        {
            literals.Add(text);
            var next = instruction.Next;
            var target = next?.OpCode.Code switch
            {
                Code.Stfld or Code.Stsfld => ((FieldReference)next.Operand).Name,
                Code.Call or Code.Callvirt when next.Operand is MethodReference call && call.Name.StartsWith("set_") => call.Name[4..],
                _ => null,
            };
            if (Patterns.Secret(target, text)) Has(typeId, owner, initializer, Constructs.HardcodedSecret, at);
        }
        else if (instruction.Operand is MethodReference call
            && (call.DeclaringType.FullName == "System.String" && call.Name is "Concat" or "Format"
                || call.DeclaringType.Name == "DefaultInterpolatedStringHandler" && call.Name == "ToStringAndClear"
                || call.DeclaringType.FullName == "System.Text.StringBuilder" && call.Name == "ToString"))
        {
            if (SqlWithValue(literals))
                Has(typeId, owner, initializer, Constructs.SqlConcatenation, at);
            literals.Clear();
        }
        else if (instruction.OpCode.Code is Code.Stfld or Code.Stsfld or Code.Ret
            || instruction.OpCode.FlowControl is FlowControl.Branch or FlowControl.Cond_Branch)
        {
            literals.Clear();
        }
    }

    /// <summary>
    /// The literals of a string being built, read as SQL. A format string shows where values go. Otherwise
    /// one is taken to go between each two literals, and after the last where its text leads up to one.
    /// </summary>
    static bool SqlWithValue(List<string> literals)
    {
        var start = literals.FindIndex(Patterns.Sql);
        if (start < 0) return false;

        var pieces = Placeholder().Split(literals[start]);
        var format = pieces.Length > 1;
        if (!format) pieces = [.. literals.Skip(start)];

        var parts = pieces.SelectMany((p, i) => i == 0 ? [p] : new[] { null, p }).ToList();
        if (!format && Patterns.AwaitsValue(pieces[^1])) parts.Add(null);
        return Patterns.SqlWithValue(parts);
    }

    [GeneratedRegex(@"\{\d+[^{}]*\}")]
    private static partial Regex Placeholder();

    /// <summary>Whether an instruction creates a writer on a file, or on a stream not known to be something else.</summary>
    static bool IsFileWriter(Instruction instruction)
    {
        if (instruction.OpCode.Code != Code.Newobj || instruction.Operand is not MethodReference constructor
            || constructor.DeclaringType.FullName != "System.IO.StreamWriter" || constructor.Parameters.Count == 0)
            return false;
        if (constructor.Parameters[0].ParameterType.FullName == "System.String") return true;

        var source = Source(instruction.Previous);
        if (source is not null && Local(source, Code.Ldloc_0, Code.Ldloc_S, Code.Ldloc) is { } index)
        {
            var stored = source.Previous;
            while (stored is not null && Local(stored, Code.Stloc_0, Code.Stloc_S, Code.Stloc) != index) stored = stored.Previous;
            source = Source(stored?.Previous);
        }

        return source?.Operand switch
        {
            MethodReference { Name: ".ctor" } created => !Patterns.IsNotAFileStream(created.DeclaringType.Name),
            MethodReference call => !Patterns.OpensNetworkStream(call.Name.StartsWith("get_") ? call.Name[4..] : call.Name),
            _ => true,
        };
    }

    /// <summary>
    /// The nearest instruction back that could have supplied the stream. Those that only supply the other
    /// arguments, such as an encoding, are passed over.
    /// </summary>
    static Instruction? Source(Instruction? i)
    {
        while (i is not null && (i.Operand is MethodReference { DeclaringType.Namespace: "System.Text" }
                   || i.Operand is not MethodReference && i.Operand is not FieldReference && Local(i, Code.Ldloc_0, Code.Ldloc_S, Code.Ldloc) is null
                      && i.OpCode.Code is not (Code.Ldarg or Code.Ldarg_S or >= Code.Ldarg_0 and <= Code.Ldarg_3)))
            i = i.Previous;
        return i;
    }

    void Catches(string typeId, string owner, bool initializer, MethodDefinition method, string member, Dictionary<Instruction, SequencePoint?> lines)
    {
        foreach (var handler in method.Body.ExceptionHandlers.Where(h => h.HandlerType is ExceptionHandlerType.Catch or ExceptionHandlerType.Filter))
        {
            var body = new List<Instruction>();
            for (var i = handler.HandlerStart; i is not null && i != handler.HandlerEnd; i = i.Next) body.Add(i);

            var calls = body.Select(i => i.Operand).OfType<MethodReference>().ToList();
            // The compiler's own catch, which hands the exception of an async method to its task.
            if (IsGenerated(method.DeclaringType.Name) && calls.Any(c => c.Name == "SetException")) continue;

            // An empty block only drops the exception and jumps out.
            var empty = body.All(i => i.OpCode.Code is Code.Nop or Code.Pop or Code.Leave or Code.Leave_S);
            if (!empty && (UsesException(body) || body.Any(i => i.OpCode.Code is Code.Throw or Code.Rethrow)
                || calls.Any(c => Patterns.Logs($"{Names.Readable(Names.Key(c.DeclaringType))}.{c.Name}"))))
                continue;

            lines.TryGetValue(handler.HandlerStart, out var line);
            Has(typeId, owner, initializer, empty ? Constructs.EmptyCatch : Constructs.SilentCatch, At(member, line));
        }
    }

    /// <summary>
    /// The exception arrives on the stack. A block that ignores it pops it, or stores it in a local that
    /// is never loaded. Anything else reads it.
    /// </summary>
    static bool UsesException(List<Instruction> handler)
    {
        var first = handler.FirstOrDefault(i => i.OpCode.Code != Code.Nop);
        if (first is null || first.OpCode.Code == Code.Pop) return false;
        if (Local(first, Code.Stloc_0, Code.Stloc_S, Code.Stloc) is not { } stored) return true;
        return handler.Any(i => Local(i, Code.Ldloc_0, Code.Ldloc_S, Code.Ldloc) == stored
            || i.OpCode.Code is Code.Ldloca or Code.Ldloca_S && ((VariableReference)i.Operand).Index == stored);
    }

    static int? Local(Instruction i, Code first, Code shortForm, Code longForm) =>
        i.OpCode.Code >= first && i.OpCode.Code <= first + 3 ? i.OpCode.Code - first
        : i.OpCode.Code == shortForm || i.OpCode.Code == longForm ? ((VariableReference)i.Operand).Index
        : null;

    /// <summary>Code Access Security written as declarations, which metadata keeps apart from attributes.</summary>
    void Security(string owner, ISecurityDeclarationProvider provider, string member)
    {
        if (!provider.HasSecurityDeclarations) return;
        foreach (var declaration in provider.SecurityDeclarations)
        {
            try
            {
                foreach (var attribute in declaration.SecurityAttributes) Use(owner, attribute.AttributeType, At(member));
            }
            // Old declarations are XML that cannot be decoded without resolving references.
            catch (Exception e) when (e is AssemblyResolutionException or NotSupportedException or ArgumentException) { }
        }
    }

    /// <summary>As <see cref="Api"/>: where source records the pattern against the type, follow it.</summary>
    void Has(string typeId, string owner, bool initializer, string construct, Evidence at)
    {
        var to = GraphBuilder.ConstructId(construct);
        var from = initializer && !graph.HasEdge(EdgeType.Has, owner, to) && graph.HasEdge(EdgeType.Has, typeId, to)
            ? typeId
            : owner;
        graph.Has(from, construct, at);
    }

    static bool IsCollection(TypeReference type) =>
        type.Name.Split('`')[0] is "Dictionary" or "List" or "HashSet" or "Queue" or "Stack" or "Hashtable" or "ArrayList";

    /// <summary>The node that stands for a method: the method, or its type where source has no method node.</summary>
    string Owner(string typeId, MethodDefinition method)
    {
        // The source path records accessors against their type.
        if (method.IsGetter || method.IsSetter || method.IsAddOn || method.IsRemoveOn) return typeId;

        var key = Names.Key(method);
        var id = Names.MethodId(self.Key, key);
        if (graph.SourceMethodFor(typeId, method.Name, method.Parameters.Count, id) is { } fromSource) return fromSource;
        if (method.IsConstructor && graph.FromSource(typeId)) return typeId; // implicit in source

        var name = Names.Readable(key);
        graph.Node(NodeType.Method, id, name, At(name), (Props.Language, "dotnet"));
        graph.Edge(EdgeType.Contains, typeId, id, At(name));
        return id;
    }

    void Call(string typeId, string owner, MethodReference call, Evidence at)
    {
        if (call is GenericInstanceMethod generic)
            foreach (var argument in generic.GenericArguments) UseFrom(typeId, owner, argument, at);

        var declaring = call.DeclaringType;
        if (declaring is ArrayType array) { UseFrom(typeId, owner, array.ElementType, at); return; }
        if (declaring is GenericInstanceType instance)
            foreach (var argument in instance.GenericArguments) UseFrom(typeId, owner, argument, at);

        var accessor = call.Name.StartsWith("get_") || call.Name.StartsWith("set_");
        var special = accessor || call.Name.StartsWith("add_") || call.Name.StartsWith("remove_") || call.Name.StartsWith("op_");
        var constructor = call.Name is ".ctor" or ".cctor";

        if (AssemblyOf(declaring) is { } target)
        {
            if (!special && !constructor && !IsGenerated(call.Name) && !IsGenerated(declaring.Name))
                graph.Edge(EdgeType.Calls, owner, Names.MethodId(target, Names.Key(call)), at);
            return;
        }

        UseFrom(typeId, owner, declaring, at);
        if (!constructor && (accessor || !special) && !IsBasic(declaring))
        {
            var member = accessor ? call.Name[4..] : call.Name;
            Api(typeId, owner, $"{Names.Readable(Names.Key(declaring))}.{member}", at);
        }
    }

    /// <summary>Which of the estate's own types a type refers to: what a part cannot be split off without.</summary>
    void Refer(string typeId, TypeReference? type, Evidence at)
    {
        switch (type)
        {
            case null or GenericParameter or FunctionPointerType:
                return;
            case GenericInstanceType generic:
                foreach (var argument in generic.GenericArguments) Refer(typeId, argument, at);
                Refer(typeId, generic.ElementType, at);
                return;
            case TypeSpecification wrapper:
                Refer(typeId, wrapper.ElementType, at);
                return;
        }

        if (AssemblyOf(type) is not { } target || IsGenerated(type.Name)) return;
        var to = Names.TypeId(target, Names.Key(type));
        if (to != typeId && !graph.HasEdge(EdgeType.References, typeId, to)) graph.Edge(EdgeType.References, typeId, to, at);
    }

    void Base(EdgeType kind, string typeId, TypeReference parent, string member)
    {
        if (parent is GenericInstanceType generic)
            foreach (var argument in generic.GenericArguments) Use(typeId, argument, At(member));
        if (IsBasic(parent)) return;

        var to = AssemblyOf(parent) is { } target
            ? Names.TypeId(target, Names.Key(parent))
            : External(Names.Readable(Names.Key(parent)), At(member));
        graph.Edge(kind, typeId, to, At(member));
    }

    void Attributes(string owner, ICustomAttributeProvider provider, string member)
    {
        if (!provider.HasCustomAttributes) return;
        foreach (var attribute in provider.CustomAttributes)
        {
            // The compiler adds these; nobody wrote them.
            if (attribute.AttributeType.Namespace is "System.Runtime.CompilerServices" or "System.Diagnostics") continue;
            Use(owner, attribute.AttributeType, At(member));
        }
    }

    void UseFrom(string typeId, string owner, TypeReference type, Evidence at)
    {
        foreach (var name in ExternalTypes(type)) Api(typeId, owner, name, at);
    }

    void Use(string owner, TypeReference type, Evidence at) => UseFrom(owner, owner, type, at);

    /// <summary>
    /// A field initializer is compiled into a constructor, but source records it against the type.
    /// Following source keeps it one finding.
    /// </summary>
    void Api(string typeId, string owner, string name, Evidence at)
    {
        var to = External(name, at);
        var from = owner != typeId && !graph.HasEdge(EdgeType.UsesApi, owner, to) && graph.HasEdge(EdgeType.UsesApi, typeId, to)
            ? typeId
            : owner;
        graph.Edge(EdgeType.UsesApi, from, to, at);
    }

    IEnumerable<string> ExternalTypes(TypeReference type)
    {
        switch (type)
        {
            case GenericParameter or FunctionPointerType:
                yield break;
            case GenericInstanceType generic:
                foreach (var name in generic.GenericArguments.Prepend(generic.ElementType).SelectMany(ExternalTypes)) yield return name;
                yield break;
            case TypeSpecification wrapper:
                foreach (var name in ExternalTypes(wrapper.ElementType)) yield return name;
                yield break;
            default:
                if (!IsBasic(type) && AssemblyOf(type) is null && !IsGenerated(type.Name)) yield return Names.Readable(Names.Key(type));
                yield break;
        }
    }

    static bool IsBasic(TypeReference type) => Basic.Contains(Names.Key(type));

    /// <summary>The scanned assembly that declares a type, or null if it is outside the estate.</summary>
    string? AssemblyOf(TypeReference type)
    {
        var scope = type.GetElementType().Scope;
        if (scope is ModuleDefinition) return self.Key;
        return scope is AssemblyNameReference reference && modules.TryGetValue(reference.Name, out var known) ? known : null;
    }

    string TypeIdOf(TypeDefinition type) => Names.TypeId(self.Key, Names.Key(type));

    string TypeNode(TypeDefinition type)
    {
        var name = Names.Readable(Names.Key(type));
        var id = TypeIdOf(type);
        graph.Node(NodeType.Type, id, name, At(name), (Props.QualifiedName, name), (Props.Language, "dotnet"));
        graph.Edge(EdgeType.Contains, type.DeclaringType is { } outer ? TypeIdOf(outer) : _moduleId, id, At(name));
        return id;
    }

    string External(string qualifiedName, Evidence at) =>
        graph.Node(NodeType.ExternalApi, Identity.NodeId(NodeType.ExternalApi, qualifiedName), qualifiedName, at,
            (Props.QualifiedName, qualifiedName));

    /// <summary>
    /// The written type that holds this one, or null for types the compiler invented on their own,
    /// such as &lt;Module&gt;.
    /// </summary>
    static TypeDefinition? Written(TypeDefinition type)
    {
        var current = type;
        while (current is not null && IsGenerated(current.Name)) current = current.DeclaringType;
        return current;
    }

    /// <summary>An attribute type the compiler copied into the assembly for its own use.</summary>
    static bool IsEmbedded(TypeDefinition type) =>
        type.HasCustomAttributes && type.CustomAttributes.Any(a => a.AttributeType.FullName == "Microsoft.CodeAnalysis.EmbeddedAttribute");

    static bool IsGenerated(string name) => name.StartsWith('<');

    /// <summary>"Save" from compiler names such as &lt;Save&gt;b__0 or &lt;Save&gt;d__3.</summary>
    static string? SourceName(string generated)
    {
        var end = generated.IndexOf('>');
        return generated.StartsWith('<') && end > 1 ? generated[1..end] : null;
    }

    /// <summary>Absent from assemblies built for 3.5 and earlier, where it stays unknown.</summary>
    public string TargetFramework()
    {
        var attribute = module.Assembly.CustomAttributes
            .FirstOrDefault(a => a.AttributeType.FullName == "System.Runtime.Versioning.TargetFrameworkAttribute");
        try
        {
            if (attribute?.ConstructorArguments is [{ Value: string text }, ..])
            {
                var version = text.Split("Version=v").Last().Split(',')[0];
                if (text.StartsWith(".NETFramework")) return "net" + version.Replace(".", "");
                if (text.StartsWith(".NETCoreApp")) return "net" + version;
                if (text.StartsWith(".NETStandard")) return "netstandard" + version;
                if (text.StartsWith("Silverlight")) return "silverlight" + version;
            }
        }
        catch (AssemblyResolutionException) { }

        // Silverlight has its own mscorlib, told apart by who signed it.
        return module.AssemblyReferences.Any(r => r.Name == "mscorlib" && r.PublicKeyToken is { Length: > 0 } token
            && Convert.ToHexStringLower(token) == "7cec85d7bea7798e")
            ? "silverlight"
            : "unknown";
    }

    /// <summary>
    /// The location is the assembly and member. A line from the symbols is added by file name only,
    /// because the full path is that of whoever built it.
    /// </summary>
    Evidence At(string member, SequencePoint? point = null) =>
        new(file, 0, 0, Confidence.Binary,
            point is null ? member : $"{member}, {point.Document.Url.Split('/', '\\')[^1]}:{point.StartLine}");
}
