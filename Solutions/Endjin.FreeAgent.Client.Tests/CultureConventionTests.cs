// <copyright file="CultureConventionTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text;

using Endjin.FreeAgent.Domain;

namespace Endjin.FreeAgent.Client.Tests;

/// <summary>
/// Checks, by reading the IL of the client and domain assemblies, that no date, time or number is
/// formatted or parsed with the current culture, and that no string is case-converted with it.
/// </summary>
/// <remarks>
/// <para>
/// FreeAgent expects Gregorian <c>yyyy-MM-dd</c> dates, UTC <c>yyyy-MM-ddTHH:mm:ss.fffZ</c> timestamps and
/// <c>.</c> as the decimal separator, whatever culture the calling process runs in. Under <c>th-TH</c> a
/// culture-sensitive <c>yyyy</c> gives the Buddhist year, under <c>ar-SA</c> the Hijri year, and under
/// <c>fi-FI</c> a decimal has a comma. <see cref="QueryValue"/> formats query values invariantly.
/// </para>
/// <para>
/// The test flags, in every method of both assemblies (including async state machines, lambdas and local
/// functions), where "sensitive" means one of the <see cref="CultureSensitiveTypes"/> or its nullable form:
/// </para>
/// <list type="bullet">
/// <item>a call to <c>ToString</c>, <c>Parse</c>, <c>TryParse</c>, <c>ParseExact</c>, <c>TryParseExact</c>,
/// <c>ToShortDateString</c>, <c>ToLongDateString</c>, <c>ToShortTimeString</c> or <c>ToLongTimeString</c> on a
/// sensitive type through an overload that takes no <see cref="IFormatProvider"/>, including a constrained
/// call to <see cref="object.ToString"/>;</item>
/// <item>an <c>AppendFormatted</c> of a sensitive value on a <see cref="DefaultInterpolatedStringHandler"/> or
/// <see cref="StringBuilder.AppendInterpolatedStringHandler"/> that was constructed without an
/// <see cref="IFormatProvider"/>; <c>string.Create(CultureInfo.InvariantCulture, $"...")</c> and
/// <c>builder.Append(CultureInfo.InvariantCulture, $"...")</c> construct theirs with one, so they pass;</item>
/// <item>a call to <see cref="Convert"/>'s <c>ToString</c> of a sensitive value without an
/// <see cref="IFormatProvider"/>;</item>
/// <item>a call to <see cref="StringBuilder"/>'s <c>Append</c> or <c>Insert</c> of a sensitive value;</item>
/// <item>a call with no <see cref="IFormatProvider"/> to <see cref="string.Format(string, object?)"/>,
/// <see cref="StringBuilder.AppendFormat(string, object?)"/>, <see cref="string.Concat(object?, object?)"/>,
/// <see cref="object.ToString"/>, <see cref="Convert.ToString(object?)"/>, <see cref="StringBuilder.Append(object?)"/>
/// or <c>AppendFormatted(object)</c> whose argument is a sensitive value the IL boxes (directly, or into a
/// <c>params object[]</c> array or <c>params ReadOnlySpan&lt;object?&gt;</c>);</item>
/// <item>a call to <see cref="string.ToLower()"/> or <see cref="string.ToUpper()"/>.</item>
/// </list>
/// <para>
/// Boxed values are followed through the evaluation stack within a method, including across the branches of
/// a conditional expression. A boxed value stored in a local or field and read later is not followed.
/// </para>
/// <para>
/// The compiler-written <c>PrintMembers</c> of records is not scanned: it backs the record's
/// <see cref="object.ToString"/>, which is display text, not a wire format.
/// </para>
/// </remarks>
[TestClass]
public class CultureConventionTests
{
    private const BindingFlags AllDeclared =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static readonly Type[] CultureSensitiveTypes =
    [
        typeof(DateTime), typeof(DateOnly), typeof(DateTimeOffset), typeof(TimeOnly), typeof(TimeSpan),
        typeof(decimal), typeof(double), typeof(float),
    ];

