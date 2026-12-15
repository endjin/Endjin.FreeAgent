// <copyright file="IlFlow.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Reflection;
using System.Reflection.Emit;

namespace Endjin.FreeAgent.Client.Tests.TestHelpers;

/// <summary>
/// Follows values through one method's IL: which instruction produced each value on the evaluation
/// stack, and every value stored in each local, argument and field. Enough to tell where a call's argument
/// came from, through copies, stores into the async state machine, and both arms of a branch.
/// </summary>
/// <remarks>
/// <para>
/// The IL is walked once, in order. The stack at a branch target is the union of the stacks of the
/// branches that reach it, so a value chosen by a ternary has the origins of both arms. A backward branch
/// does not change a stack already walked; the C# compiler leaves the stack empty at loop heads.
/// </para>
/// <para>
/// Stores are not tied to where they happen: a local or field may hold any value stored into it anywhere
/// in the method. That over-approximates what it can hold, which is what a convention check needs.
/// </para>
/// </remarks>
internal sealed class IlFlow
{
    private readonly Dictionary<string, List<Store>> stores = [];
    private readonly List<(string Field, Value Value)> fieldStores = [];
    private readonly Dictionary<int, int> indexAtOffset = [];
    private readonly List<Value>[] popped;

    private IlFlow(MethodBase method)
    {
        this.Method = method;
        this.Instructions = [.. ClientIl.Instructions(method)];
        this.StackBefore = new Value[]?[this.Instructions.Count];
        this.popped = [.. this.Instructions.Select(_ => new List<Value>())];
        for (int index = 0; index < this.Instructions.Count; index++)
        {
            this.indexAtOffset[this.Instructions[index].Offset] = index;
        }

        this.Walk();
    }

    /// <summary>
    /// Gets the method.
    /// </summary>
    public MethodBase Method { get; }

    /// <summary>
    /// Gets the method's instructions.
    /// </summary>
    public IReadOnlyList<ClientIl.Instruction> Instructions { get; }

    /// <summary>
    /// Gets the evaluation stack before each instruction, bottom first, or <see langword="null"/> where the
    /// walk did not reach.
    /// </summary>
    public Value[]?[] StackBefore { get; }

    /// <summary>
    /// Analyzes a method.
    /// </summary>
    /// <param name="method">The method.</param>
    /// <returns>The analysis.</returns>
    public static IlFlow Of(MethodBase method) => new(method);

    /// <summary>
    /// Gets the method a call instruction calls.
    /// </summary>
    /// <param name="index">The instruction's index.</param>
    /// <returns>The called method, or <see langword="null"/> if the instruction is not a call.</returns>
    public MethodBase? Called(int index) =>
        this.Instructions[index].OpCode.OperandType == OperandType.InlineMethod ? ClientIl.ResolveMethod(this.Method, this.Instructions[index].Operand) : null;

    /// <summary>
    /// Gets an argument of a call, counting the receiver of an instance method as argument 0.
    /// </summary>
    /// <param name="index">The call instruction's index.</param>
    /// <param name="argument">The argument, counting the receiver of an instance method as 0.</param>
    /// <returns>The value, or <see langword="null"/> if it is not known.</returns>
    public Value? Argument(int index, int argument)
    {
        MethodBase called = this.Called(index) ?? throw new ArgumentException("Not a call.", nameof(index));
        int count = called.GetParameters().Length + (called.IsStatic ? 0 : 1);
        Value[]? stack = this.StackBefore[index];
        int position = stack is null ? -1 : stack.Length - count + argument;
        return position >= 0 && stack is not null ? stack[position] : null;
    }

    /// <summary>
    /// Gets the instructions a value can have come from, following loads back through the values stored
    /// in the local, argument or field loaded.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <param name="slots">If given, receives every local, argument and field the value was traced through.</param>
    /// <returns>
    /// The origins: <c>call:N</c> for the result of the call at index N, <c>field:Name</c> for a field of a
    /// class the compiler did not generate (whose value may have been set by another method),
    /// <c>unassigned:Slot</c> for a local, argument or field this method never stores into, and
    /// <c>other:N</c> for any other instruction.
    /// </returns>
    public HashSet<string> Origins(Value value, ISet<string>? slots = null)
    {
        HashSet<string> origins = [];
        HashSet<string> visited = [];
        Stack<string> pending = new(value.Origins);
        while (pending.TryPop(out string? origin))
        {
            if (!visited.Add(origin))
            {
                continue;
            }

            if (!origin.StartsWith("load:", StringComparison.Ordinal))
            {
                origins.Add(origin);
                continue;
            }

            string slot = origin["load:".Length..];
            slots?.Add(slot);
            if (slot.StartsWith("field:", StringComparison.Ordinal))
            {
                origins.Add(slot);
                continue;
            }

            if (!this.stores.TryGetValue(slot, out List<Store>? stored))
            {
                origins.Add($"unassigned:{slot}");
                continue;
            }

            foreach (Store store in stored)
            {
                foreach (string next in store.Value.Origins)
                {
                    pending.Push(next);
                }
            }
        }

        return origins;
    }

