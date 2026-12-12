// Spike: which v0.1 blockers can be found in compiled .NET Framework assemblies with Mono.Cecil?
// Throwaway code. Assemblies are read as files; nothing is loaded or resolved.
using Mono.Cecil;
using Mono.Cecil.Cil;

foreach (var path in args)
{
    var symbols = File.Exists(Path.ChangeExtension(path, ".pdb"));
    using var module = ModuleDefinition.ReadModule(path, new ReaderParameters { ReadSymbols = symbols });
    Console.WriteLine($"## {module.Name}  runtime={module.Runtime} symbols={symbols}");
    foreach (var a in module.Assembly.CustomAttributes.Where(a => a.AttributeType.Name == "TargetFrameworkAttribute"))
        Console.WriteLine($"  target-attribute {a.ConstructorArguments[0].Value}");
    foreach (var r in module.AssemblyReferences) Console.WriteLine($"  reference {r.Name}");

    foreach (var type in module.GetTypes().Where(t => t.Name != "<Module>"))
    {
        if (type.BaseType is { } b && b.FullName != "System.Object") Console.WriteLine($"  inherits {type.FullName} : {b.FullName} [{b.Scope.Name}]");
        foreach (var i in type.Interfaces) Console.WriteLine($"  implements {type.FullName} : {i.InterfaceType.FullName}");
        if (type.IsImport) Console.WriteLine($"  com-import {type.FullName}");
        foreach (var a in type.CustomAttributes) Console.WriteLine($"  attribute {type.FullName} [{a.AttributeType.FullName}]");
        foreach (var f in type.Fields.Where(f => f.IsStatic && !f.IsInitOnly && !f.IsLiteral && !f.Name.Contains('<')))
            Console.WriteLine($"  mutable-static {f.FullName}");

        foreach (var method in type.Methods.Where(m => m.HasBody))
        {
            foreach (var instruction in method.Body.Instructions)
            {
                if (instruction.Operand is not MemberReference member) continue;
                var owner = member is TypeReference t ? t : member.DeclaringType;
                if (owner is null || owner.Scope.Name == module.Name) continue;
                Console.WriteLine($"  uses {owner.FullName}::{(member is TypeReference ? "(type)" : member.Name)} in {type.Name}.{method.Name} {Where(method, instruction)}");
            }
            foreach (var h in method.Body.ExceptionHandlers.Where(h => h.HandlerType == ExceptionHandlerType.Catch))
            {
                var body = new List<string>();
                for (var i = h.HandlerStart; i is not null && i != h.HandlerEnd; i = i.Next) body.Add(i.OpCode.Name);
                var empty = body.All(o => o is "pop" or "nop" or "leave" or "leave.s");
                Console.WriteLine($"  catch {h.CatchType.Name} empty={empty} il=[{string.Join(' ', body)}] in {type.Name}.{method.Name} {Where(method, h.HandlerStart)}");
            }
        }
    }
}

static string Where(MethodDefinition method, Instruction at)
{
    var point = method.DebugInformation.SequencePoints.LastOrDefault(p => p.Offset <= at.Offset && !p.IsHidden);
    return point is null ? "(no line)" : $"@{Path.GetFileName(point.Document.Url)}:{point.StartLine}";
}
