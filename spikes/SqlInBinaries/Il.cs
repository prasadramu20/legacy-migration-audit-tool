using Mono.Cecil;
using Mono.Cecil.Cil;

/// <summary>
/// The strings a method builds, found by following values along the evaluation stack in instruction order.
/// Branches are not followed, so both arms of a condition are read one after the other.
/// </summary>
static class Il
{
    sealed class Builder { public string Text = ""; }

    static readonly string Hole = Tokenizer.Hole.ToString();

    public static IEnumerable<string> Strings(MethodDefinition method)
    {
        var found = new List<string>();
        var stack = new Stack<object?>();
        var locals = new Dictionary<int, object?>();
        var builders = new List<Builder>();

        object? Pop() => stack.Count > 0 ? stack.Pop() : null;
        static string Text(object? value) => value as string ?? Hole;
        void Sink(object? value) { if (value is string s) found.Add(s); }

        foreach (var i in method.Body.Instructions)
        {
            var code = i.OpCode.Code;
            if (i.Operand is string literal) { stack.Push(literal); continue; }
            if (code == Code.Ldsfld && i.Operand is FieldReference field) { stack.Push(Initial(field)); continue; }
            if (Local(i, Code.Stloc_0, Code.Stloc_S, Code.Stloc) is { } stored) { locals[stored] = Pop(); continue; }
            if (Local(i, Code.Ldloc_0, Code.Ldloc_S, Code.Ldloc) is { } loaded) { stack.Push(locals.GetValueOrDefault(loaded)); continue; }
            if (code == Code.Dup) { stack.Push(stack.Count > 0 ? stack.Peek() : null); continue; }
            if (code == Code.Newarr) { Pop(); stack.Push(new SortedDictionary<int, object?>()); continue; }
            if (code.ToString().StartsWith("Ldc_I4")) { stack.Push(Number(i)); continue; }
            if (code is Code.Stelem_Ref)
            {
                var value = Pop(); var index = Pop();
                if (Pop() is SortedDictionary<int, object?> array && index is int at) array[at] = value;
                continue;
            }

            if (i.Operand is MethodReference call)
            {
                var count = call.Parameters.Count;
                var values = new object?[count];
                for (var p = count - 1; p >= 0; p--) values[p] = Pop();
                var target = call.HasThis && code != Code.Newobj ? Pop() : null;
                var type = call.DeclaringType.FullName;
                object? result = null;

                // ToString on a StringBuilder is compiled as a call to Object.ToString.
                if (call.Name == "ToString" && target is Builder from) result = from.Text;
                else if (type == "System.String" && call.Name is "Concat" or "Format")
                {
                    var parts = values is [SortedDictionary<int, object?> only] ? only.Values.ToArray()
                        : values is [var head, SortedDictionary<int, object?> rest] ? [head, .. rest.Values] : values;
                    result = call.Name == "Concat" ? string.Concat(parts.Select(Text)) : Text(parts.FirstOrDefault());
                }
                else if (type == "System.Text.StringBuilder")
                {
                    if (code == Code.Newobj)
                    {
                        var builder = new Builder { Text = values is [string start] ? start : "" };
                        builders.Add(builder);
                        result = builder;
                    }
                    else if (call.Name.StartsWith("Append") && target is Builder into)
                    {
                        into.Text += values.Length > 0 ? Text(values[0]) : "";
                        result = into;
                    }
                }
                else
                {
                    foreach (var value in values) Sink(value);
                }

                if (code == Code.Newobj || call.ReturnType.FullName != "System.Void") stack.Push(result);
                continue;
            }

            if (code is Code.Stfld or Code.Stsfld or Code.Ret && stack.Count > 0) Sink(stack.Peek());
            for (var n = Pops(i.OpCode.StackBehaviourPop); n > 0; n--) Pop();
            for (var n = Pushes(i.OpCode.StackBehaviourPush); n > 0; n--) stack.Push(null);
        }

        return found;
    }

    /// <summary>The literal a static read-only string is given where it is declared.</summary>
    static object? Initial(FieldReference reference)
    {
        var field = reference.Resolve();
        if (field is not { IsInitOnly: true }) return null;
        var cctor = field.DeclaringType.Methods.FirstOrDefault(m => m.Name == ".cctor");
        var store = cctor?.Body.Instructions.FirstOrDefault(x => x.OpCode.Code == Code.Stsfld && ((FieldReference)x.Operand).Name == field.Name);
        return store?.Previous.Operand as string;
    }

    static int? Number(Instruction i) => i.OpCode.Code switch
    {
        >= Code.Ldc_I4_0 and <= Code.Ldc_I4_8 => i.OpCode.Code - Code.Ldc_I4_0,
        _ => i.Operand is sbyte b ? b : i.Operand as int?,
    };

    static int? Local(Instruction i, Code first, Code shortForm, Code longForm)
    {
        var code = i.OpCode.Code;
        if (code >= first && code <= first + 3) return code - first;
        return code == shortForm || code == longForm ? ((VariableDefinition)i.Operand).Index : null;
    }

    static int Pops(StackBehaviour b) => b == StackBehaviour.Pop0 || b == StackBehaviour.PopAll || b == StackBehaviour.Varpop ? 0
        : b.ToString().Split('_').Length;

    static int Pushes(StackBehaviour b) => b is StackBehaviour.Push0 or StackBehaviour.Varpush ? 0 : b == StackBehaviour.Push1_push1 ? 2 : 1;
}