    /// <summary>
    /// Gets the index of the call an origin names, if it names one.
    /// </summary>
    /// <param name="origin">An origin from <see cref="Origins(Value, ISet{string})"/>.</param>
    /// <returns>The call's index, or -1.</returns>
    public static int CallIndex(string origin) =>
        origin.StartsWith("call:", StringComparison.Ordinal) ? int.Parse(origin["call:".Length..], System.Globalization.CultureInfo.InvariantCulture) : -1;

    /// <summary>
    /// Gets every store into a field of a class the compiler did not generate, or into a static field.
    /// </summary>
    /// <returns>The field and the value stored.</returns>
    public IEnumerable<(string Field, Value Value)> StoresIntoFields() =>
        this.fieldStores;

    /// <summary>
    /// Gets the locals, arguments and fields this method stores into.
    /// </summary>
    /// <returns>The slots, named as in <see cref="Origins(Value, ISet{string})"/>.</returns>
    public IEnumerable<string> StoredSlots() => this.stores.Keys;

    /// <summary>
    /// Gets the values an instruction takes from the evaluation stack, top first.
    /// </summary>
    /// <param name="index">The instruction's index.</param>
    /// <returns>The values.</returns>
    public IReadOnlyList<Value> PoppedBy(int index) => this.popped[index];

    /// <summary>
    /// Gets the instructions control can pass to after an instruction: the next one, unless the instruction
    /// always transfers control elsewhere, and any branch targets.
    /// </summary>
    /// <param name="index">The instruction's index.</param>
    /// <returns>The indexes of the instructions that can run next.</returns>
    public IEnumerable<int> Successors(int index)
    {
        ClientIl.Instruction instruction = this.Instructions[index];
        if (!IsUnconditional(instruction.OpCode) && index + 1 < this.Instructions.Count)
        {
            yield return index + 1;
        }

        foreach (int target in instruction.Targets)
        {
            if (this.indexAtOffset.TryGetValue(target, out int next))
            {
                yield return next;
            }
        }
    }

    /// <summary>
    /// Gets whether an instruction always transfers control elsewhere: an unconditional branch, a return or a throw.
    /// </summary>
    /// <param name="opCode">The instruction's opcode.</param>
    /// <returns><see langword="true"/> if control never passes to the next instruction.</returns>
    public static bool IsUnconditional(OpCode opCode) =>
        opCode == OpCodes.Br || opCode == OpCodes.Br_S || opCode == OpCodes.Leave || opCode == OpCodes.Leave_S
        || opCode == OpCodes.Ret || opCode == OpCodes.Throw || opCode == OpCodes.Rethrow || opCode == OpCodes.Endfinally
        || opCode == OpCodes.Endfilter || opCode == OpCodes.Jmp;

    private static Value[] Merge(Value[] first, Value[] second)
    {
        if (first.Length != second.Length)
        {
            return first.Length >= second.Length ? first : second;
        }

        return [.. first.Zip(second, (a, b) => new Value([.. a.Origins.Union(b.Origins)]))];
    }

    private void Walk()
    {
        Dictionary<int, Value[]> atTarget = [];
        foreach (ExceptionHandlingClause clause in this.Method.GetMethodBody()?.ExceptionHandlingClauses ?? [])
        {
            bool catches = clause.Flags is ExceptionHandlingClauseOptions.Clause or ExceptionHandlingClauseOptions.Filter;
            atTarget[clause.HandlerOffset] = catches ? [new Value([$"other:catch{clause.HandlerOffset}"])] : [];
            if (clause.Flags == ExceptionHandlingClauseOptions.Filter)
            {
                atTarget[clause.FilterOffset] = [new Value([$"other:filter{clause.FilterOffset}"])];
            }
        }

        Value[]? current = [];
        for (int index = 0; index < this.Instructions.Count; index++)
        {
            ClientIl.Instruction instruction = this.Instructions[index];
            if (atTarget.TryGetValue(instruction.Offset, out Value[]? branched))
            {
                current = current is null ? branched : Merge(current, branched);
            }

            current ??= [];
            this.StackBefore[index] = current;
            current = this.Step(index, instruction, current);

            foreach (int target in instruction.Targets.Where(t => t > instruction.Offset))
            {
                Value[] state = instruction.OpCode == OpCodes.Leave || instruction.OpCode == OpCodes.Leave_S ? [] : current;
                atTarget[target] = atTarget.TryGetValue(target, out Value[]? existing) ? Merge(existing, state) : state;
            }

            if (IsUnconditional(instruction.OpCode))
            {
                current = null;
            }
        }
    }

