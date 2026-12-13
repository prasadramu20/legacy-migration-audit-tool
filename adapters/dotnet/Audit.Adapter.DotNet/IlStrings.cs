using Mono.Cecil;
using Mono.Cecil.Cil;

namespace Audit.Adapter.DotNet;

/// <summary>
/// The strings a compiled method puts to use, found by following values along the evaluation stack in
/// instruction order. Branches are not followed, so both arms of a condition are read one after the other.
/// </summary>
static class IlStrings
{
    const int Longest = 20_000;
    static readonly string Hole = SqlText.Hole.ToString();

    /// <param name="Text">SQL, or for a procedure its name, which is null if it is not known.</param>
    public sealed record Found(string? Text, bool Procedure, Instruction At);

    sealed class Builder { public string Text = ""; }
    sealed class Command { public string? Text; public Instruction? Stored; }
    sealed record Address(int Local);

    public static IEnumerable<Found> In(MethodDefinition method)
    {
        var found = new List<Found>();
        var commands = new List<Command>();
        var stack = new Stack<object?>();
        var locals = new Dictionary<object, object?>(); // by index, or by field name where the compiler made a local a field

        object? Pop() => stack.Count > 0 ? stack.Pop() : null;
        static string Text(object? value) => value as string ?? Hole;
        static string Cut(string value) => value.Length > Longest ? value[..Longest] : value;
        void Use(object? value, Instruction at) { if (value is string s) found.Add(new Found(s, false, at)); }

        foreach (var i in method.Body.Instructions)
        {
            var code = i.OpCode.Code;
            if (i.Operand is string literal) { stack.Push(literal); continue; }
            if (code == Code.Ldsfld && i.Operand is FieldReference shared) { stack.Push(Initial(shared, method.Module)); continue; }
            if (Local(i, Code.Stloc_0, Code.Stloc_S, Code.Stloc) is { } stored) { locals[stored] = Pop(); continue; }
            if (Local(i, Code.Ldloc_0, Code.Ldloc_S, Code.Ldloc) is { } loaded) { stack.Push(locals.GetValueOrDefault(loaded)); continue; }
            if (code is Code.Ldloca or Code.Ldloca_S) { stack.Push(new Address(((VariableReference)i.Operand).Index)); continue; }
            if (code == Code.Stfld && i.Operand is FieldReference hoisted && Generated(hoisted)) { locals[hoisted.Name] = Pop(); Pop(); continue; }
            if (code == Code.Ldfld && i.Operand is FieldReference kept && Generated(kept)) { Pop(); stack.Push(locals.GetValueOrDefault(kept.Name)); continue; }
            if (code == Code.Dup) { stack.Push(stack.Count > 0 ? stack.Peek() : null); continue; }
            if (code == Code.Newarr) { Pop(); stack.Push(new SortedDictionary<int, object?>()); continue; }
            if (Number(i) is { } number) { stack.Push(number); continue; }
            if (code == Code.Stelem_Ref)
            {
                var value = Pop();
                var index = Pop();
                if (Pop() is SortedDictionary<int, object?> array && index is int at) { array[at] = value; Use(value, i); }
                continue;
            }

            // One arm of a condition that yields a value: take it off before the other arm puts its own on.
            if (code is Code.Br or Code.Br_S && stack.Count > 0 && stack.Peek() is string) { Use(Pop(), i); continue; }

            if (i.Operand is MethodReference call)
            {
                var values = new object?[call.Parameters.Count];
                for (var p = values.Length - 1; p >= 0; p--) values[p] = Pop();
                var target = call.HasThis && code != Code.Newobj ? Pop() : null;
                var type = call.DeclaringType.FullName;
                var builder = target is Address a ? locals.GetValueOrDefault(a.Local) as Builder : target as Builder;
                object? result = null;

                // ToString on a StringBuilder is compiled as a call to Object.ToString.
                if (call.Name is "ToString" or "ToStringAndClear" && builder is not null) result = builder.Text;
                else if (type == "System.String" && call.Name is "Concat" or "Format")
                {
                    var parts = values is [SortedDictionary<int, object?> only] ? only.Values.ToArray()
                        : values is [var head, SortedDictionary<int, object?> rest] ? [head, .. rest.Values]
                        : values;
                    result = call.Name == "Concat" ? Cut(string.Concat(parts.Select(Text))) : Text(parts.FirstOrDefault());
                }
                else if (type is "System.Text.StringBuilder" or "System.Runtime.CompilerServices.DefaultInterpolatedStringHandler")
                {
                    if (call.Name == ".ctor")
                    {
                        var made = new Builder { Text = values is [string start, ..] ? start : "" };
                        if (target is Address address) locals[address.Local] = made;
                        result = made;
                    }
                    else if (call.Name.StartsWith("Append") && builder is not null)
                    {
                        if (values.Length > 0) builder.Text = Cut(builder.Text + Text(values[0]));
                        if (call.Name == "AppendLine") builder.Text = Cut(builder.Text + "\n");
                        result = builder;
                    }
                }
                else if (code == Code.Newobj && call.DeclaringType.Name.EndsWith("Command", StringComparison.Ordinal))
                {
                    var command = new Command { Text = values is [string text, ..] ? text : null };
                    commands.Add(command);
                    foreach (var value in values) Use(value, i);
                    result = command;
                }
                else if (call.Name == "set_CommandText" && target is Command named)
                {
                    named.Text = values is [string text] ? text : null;
                    foreach (var value in values) Use(value, i);
                }
                else if (call.Name == "set_CommandType" && values is [4]) // CommandType.StoredProcedure
                {
                    if (target is Command marked) marked.Stored = i;
                    else found.Add(new Found(null, true, i));
                }
                else
                {
                    foreach (var value in values) Use(value, i);
                    // Such as connection.CreateCommand(), whose text is set afterwards.
                    if (call.ReturnType.Name.EndsWith("Command", StringComparison.Ordinal))
                    {
                        var command = new Command();
                        commands.Add(command);
                        result = command;
                    }
                }

                if (code == Code.Newobj || call.ReturnType.FullName != "System.Void") stack.Push(result);
                continue;
            }

            if (code is Code.Stfld or Code.Stsfld or Code.Ret && stack.Count > 0) Use(stack.Peek(), i);
            for (var n = Pops(i.OpCode.StackBehaviourPop); n > 0; n--) Pop();
            for (var n = Pushes(i.OpCode.StackBehaviourPush); n > 0; n--) stack.Push(null);
        }

        foreach (var command in commands)
            if (command.Stored is { } at)
                found.Add(new Found(command.Text, true, at));

        return found;
    }