    private static readonly string[] FormatAndParseNames =
    [
        "ToString", "Parse", "TryParse", "ParseExact", "TryParseExact",
        nameof(DateTime.ToShortDateString), nameof(DateTime.ToLongDateString), nameof(DateTime.ToShortTimeString), nameof(DateTime.ToLongTimeString),
    ];

    private static readonly Type[] InterpolatedStringHandlers =
    [
        typeof(DefaultInterpolatedStringHandler), typeof(StringBuilder.AppendInterpolatedStringHandler),
    ];

    /// <summary>
    /// Findings that are deliberate, keyed by the finding text the test reports, with the reason each is safe.
    /// </summary>
    private static readonly Dictionary<string, string> AllowList = new()
    {
    };

    [TestMethod]
    public void ClientAndDomain_DoNotFormatParseOrCaseConvertWithTheCurrentCulture()
    {
        // Act
        List<string> violations = [.. Findings().Where(finding => !AllowList.ContainsKey(finding)).Distinct().Order()];

        // Assert
        violations.ShouldBeEmpty(
            "Format, parse or case-convert these with CultureInfo.InvariantCulture (or QueryValue for query values), "
            + "or add them to the allow-list with a reason:"
            + Environment.NewLine + string.Join(Environment.NewLine, violations));
    }

    [TestMethod]
    public void AllowList_EveryEntryStillMatchesAFinding()
    {
        // Arrange
        HashSet<string> findings = [.. Findings()];

        // Act
        List<string> stale = [.. AllowList.Keys.Where(entry => !findings.Contains(entry))];

        // Assert
        stale.ShouldBeEmpty("Remove these allow-list entries; the code they allowed has gone:" + Environment.NewLine + string.Join(Environment.NewLine, stale));
    }

    [TestMethod]
    public void AllowList_EveryEntryHasAReason()
    {
        AllowList.Where(entry => string.IsNullOrWhiteSpace(entry.Value)).Select(entry => entry.Key).ShouldBeEmpty();
    }

    [TestMethod]
    public void Findings_ScanIncludesTheResourceClasses()
    {
        // A guard against the scan silently finding nothing to read.
        ScannedTypes().ShouldContain(typeof(Contacts));
        ScannedTypes().ShouldContain(typeof(Timeslips));
    }

    private static IEnumerable<Type> ScannedTypes()
    {
        IEnumerable<Type> client = typeof(FreeAgentClient).Assembly.GetTypes();
        IEnumerable<Type> domain = typeof(Contact).Assembly.GetTypes();

        return client.Concat(domain);
    }

    private static IEnumerable<string> Findings()
    {
        foreach (Type type in ScannedTypes())
        {
            foreach (MethodBase method in type.GetMethods(AllDeclared).Cast<MethodBase>().Concat(type.GetConstructors(AllDeclared)))
            {
                if (IsRecordPrintMembers(method))
                {
                    continue;
                }

                foreach (string finding in Findings(method))
                {
                    yield return $"{ClientIl.Describe(method)}: {finding}";
                }
            }
        }
    }