    private Value[] Step(int index, ClientIl.Instruction instruction, Value[] before)
    {
        List<Value> stack = [.. before];
        OpCode opCode = instruction.OpCode;

        Value Pop()
        {
            if (stack.Count == 0)
            {
                return new Value([$"other:{index}"]);
            }

            Value top = stack[^1];
            stack.RemoveAt(stack.Count - 1);
            this.popped[index].Add(top);
            return top;
        }

        if (opCode == OpCodes.Dup)
        {
            Value top = Pop();
            this.popped[index].Clear();
            stack.Add(top);
            stack.Add(top);
            return [.. stack];
        }

        if (this.LoadedSlot(instruction) is string loaded)
        {
            if (opCode == OpCodes.Ldfld)
            {
                Pop();
            }

            stack.Add(new Value([$"load:{loaded}"]));
            return [.. stack];
        }

        if (this.StoredSlot(instruction) is string stored)
        {
            Value value = Pop();
            if (opCode == OpCodes.Stfld)
            {
                Pop();
            }

            if (stored.StartsWith("field:", StringComparison.Ordinal))
            {
                this.fieldStores.Add((stored, value));
            }

            if (!this.stores.TryGetValue(stored, out List<Store>? list))
            {
                this.stores[stored] = list = [];
            }

            list.Add(new Store(index, value));
            return [.. stack];
        }

        (int pops, int pushes) = ClientIl.StackEffect(this.Method, instruction);
        for (int i = 0; i < pops; i++)
        {
            Pop();
        }

        string origin = opCode.OperandType == OperandType.InlineMethod ? $"call:{index}" : $"other:{index}";
        for (int i = 0; i < pushes; i++)
        {
            stack.Add(new Value([origin]));
        }

        return [.. stack];
    }

    private string? LoadedSlot(ClientIl.Instruction instruction)
    {
        OpCode o = instruction.OpCode;
        if (o == OpCodes.Ldarg_0) { return "arg0"; }
        if (o == OpCodes.Ldarg_1) { return "arg1"; }
        if (o == OpCodes.Ldarg_2) { return "arg2"; }
        if (o == OpCodes.Ldarg_3) { return "arg3"; }
        if (o == OpCodes.Ldarg_S || o == OpCodes.Ldarg) { return $"arg{instruction.Operand}"; }
        if (o == OpCodes.Ldfld || o == OpCodes.Ldsfld) { return this.FieldSlot(instruction, o == OpCodes.Ldsfld); }
        return ClientIl.Slot(this.Method, instruction, store: false);
    }

    private string? StoredSlot(ClientIl.Instruction instruction)
    {
        OpCode o = instruction.OpCode;
        if (o == OpCodes.Starg_S || o == OpCodes.Starg) { return $"arg{instruction.Operand}"; }
        if (o == OpCodes.Stfld || o == OpCodes.Stsfld) { return this.FieldSlot(instruction, o == OpCodes.Stsfld); }
        return ClientIl.Slot(this.Method, instruction, store: true);
    }

    /// <summary>
    /// Names a field: <c>state:</c> for an instance field of a class the compiler generated (an async
    /// state machine's hoisted locals, or a closure's captured variables), which holds this method's own
    /// locals; <c>field:</c> for any other field, whose value other methods can set.
    /// </summary>
    private string FieldSlot(ClientIl.Instruction instruction, bool isStatic)
    {
        FieldInfo? field = ClientIl.ResolveField(this.Method, instruction.Operand);
        string name = field is null ? $"?{instruction.Operand}" : $"{field.DeclaringType!.FullName}.{field.Name}";
        bool generated = field?.DeclaringType?.Name.StartsWith('<') == true;
        return !isStatic && generated ? $"state:{name}" : $"field:{name}";
    }

    /// <summary>
    /// A value on the evaluation stack: the instructions it can have come from.
    /// </summary>
    /// <param name="origins">
    /// <c>call:N</c> for the result of the call at index N, <c>load:Slot</c> for a value loaded from a
    /// local, argument or field, or <c>other:N</c> for any other instruction.
    /// </param>
    internal sealed class Value(IEnumerable<string> origins)
    {
        /// <summary>
        /// Gets the origins.
        /// </summary>
        public IReadOnlySet<string> Origins { get; } = new HashSet<string>(origins);
    }

    private sealed record Store(int Index, Value Value);
}