    static bool Generated(FieldReference field) => field.DeclaringType.Name.StartsWith('<');

    /// <summary>The literal a static read-only string is given where it is declared, in this assembly.</summary>
    static object? Initial(FieldReference reference, ModuleDefinition module)
    {
        if (reference.DeclaringType.GetElementType() is not TypeDefinition type || type.Module != module) return null;
        var field = type.Fields.FirstOrDefault(f => f.Name == reference.Name);
        if (field is not { IsInitOnly: true }) return null;
        var constructor = type.Methods.FirstOrDefault(m => m.Name == ".cctor" && m.HasBody);
        var store = constructor?.Body.Instructions.FirstOrDefault(i =>
            i.OpCode.Code == Code.Stsfld && ((FieldReference)i.Operand).Name == field.Name);
        return store?.Previous?.Operand as string;
    }

    static int? Number(Instruction i) => i.OpCode.Code switch
    {
        >= Code.Ldc_I4_0 and <= Code.Ldc_I4_8 => i.OpCode.Code - Code.Ldc_I4_0,
        Code.Ldc_I4_S => (sbyte)i.Operand,
        Code.Ldc_I4 => (int)i.Operand,
        _ => null,
    };

    static int? Local(Instruction i, Code first, Code shortForm, Code longForm) =>
        i.OpCode.Code >= first && i.OpCode.Code <= first + 3 ? i.OpCode.Code - first
        : i.OpCode.Code == shortForm || i.OpCode.Code == longForm ? ((VariableReference)i.Operand).Index
        : null;

    static int Pops(StackBehaviour behaviour) => behaviour is StackBehaviour.Pop0 or StackBehaviour.PopAll or StackBehaviour.Varpop
        ? 0
        : behaviour.ToString().Split('_').Length;

    static int Pushes(StackBehaviour behaviour) =>
        behaviour is StackBehaviour.Push0 or StackBehaviour.Varpush ? 0 : behaviour == StackBehaviour.Push1_push1 ? 2 : 1;
}
