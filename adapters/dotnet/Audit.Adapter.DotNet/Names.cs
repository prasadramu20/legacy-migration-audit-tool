using Audit.Schema;
using Microsoft.CodeAnalysis;
using Mono.Cecil;

namespace Audit.Adapter.DotNet;

/// <summary>
/// Logical keys written the way compiled metadata names things, so that source and binaries
/// give the same ID to the same type or method.
/// </summary>
static class Names
{
    public static string TypeId(string assembly, string key) => Identity.NodeId(NodeType.Type, assembly, key);
    public static string MethodId(string assembly, string key) => Identity.NodeId(NodeType.Method, assembly, key);

    /// <summary>A key as people write the name: no arity marks, and '.' between nested types.</summary>
    public static string Readable(string key)
    {
        var text = new System.Text.StringBuilder();
        for (var i = 0; i < key.Length; i++)
        {
            if (key[i] == '`')
                while (i + 1 < key.Length && (key[i + 1] == '`' || char.IsAsciiDigit(key[i + 1]))) i++;
            else text.Append(key[i] is '+' or '/' ? '.' : key[i]);
        }

        return text.ToString().Replace("::", ".");
    }

    // Source symbols.

    public static string Key(INamedTypeSymbol type)
    {
        var definition = type.OriginalDefinition;
        if (definition.ContainingType is { } outer) return $"{Key(outer)}+{definition.MetadataName}";
        var space = definition.ContainingNamespace;
        return space is null || space.IsGlobalNamespace ? definition.MetadataName : $"{space.ToDisplayString()}.{definition.MetadataName}";
    }

    public static string Key(IMethodSymbol method)
    {
        var definition = method.OriginalDefinition;
        var arity = definition.Arity > 0 ? $"``{definition.Arity}" : "";
        var parameters = definition.Parameters.Select(p => Signature(p.Type) + (p.RefKind == RefKind.None ? "" : "&"));
        return $"{Key(definition.ContainingType)}::{definition.MetadataName}{arity}({string.Join(',', parameters)})";
    }

    static string Signature(ITypeSymbol type)
    {
        switch (type)
        {
            case IArrayTypeSymbol array:
                return $"{Signature(array.ElementType)}[{new string(',', array.Rank - 1)}]";
            case IPointerTypeSymbol pointer:
                return Signature(pointer.PointedAtType) + "*";
            case IDynamicTypeSymbol:
                return "System.Object";
            case ITypeParameterSymbol parameter:
                if (parameter.TypeParameterKind == TypeParameterKind.Method) return $"!!{parameter.Ordinal}";
                var position = parameter.Ordinal;
                // Metadata numbers the parameters of a nested type after those of the types around it.
                for (var outer = parameter.DeclaringType?.ContainingType; outer is not null; outer = outer.ContainingType)
                    position += outer.Arity;
                return $"!{position}";
            case INamedTypeSymbol named:
                named = named.TupleUnderlyingType ?? named;
                var arguments = new List<ITypeSymbol>();
                for (var current = named; current is not null; current = current.ContainingType)
                    arguments.InsertRange(0, current.TypeArguments);
                return arguments.Count == 0 ? Key(named) : $"{Key(named)}<{string.Join(',', arguments.Select(Signature))}>";
            default:
                return type.ToDisplayString();
        }
    }

    // Compiled metadata.

    public static string Key(TypeReference type)
    {
        var element = type.GetElementType();
        if (element.DeclaringType is { } outer) return $"{Key(outer)}+{element.Name}";
        return element.Namespace.Length == 0 ? element.Name : $"{element.Namespace}.{element.Name}";
    }

    public static string Key(MethodReference method)
    {
        var element = method.GetElementMethod();
        var arity = element.HasGenericParameters ? $"``{element.GenericParameters.Count}" : "";
        var parameters = element.Parameters.Select(p => Signature(p.ParameterType));
        return $"{Key(element.DeclaringType)}::{element.Name}{arity}({string.Join(',', parameters)})";
    }

    static string Signature(TypeReference type) => type switch
    {
        ArrayType array => $"{Signature(array.ElementType)}[{new string(',', array.Rank - 1)}]",
        ByReferenceType reference => Signature(reference.ElementType) + "&",
        PointerType pointer => Signature(pointer.ElementType) + "*",
        GenericParameter parameter => (parameter.Type == GenericParameterType.Method ? "!!" : "!") + parameter.Position,
        GenericInstanceType generic => $"{Key(generic.ElementType)}<{string.Join(',', generic.GenericArguments.Select(Signature))}>",
        TypeSpecification other => Signature(other.ElementType), // modifiers such as 'in' and 'volatile'
        _ => Key(type),
    };
}