    /// <summary>
    /// Walks a method's IL, keeping track of which evaluation-stack values are boxed sensitive values (or
    /// arrays holding one) and which are the address of a local, and reports each culture-sensitive call.
    /// </summary>
    private static IEnumerable<string> Findings(MethodBase method)
    {
        Stack<StackValue> stack = new();
        Dictionary<int, StackValue[]> stackAtTarget = [];
        Dictionary<int, bool> handlerHasProvider = [];
        Dictionary<int, Type> boxedInInlineArray = [];
        Type? constrainedType = null;
        bool previousEndsFlow = false;
        List<string> findings = [];

        foreach (ClientIl.Instruction instruction in ClientIl.Instructions(method))
        {
            // After an unconditional jump, the next instruction is reached only by a branch to it.
            if (previousEndsFlow)
            {
                stack = stackAtTarget.TryGetValue(instruction.Offset, out StackValue[]? saved) ? new Stack<StackValue>(saved.Reverse()) : new Stack<StackValue>();
            }

            OpCode opCode = instruction.OpCode;
            if (opCode == OpCodes.Constrained)
            {
                constrainedType = ResolveType(method, instruction.Operand);
                continue;
            }

            if (opCode.OpCodeType == OpCodeType.Prefix)
            {
                continue;
            }

            MethodBase? called = opCode.OperandType == OperandType.InlineMethod ? ClientIl.ResolveMethod(method, instruction.Operand) : null;
            (int pops, int pushes) = ClientIl.StackEffect(method, instruction);
            StackValue[] popped = Pop(stack, pops);

            if (called is not null && (opCode == OpCodes.Call || opCode == OpCodes.Callvirt || opCode == OpCodes.Newobj))
            {
                if (Finding(called, constrainedType, popped, handlerHasProvider) is string finding)
                {
                    findings.Add(finding);
                }

                if (called is ConstructorInfo constructor
                    && opCode == OpCodes.Call
                    && InterpolatedStringHandlers.Contains(constructor.DeclaringType)
                    && popped is [{ LocalAddress: int handler }, ..])
                {
                    handlerHasProvider[handler] = constructor.GetParameters().Any(p => p.ParameterType == typeof(IFormatProvider));
                }
            }

            if (opCode == OpCodes.Dup)
            {
                stack.Push(popped[0]);
                stack.Push(popped[0]);
            }
            else if (opCode == OpCodes.Stelem_Ref || opCode == OpCodes.Stelem)
            {
                // A boxed value stored into a params array marks the array, which a dup has left on the stack.
                if (popped[2].Boxed is Type boxed && stack.Count > 0 && stack.Peek().Boxed is null)
                {
                    stack.Push(stack.Pop() with { Boxed = boxed });
                }
            }
            else if (opCode == OpCodes.Stind_Ref)
            {
                // A boxed value stored into an element of a params span's inline array marks that array.
                if (popped[1].Boxed is Type boxed && popped[0].LocalAddress is int inlineArray)
                {
                    boxedInInlineArray[inlineArray] = boxed;
                }
            }
            else if (called is MethodInfo { Name: "InlineArrayElementRef" or "InlineArrayFirstElementRef" or "InlineArrayAsSpan" or "InlineArrayAsReadOnlySpan" }
                && popped is [{ LocalAddress: int inlineArray }, ..])
            {
                // The compiler builds a params ReadOnlySpan<object?> from an inline array local.
                stack.Push(new StackValue(boxedInInlineArray.GetValueOrDefault(inlineArray), inlineArray));
            }
            else
            {
                StackValue pushed = opCode == OpCodes.Box && ResolveType(method, instruction.Operand) is Type boxedType && IsCultureSensitive(boxedType)
                    ? new StackValue(boxedType, null)
                    : LocalAddress(instruction) is int local ? new StackValue(null, local) : StackValue.Other;

                for (int i = 0; i < pushes; i++)
                {
                    stack.Push(pushed);
                }
            }

            foreach (int target in instruction.Targets)
            {
                stackAtTarget.TryAdd(target, [.. stack]);
            }

            previousEndsFlow = opCode.FlowControl is FlowControl.Branch or FlowControl.Return or FlowControl.Throw;
            constrainedType = null;
        }

        return findings;
    }

    private static string? Finding(MethodBase called, Type? constrainedType, StackValue[] popped, Dictionary<int, bool> handlerHasProvider)
    {
        Type declaring = called.DeclaringType!;
        ParameterInfo[] parameters = called.GetParameters();
        bool hasProvider = parameters.Any(p => p.ParameterType == typeof(IFormatProvider));

        // The arguments, without the instance a call on an instance passes first.
        StackValue[] arguments = called.IsStatic || called is ConstructorInfo || popped.Length == 0 ? popped : popped[1..];
        Type? boxedArgument = arguments.Select(a => a.Boxed).FirstOrDefault(t => t is not null);

        if (declaring == typeof(string)
            && called.Name is nameof(string.ToLower) or nameof(string.ToUpper)
            && parameters.Length == 0)
        {
            return $"string.{called.Name}()";
        }

        if (InterpolatedStringHandlers.Contains(declaring) && called.Name == "AppendFormatted")
        {
            Type? value = called is MethodInfo { IsGenericMethod: true } generic && IsCultureSensitive(generic.GetGenericArguments()[0])
                ? generic.GetGenericArguments()[0]
                : boxedArgument;

            bool constructedWithProvider = popped is [{ LocalAddress: int handler }, ..]
                && handlerHasProvider.TryGetValue(handler, out bool withProvider)
                && withProvider;

            return value is not null && !constructedWithProvider ? $"{Name(declaring)}.AppendFormatted<{Name(value)}>" : null;
        }

        if (hasProvider)
        {
            return null;
        }

        if ((declaring == typeof(Convert) && called.Name == nameof(Convert.ToString))
            || (declaring == typeof(StringBuilder) && called.Name is nameof(StringBuilder.Append) or nameof(StringBuilder.Insert)))
        {
            Type? value = parameters.Select(p => p.ParameterType).FirstOrDefault(IsCultureSensitive) ?? boxedArgument;
            return value is not null ? $"{Name(declaring)}.{called.Name}({Name(value)})" : null;
        }

        if ((declaring == typeof(string) && called.Name is nameof(string.Format) or nameof(string.Concat))
            || (declaring == typeof(StringBuilder) && called.Name == nameof(StringBuilder.AppendFormat)))
        {
            return boxedArgument is not null ? $"{Name(declaring)}.{called.Name} of a boxed {Name(boxedArgument)}" : null;
        }

        if (declaring == typeof(object) && called.Name == nameof(ToString) && constrainedType is null && popped is [{ Boxed: Type boxedThis }])
        {
            return $"object.ToString() of a boxed {Name(boxedThis)}";
        }

        Type? target = IsCultureSensitive(declaring) ? declaring
            : declaring == typeof(object) && constrainedType is not null && IsCultureSensitive(constrainedType) ? constrainedType
            : null;

        if (target is not null && FormatAndParseNames.Contains(called.Name))
        {
            return $"{Name(target)}.{called.Name}({string.Join(", ", parameters.Select(p => Name(p.ParameterType)))})";
        }

        return null;
    }

    private static StackValue[] Pop(Stack<StackValue> stack, int count)
    {
        StackValue[] popped = new StackValue[count];
        for (int i = count - 1; i >= 0; i--)
        {
            popped[i] = stack.Count > 0 ? stack.Pop() : StackValue.Other;
        }

        return popped;
    }

    private static int? LocalAddress(ClientIl.Instruction instruction)
    {
        OpCode opCode = instruction.OpCode;
        return opCode == OpCodes.Ldloca || opCode == OpCodes.Ldloca_S ? instruction.Operand : null;
    }

    /// <summary>
    /// Gets whether a method is the <c>PrintMembers</c> the compiler writes for a record. It formats each
    /// member with the current culture for the record's <see cref="object.ToString"/>, which is for people
    /// reading logs and the debugger; the client never sends it or parses it.
    /// </summary>
    private static bool IsRecordPrintMembers(MethodBase method) =>
        method.Name == "PrintMembers" && method.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false);

    private static bool IsCultureSensitive(Type type) =>
        CultureSensitiveTypes.Contains(Nullable.GetUnderlyingType(type) ?? type);

    private static string Name(Type type) =>
        Nullable.GetUnderlyingType(type) is Type underlying ? $"{underlying.Name}?"
        : type.IsByRef ? $"{Name(type.GetElementType()!)}&"
        : type == typeof(StringBuilder.AppendInterpolatedStringHandler) ? "StringBuilder.AppendInterpolatedStringHandler"
        : type.Name;

    private static Type? ResolveType(MethodBase method, int token)
    {
        try
        {
            return method.Module.ResolveType(
                token,
                method.DeclaringType is { IsGenericType: true } declaring ? declaring.GetGenericArguments() : null,
                method.IsGenericMethod ? method.GetGenericArguments() : null);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// What the test knows about a value on the evaluation stack.
    /// </summary>
    /// <param name="Boxed">The sensitive type, if the value is that type boxed or an array holding one.</param>
    /// <param name="LocalAddress">The local's index, if the value is the address of a local.</param>
    private sealed record StackValue(Type? Boxed, int? LocalAddress)
    {
        public static StackValue Other { get; } = new(null, null);
    }
}
