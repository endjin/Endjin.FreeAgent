// <copyright file="CultureConventionTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Globalization;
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
/// <item>a call to <c>ToString</c>, <c>TryFormat</c>, <c>Parse</c>, <c>TryParse</c>, <c>ParseExact</c>,
/// <c>TryParseExact</c>, <c>ToShortDateString</c>, <c>ToLongDateString</c>, <c>ToShortTimeString</c> or
/// <c>ToLongTimeString</c> on a sensitive type through an overload that takes no <see cref="IFormatProvider"/>,
/// including a constrained call to <see cref="object.ToString"/>, or through a method group of one;</item>
/// <item>an <c>AppendFormatted</c> of a sensitive value on a <see cref="DefaultInterpolatedStringHandler"/>,
/// <see cref="StringBuilder.AppendInterpolatedStringHandler"/> or the <c>TryWriteInterpolatedStringHandler</c>
/// of <see cref="MemoryExtensions"/> (<c>span.TryWrite($"...")</c>) or <c>Utf8</c> that was constructed without
/// an <see cref="IFormatProvider"/>; <c>string.Create(CultureInfo.InvariantCulture, $"...")</c> and
/// <c>builder.Append(CultureInfo.InvariantCulture, $"...")</c> construct theirs with one, so they pass;</item>
/// <item>a call to <see cref="Convert"/>'s <c>ToString</c> of a sensitive value without an
/// <see cref="IFormatProvider"/>, including a method group of one;</item>
/// <item>a call to a <see cref="Convert"/> method with no <see cref="IFormatProvider"/> that converts a string or
/// object to a sensitive type, such as <see cref="Convert.ToDecimal(string)"/>, or to
/// <see cref="Convert.ChangeType(object?, Type)"/>;</item>
/// <item>a call to <see cref="StringBuilder"/>'s <c>Append</c> or <c>Insert</c>, or <see cref="TextWriter"/>'s
/// <c>Write</c> or <c>WriteLine</c>, of a sensitive value;</item>
/// <item>a call to <see cref="string.Join{T}(string?, IEnumerable{T})"/> or
/// <see cref="string.Concat{T}(IEnumerable{T})"/> over a sensitive type;</item>
/// <item>a <see cref="FormattableString"/> that holds a boxed sensitive value and is used other than by
/// <see cref="FormattableString.Invariant"/> or a <c>ToString</c> with an <see cref="IFormatProvider"/>, for
/// example by its <see cref="FormattableString.ToString()"/>;</item>
/// <item>a call with no <see cref="IFormatProvider"/> to <see cref="string.Format(string, object?)"/>,
/// <see cref="StringBuilder.AppendFormat(string, object?)"/>, <see cref="string.Concat(object?, object?)"/>,
/// <see cref="object.ToString"/>, <see cref="Convert.ToString(object?)"/>, <see cref="StringBuilder.Append(object?)"/>,
/// <see cref="string.Join(string?, object?[])"/>, <see cref="TextWriter.Write(object?)"/> or
/// <c>AppendFormatted(object)</c> whose argument is a sensitive value the IL boxes (directly, or into a
/// <c>params object[]</c> array or <c>params ReadOnlySpan&lt;object?&gt;</c>);</item>
/// <item>a <see cref="CompositeFormat"/> overload of <see cref="string.Format{TArg0}(IFormatProvider?, CompositeFormat, TArg0)"/>,
/// <see cref="StringBuilder"/>'s <c>AppendFormat</c> or <see cref="MemoryExtensions"/>'s <c>TryWrite</c> with a
/// sensitive type argument and no <see cref="IFormatProvider"/>;</item>
/// <item>a call to <see cref="IFormattable.ToString(string?, IFormatProvider?)"/>, or to the <c>TryFormat</c> of
/// <see cref="ISpanFormattable"/> or <see cref="IUtf8SpanFormattable"/>, with no <see cref="IFormatProvider"/>,
/// whatever the value's type, including through a generic <c>T : IFormattable</c>;</item>
/// <item>a parameterless <c>ToString</c> of a <see cref="ValueTuple"/>, <see cref="Tuple"/> or
/// <see cref="KeyValuePair{TKey, TValue}"/> with a sensitive element;</item>
/// <item>a call to <see cref="string.ToLower()"/> or <see cref="string.ToUpper()"/>, or to
/// <see cref="string.ToLower(CultureInfo?)"/> or <see cref="string.ToUpper(CultureInfo?)"/> with the current
/// culture, or to <see cref="TextInfo"/>'s <c>ToLower</c>, <c>ToUpper</c> or <c>ToTitleCase</c> on the current
/// culture's <see cref="CultureInfo.TextInfo"/>.</item>
/// </list>
/// <para>
/// An <see cref="IFormatProvider"/> argument that is <see langword="null"/> (including an omitted optional one),
/// <see cref="CultureInfo.CurrentCulture"/>, <see cref="CultureInfo.CurrentUICulture"/>,
/// <see cref="CultureInfo.DefaultThreadCurrentCulture"/>, <see cref="CultureInfo.DefaultThreadCurrentUICulture"/>,
/// <see cref="Thread.CurrentCulture"/>, <see cref="Thread.CurrentUICulture"/>,
/// <see cref="NumberFormatInfo.CurrentInfo"/>, <see cref="DateTimeFormatInfo.CurrentInfo"/>, or the
/// <see cref="CultureInfo.NumberFormat"/> or <see cref="CultureInfo.DateTimeFormat"/> of one of those cultures,
/// counts as no provider, so <c>string.Create(null, $"...")</c> and <c>value.TryFormat(destination, out int written)</c> are
/// flagged.
/// </para>
/// <para>
/// A <c>ToString</c>, <c>TryFormat</c> or <c>AppendFormatted</c> whose format is a literal that is the same in
/// every culture is not flagged: <c>"O"</c>, <c>"o"</c>, <c>"R"</c>, <c>"r"</c>, <c>"s"</c> and <c>"u"</c> for
/// <see cref="DateTime"/> and <see cref="DateTimeOffset"/>, <c>"O"</c>, <c>"o"</c>, <c>"R"</c> and <c>"r"</c> for
/// <see cref="DateOnly"/> and <see cref="TimeOnly"/>, and <c>"c"</c>, <c>"t"</c> and <c>"T"</c> for
/// <see cref="TimeSpan"/>. A <see cref="TimeSpan"/> formatted with no format, by its parameterless
/// <c>ToString</c> or by a call with no <c>format</c> parameter (such as <see cref="string.Concat(object?, object?)"/>),
/// is not flagged either: its default is the invariant <c>"c"</c> format.
/// </para>
/// <para>
/// Values are followed through the evaluation stack within a method, including across the branches of a
/// conditional expression, and through locals in IL order. A value stored in a field and read later is not
/// followed. <see cref="int"/> and <see cref="long"/> are not sensitive types: their default format has no
/// separators.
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
        "ToString", "TryFormat", "Parse", "TryParse", "ParseExact", "TryParseExact",
        nameof(DateTime.ToShortDateString), nameof(DateTime.ToLongDateString), nameof(DateTime.ToShortTimeString), nameof(DateTime.ToLongTimeString),
    ];

    /// <summary>
    /// The standard formats that give the same text in every culture, for each type that has them.
    /// </summary>
    private static readonly Dictionary<Type, string[]> InvariantFormats = new()
    {
        [typeof(DateTime)] = ["O", "o", "R", "r", "s", "u"],
        [typeof(DateTimeOffset)] = ["O", "o", "R", "r", "s", "u"],
        [typeof(DateOnly)] = ["O", "o", "R", "r"],
        [typeof(TimeOnly)] = ["O", "o", "R", "r"],
        [typeof(TimeSpan)] = ["c", "t", "T"],
    };

    /// <summary>
    /// The properties that return the current culture, or its formats, as an <see cref="IFormatProvider"/>.
    /// </summary>
    private static readonly (Type Type, string Getter)[] CurrentCultureGetters =
    [
        (typeof(CultureInfo), "get_CurrentCulture"), (typeof(CultureInfo), "get_CurrentUICulture"),
        (typeof(CultureInfo), "get_DefaultThreadCurrentCulture"), (typeof(CultureInfo), "get_DefaultThreadCurrentUICulture"),
        (typeof(Thread), "get_CurrentCulture"), (typeof(Thread), "get_CurrentUICulture"),
        (typeof(NumberFormatInfo), "get_CurrentInfo"), (typeof(DateTimeFormatInfo), "get_CurrentInfo"),
    ];

    /// <summary>
    /// The <see cref="CultureInfo"/> properties that return part of the culture they are read from, so that
    /// reading one from the current culture gives the current culture's formats or casing rules.
    /// </summary>
    private static readonly string[] CulturePartGetters = ["get_DateTimeFormat", "get_NumberFormat", "get_TextInfo", "get_CompareInfo"];

    /// <summary>
    /// The value types whose parameterless <c>ToString</c> calls a method that formats with no provider.
    /// </summary>
    private static readonly Type[] TupleTypes =
    [
        typeof(ValueTuple<>), typeof(ValueTuple<,>), typeof(ValueTuple<,,>), typeof(ValueTuple<,,,>),
        typeof(ValueTuple<,,,,>), typeof(ValueTuple<,,,,,>), typeof(ValueTuple<,,,,,,>), typeof(ValueTuple<,,,,,,,>),
        typeof(Tuple<>), typeof(Tuple<,>), typeof(Tuple<,,>), typeof(Tuple<,,,>),
        typeof(Tuple<,,,,>), typeof(Tuple<,,,,,>), typeof(Tuple<,,,,,,>), typeof(Tuple<,,,,,,,>),
        typeof(KeyValuePair<,>),
    ];

    private static readonly Type[] InterpolatedStringHandlers =
    [
        typeof(DefaultInterpolatedStringHandler), typeof(StringBuilder.AppendInterpolatedStringHandler),
        typeof(MemoryExtensions.TryWriteInterpolatedStringHandler), typeof(System.Text.Unicode.Utf8.TryWriteInterpolatedStringHandler),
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

    [TestMethod]
    public void Findings_FlagEachSensitiveSampleAndNoInvariantOne()
    {
        // Arrange: each Samples method is named for whether the scan must flag it.
        Dictionary<string, List<string>> findingsBySample = ClientIl.MethodsIncludingNested(typeof(Samples))
            .Where(method => !IsRecordPrintMembers(method))
            .SelectMany(method => Findings(method).Select(finding => (Sample: ClientIl.Describe(method), Finding: finding)))
            .GroupBy(f => f.Sample[(f.Sample.IndexOf('.', StringComparison.Ordinal) + 1)..])
            .ToDictionary(g => g.Key, g => g.Select(f => f.Finding).ToList());
        string[] samples = [.. typeof(Samples).GetMethods(BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Select(m => m.Name)
            .Where(name => name.StartsWith("Flagged", StringComparison.Ordinal) || name.StartsWith("Clean", StringComparison.Ordinal))];

        // Act
        string[] missed = [.. samples.Where(name => name.StartsWith("Flagged", StringComparison.Ordinal) && !findingsBySample.ContainsKey(name))];
        string[] falsePositives = [.. samples.Where(name => name.StartsWith("Clean", StringComparison.Ordinal) && findingsBySample.ContainsKey(name))
            .Select(name => $"{name}: {string.Join("; ", findingsBySample[name])}")];

        // Assert
        samples.Length.ShouldBeGreaterThan(70);
        missed.ShouldBeEmpty("The scan did not flag these culture-sensitive samples.");
        falsePositives.ShouldBeEmpty("The scan flagged these culture-invariant samples.");
        findingsBySample.Keys.ShouldNotContain(string.Empty, "A finding inside a lambda is reported under the method that contains it.");
        findingsBySample["FlaggedLambdaToString"].ShouldBe(["DateTime.ToString()"]);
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
        Dictionary<string, StackValue> locals = [];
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
                    handlerHasProvider[handler] = HasProvider(constructor, popped);
                }
            }
            else if (called is not null && (opCode == OpCodes.Ldftn || opCode == OpCodes.Ldvirtftn))
            {
                // A method group: the delegate's caller supplies the arguments, so judge the method by its signature.
                if (Finding(called, null, [], handlerHasProvider) is string finding)
                {
                    findings.Add($"method group {finding}");
                }
            }

            if (FormattableStringMisuse(opCode, called, popped) is string misuse)
            {
                findings.Add(misuse);
            }

            string? loadedLocal = ClientIl.Slot(method, instruction, store: false);
            string? storedLocal = ClientIl.Slot(method, instruction, store: true);

            if (storedLocal is not null && storedLocal.StartsWith("loc", StringComparison.Ordinal))
            {
                locals[storedLocal] = popped[0];

                // A handler that the compiler constructs with newobj and stores, rather than constructing in place.
                if (popped[0].HandlerHasProvider is bool withProvider)
                {
                    handlerHasProvider[int.Parse(storedLocal.AsSpan(3), CultureInfo.InvariantCulture)] = withProvider;
                }
            }
            else if (loadedLocal is not null && loadedLocal.StartsWith("loc", StringComparison.Ordinal))
            {
                stack.Push(locals.GetValueOrDefault(loadedLocal, StackValue.Other));
            }
            else if (opCode == OpCodes.Dup)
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
                    : LocalAddress(instruction) is int local ? new StackValue(null, local)
                    : opCode == OpCodes.Ldnull || IsCurrentCultureGetter(called) ? StackValue.NullOrCurrentCulture
                    : called is MethodInfo { IsStatic: false } part && part.DeclaringType == typeof(CultureInfo) && CulturePartGetters.Contains(part.Name)
                        && popped is [{ IsNullOrCurrentCulture: true }]
                        ? StackValue.NullOrCurrentCulture
                    : opCode == OpCodes.Ldstr ? StackValue.Other with { Literal = method.Module.ResolveString(instruction.Operand) }
                    : called is MethodInfo { Name: "op_Implicit" or nameof(MemoryExtensions.AsSpan) } conversion
                        && (conversion.DeclaringType == typeof(string) || conversion.DeclaringType == typeof(MemoryExtensions))
                        && popped is [{ Literal: string literal }]
                        ? StackValue.Other with { Literal = literal }
                    : opCode == OpCodes.Newobj && called is ConstructorInfo handlerConstructor && InterpolatedStringHandlers.Contains(handlerConstructor.DeclaringType)
                        ? StackValue.Other with { HandlerHasProvider = HasProvider(handlerConstructor, popped) }
                    : called is MethodInfo { Name: nameof(FormattableStringFactory.Create) } create && create.DeclaringType == typeof(FormattableStringFactory)
                        && popped.Select(a => a.Boxed).FirstOrDefault(t => t is not null) is Type formatted
                        ? StackValue.Other with { FormattableOf = formatted }
                    : StackValue.Other;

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
        bool hasProvider = HasProvider(called, popped);

        // The arguments, without the instance a call on an instance passes first.
        StackValue[] arguments = called.IsStatic || called is ConstructorInfo || popped.Length == 0 ? popped : popped[1..];
        Type? boxedArgument = arguments.Select(a => a.Boxed).FirstOrDefault(t => t is not null);

        if (declaring == typeof(string)
            && called.Name is nameof(string.ToLower) or nameof(string.ToUpper)
            && parameters.Length == 0)
        {
            return $"string.{called.Name}()";
        }

        if (declaring == typeof(string)
            && called.Name is nameof(string.ToLower) or nameof(string.ToUpper)
            && Argument(called, popped, p => p.ParameterType == typeof(CultureInfo)) is { IsNullOrCurrentCulture: true })
        {
            return $"string.{called.Name}(CultureInfo) with the current culture";
        }

        if (declaring == typeof(TextInfo)
            && called.Name is nameof(TextInfo.ToLower) or nameof(TextInfo.ToUpper) or nameof(TextInfo.ToTitleCase)
            && popped is [{ IsNullOrCurrentCulture: true }, ..])
        {
            return $"TextInfo.{called.Name} of the current culture";
        }

        if (called.Name == nameof(ToString)
            && parameters.Length == 0
            && (constrainedType ?? declaring) is Type tuple
            && SensitiveTupleElement(tuple) is Type element)
        {
            return $"{Name(tuple)}.ToString() of a {Name(element)}";
        }

        if (InterpolatedStringHandlers.Contains(declaring) && called.Name == "AppendFormatted")
        {
            Type? value = called is MethodInfo { IsGenericMethod: true } generic && IsCultureSensitive(generic.GetGenericArguments()[0])
                ? generic.GetGenericArguments()[0]
                : boxedArgument;

            bool constructedWithProvider = popped is [{ LocalAddress: int handler }, ..]
                && handlerHasProvider.TryGetValue(handler, out bool withProvider)
                && withProvider;

            return value is not null && !constructedWithProvider && !HasInvariantFormat(value, called, popped) && !IsInvariantWithoutFormat(value, called)
                ? $"{Name(declaring)}.AppendFormatted<{Name(value)}>"
                : null;
        }

        if (hasProvider)
        {
            return null;
        }

        if ((declaring == typeof(IFormattable) && called.Name == nameof(IFormattable.ToString))
            || ((declaring == typeof(ISpanFormattable) || declaring == typeof(IUtf8SpanFormattable)) && called.Name == nameof(ISpanFormattable.TryFormat)))
        {
            return $"{Name(declaring)}.{called.Name} with no provider";
        }

        if ((declaring == typeof(Convert) && called.Name == nameof(Convert.ToString))
            || (declaring == typeof(StringBuilder) && called.Name is nameof(StringBuilder.Append) or nameof(StringBuilder.Insert))
            || (typeof(TextWriter).IsAssignableFrom(declaring) && called.Name is nameof(TextWriter.Write) or nameof(TextWriter.WriteLine)))
        {
            Type? value = parameters.Select(p => p.ParameterType).FirstOrDefault(IsCultureSensitive) ?? boxedArgument;
            return value is not null && !IsInvariantWithoutFormat(value, called) ? $"{Name(declaring)}.{called.Name}({Name(value)})" : null;
        }

        if (declaring == typeof(Convert)
            && ((called is MethodInfo { ReturnType: Type converted } && IsCultureSensitive(converted) && parameters is [{ ParameterType: Type from }] && (from == typeof(string) || from == typeof(object)))
                || called.Name == nameof(Convert.ChangeType)))
        {
            return $"Convert.{called.Name}({string.Join(", ", parameters.Select(p => Name(p.ParameterType)))})";
        }

        if (declaring == typeof(string)
            && called.Name is nameof(string.Join) or nameof(string.Concat)
            && called is MethodInfo { IsGenericMethod: true } joined
            && IsCultureSensitive(joined.GetGenericArguments()[0])
            && !IsInvariantWithoutFormat(joined.GetGenericArguments()[0], called))
        {
            return $"string.{called.Name}<{Name(joined.GetGenericArguments()[0])}>";
        }

        if ((declaring == typeof(string) && called.Name is nameof(string.Format) or nameof(string.Concat) or nameof(string.Join))
            || (declaring == typeof(StringBuilder) && called.Name == nameof(StringBuilder.AppendFormat))
            || (declaring == typeof(MemoryExtensions) && called.Name == nameof(MemoryExtensions.TryWrite)))
        {
            // A CompositeFormat overload takes its arguments as generic type parameters, not boxed.
            Type? genericArgument = called is MethodInfo { IsGenericMethod: true } composite
                ? composite.GetGenericArguments().FirstOrDefault(IsCultureSensitive)
                : null;

            return boxedArgument is not null && !IsInvariantWithoutFormat(boxedArgument, called) ? $"{Name(declaring)}.{called.Name} of a boxed {Name(boxedArgument)}"
                : genericArgument is not null ? $"{Name(declaring)}.{called.Name}<{Name(genericArgument)}> with no provider"
                : null;
        }

        if (declaring == typeof(object) && called.Name == nameof(ToString) && constrainedType is null && popped is [{ Boxed: Type boxedThis }])
        {
            return IsInvariantWithoutFormat(boxedThis, called) ? null : $"object.ToString() of a boxed {Name(boxedThis)}";
        }

        Type? target = IsCultureSensitive(declaring) ? declaring
            : declaring == typeof(object) && constrainedType is not null && IsCultureSensitive(constrainedType) ? constrainedType
            : null;

        if (target is not null
            && FormatAndParseNames.Contains(called.Name)
            && !HasInvariantFormat(target, called, popped)
            && !(called.Name == nameof(ToString) && IsInvariantWithoutFormat(target, called)))
        {
            return $"{Name(target)}.{called.Name}({string.Join(", ", parameters.Select(p => Name(p.ParameterType)))})";
        }

        return null;
    }

    /// <summary>
    /// Gets the value passed for the first parameter of a call that matches, if the call's arguments are known.
    /// </summary>
    private static StackValue? Argument(MethodBase called, StackValue[] popped, Func<ParameterInfo, bool> match)
    {
        ParameterInfo[] parameters = called.GetParameters();
        int index = Array.FindIndex(parameters, p => match(p));
        return index >= 0 && popped.Length >= parameters.Length ? popped[popped.Length - parameters.Length + index] : null;
    }

    /// <summary>
    /// Gets whether a call takes an <see cref="IFormatProvider"/> and is given one that is not null or the current culture.
    /// </summary>
    private static bool HasProvider(MethodBase called, StackValue[] popped) =>
        called.GetParameters().Any(p => p.ParameterType == typeof(IFormatProvider))
        && Argument(called, popped, p => p.ParameterType == typeof(IFormatProvider)) is not { IsNullOrCurrentCulture: true };

    /// <summary>
    /// Gets whether a call's format argument is a literal standard format that is the same in every culture.
    /// </summary>
    private static bool HasInvariantFormat(Type value, MethodBase called, StackValue[] popped) =>
        InvariantFormats.TryGetValue(Nullable.GetUnderlyingType(value) ?? value, out string[]? formats)
        && Argument(called, popped, p => p.Name == "format" && (p.ParameterType == typeof(string) || p.ParameterType == typeof(ReadOnlySpan<char>))) is { Literal: string literal }
        && formats.Contains(literal);

    /// <summary>
    /// Gets whether a call formats a value of the type without a format, and the type's default format is the
    /// same in every culture. <see cref="TimeSpan"/>'s is the constant <c>"c"</c> format. A call with a format
    /// parameter, such as <see cref="string.Format(string, object?)"/>, can still apply a culture-sensitive one.
    /// </summary>
    private static bool IsInvariantWithoutFormat(Type value, MethodBase called) =>
        (Nullable.GetUnderlyingType(value) ?? value) == typeof(TimeSpan)
        && !called.GetParameters().Any(p => p.Name == "format");

    private static bool IsCurrentCultureGetter(MethodBase? called) =>
        called is MethodInfo getter && CurrentCultureGetters.Contains((getter.DeclaringType!, getter.Name));

    /// <summary>
    /// Gets the first sensitive element type of a tuple or key-value pair, whose <c>ToString</c> formats each
    /// element with the current culture.
    /// </summary>
    private static Type? SensitiveTupleElement(Type type) =>
        type.IsGenericType && TupleTypes.Contains(type.GetGenericTypeDefinition())
            ? type.GetGenericArguments().Select(t => IsCultureSensitive(t) ? t : SensitiveTupleElement(t)).FirstOrDefault(t => t is not null)
            : null;

    /// <summary>
    /// Reports a <see cref="FormattableString"/> holding a sensitive value that is formatted, or passed on, other
    /// than by <see cref="FormattableString.Invariant"/> or a <c>ToString</c> with a provider.
    /// </summary>
    private static string? FormattableStringMisuse(OpCode opCode, MethodBase? called, StackValue[] popped)
    {
        if (popped.FirstOrDefault(v => v.FormattableOf is not null)?.FormattableOf is not Type formatted
            || opCode == OpCodes.Dup
            || opCode == OpCodes.Pop
            || opCode.Name!.StartsWith("stloc", StringComparison.Ordinal))
        {
            return null;
        }

        bool invariant = called is MethodInfo { Name: nameof(FormattableString.Invariant) } && called.DeclaringType == typeof(FormattableString);
        bool toStringWithProvider = called is MethodInfo { Name: nameof(ToString) } && HasProvider(called, popped);

        return invariant || toStringWithProvider
            ? null
            : $"FormattableString of a boxed {Name(formatted)} used by {(called is null ? opCode.Name : $"{Name(called.DeclaringType!)}.{called.Name}")}";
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
        : type == typeof(MemoryExtensions.TryWriteInterpolatedStringHandler) ? "MemoryExtensions.TryWriteInterpolatedStringHandler"
        : type == typeof(System.Text.Unicode.Utf8.TryWriteInterpolatedStringHandler) ? "Utf8.TryWriteInterpolatedStringHandler"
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

        public static StackValue NullOrCurrentCulture { get; } = new(null, null) { IsNullOrCurrentCulture = true };

        /// <summary>
        /// Gets a value indicating whether the value is <see langword="null"/> or the current culture, as a provider.
        /// </summary>
        public bool IsNullOrCurrentCulture { get; init; }

        /// <summary>
        /// Gets the string literal the value is, or was converted from.
        /// </summary>
        public string? Literal { get; init; }

        /// <summary>
        /// Gets the sensitive type a <see cref="FormattableString"/> value holds boxed.
        /// </summary>
        public Type? FormattableOf { get; init; }

        /// <summary>
        /// Gets, for an interpolated string handler constructed with <c>newobj</c>, whether it was given a provider.
        /// </summary>
        public bool? HandlerHasProvider { get; init; }
    }

    /// <summary>
    /// Code the scan must flag (methods named <c>Flagged...</c>) or must not (<c>Clean...</c>). Each is a
    /// pattern that the client or domain could contain, and that the scan has missed or wrongly flagged before.
    /// </summary>
#pragma warning disable CA1305, CA1304, CA1311, CA1310, CA1309, CA1308 // These samples are culture-sensitive on purpose.
    private static class Samples
    {
        private static string FlaggedTextWriterWriteDecimal(decimal d) { using StringWriter w = new(); w.Write(d); return w.ToString(); }

        private static string FlaggedTextWriterWriteObjectDate(DateTime d) { using StringWriter w = new(); w.Write((object)d); return w.ToString(); }

        private static string FlaggedTextWriterWriteFormatDate(DateTime d) { using StringWriter w = new(); w.Write("{0}", d); return w.ToString(); }

        private static string FlaggedTextWriterWriteLineDouble(double x) { using StringWriter w = new(); w.WriteLine(x); return w.ToString(); }

        private static string FlaggedStringJoinEnumerableDates(IEnumerable<DateTime> ds) => string.Join(",", ds);

        private static string FlaggedStringJoinEnumerableDecimals(IEnumerable<decimal> ds) => string.Join(",", ds);

        private static string FlaggedStringJoinParamsDates(DateTime a, DateTime b) => string.Join(",", a, b);

        private static string FlaggedStringConcatEnumerableDoubles(IEnumerable<double> ds) => string.Concat(ds);

        private static string FlaggedLambdaToString(IEnumerable<DateTime> ds) => string.Join(",", ds.Select(d => d.ToString()));

        private static string FlaggedDateOnlyToString(DateOnly d) => d.ToString();

        private static string FlaggedDecimalToStringN2(decimal d) => d.ToString("N2");

        private static string FlaggedDateTimeToStringU(DateTime d) => d.ToString("U");

        private static string FlaggedTimeSpanToStringG(TimeSpan t) => t.ToString("g");

        private static string FlaggedStringCreateNullProvider(double x) => string.Create(null, $"{x}");

        private static string FlaggedStringCreateCurrentCulture(double x) => string.Create(CultureInfo.CurrentCulture, $"{x}");

        private static string FlaggedStringFormatNullProvider(DateTime d) => string.Format(null, "{0}", d);

        private static string FlaggedToStringCurrentInfo(decimal d) => d.ToString("0.00", NumberFormatInfo.CurrentInfo);

        private static string FlaggedDecimalTryFormatOmittedProvider(decimal d) { Span<char> buffer = stackalloc char[64]; d.TryFormat(buffer, out int n); return new string(buffer[..n]); }

        private static string FlaggedDoubleTryFormatNullProvider(double x) { Span<char> buffer = stackalloc char[64]; x.TryFormat(buffer, out int n, default, null); return new string(buffer[..n]); }

        private static decimal FlaggedConvertToDecimalString(string s) => Convert.ToDecimal(s);

        private static double FlaggedConvertToDoubleObject(object o) => Convert.ToDouble(o);

        private static DateTime FlaggedConvertToDateTimeString(string s) => Convert.ToDateTime(s);

        private static object FlaggedConvertChangeType(string s) => Convert.ChangeType(s, typeof(decimal));

        private static string FlaggedConvertToStringMethodGroup(IEnumerable<decimal> ds) => string.Join(",", ds.Select(Convert.ToString));

        private static string FlaggedConvertToStringMethodGroupDates(IEnumerable<DateTime> ds) => string.Join(",", ds.Select(Convert.ToString));

        private static IEnumerable<DateTime> FlaggedDateTimeParseMethodGroup(IEnumerable<string> ss) => ss.Select(DateTime.Parse);

        private static string FlaggedFormattableStringToString(DateTime d) { FormattableString f = $"{d}"; return f.ToString(); }

        private static string FlaggedDateStoredInObjectLocal(DateTime d) { object o = d; return o.ToString()!; }

        private static string FlaggedStringBuilderAppendLineInterpolated(DateTime d) { StringBuilder b = new(); b.AppendLine($"{d}"); return b.ToString(); }

        private static string FlaggedFloatInterpolation(float f) => $"{f}";

        private static string FlaggedToLowerCurrentCulture(string s) => s.ToLower(CultureInfo.CurrentCulture);

        private static string FlaggedToUpperNullCulture(string s) => s.ToUpper(null);

        private static string FlaggedTextInfoToUpper(string s) => CultureInfo.CurrentCulture.TextInfo.ToUpper(s);

        private static string FlaggedThreadCurrentCulture(decimal d) => d.ToString(Thread.CurrentThread.CurrentCulture);

        private static string FlaggedDefaultThreadCurrentCulture(decimal d) => d.ToString(CultureInfo.DefaultThreadCurrentCulture);

        private static string FlaggedCurrentCultureDateTimeFormat(DateTime d) => d.ToString(CultureInfo.CurrentCulture.DateTimeFormat);

        private static string FlaggedCurrentCultureNumberFormat(decimal d) => d.ToString(CultureInfo.CurrentCulture.NumberFormat);

        private static string FlaggedStringFormatCompositeNullProvider(decimal d) => string.Format(null, CompositeFormat.Parse("{0}"), d);

        private static string FlaggedAppendFormatCompositeNullProvider(DateTime d) { StringBuilder b = new(); b.AppendFormat(null, CompositeFormat.Parse("{0}"), d); return b.ToString(); }

        private static string FlaggedIFormattableNullProvider(decimal d) => ((IFormattable)d).ToString(null, null);

        private static string FlaggedGenericIFormattableNullProvider<T>(T value)
            where T : IFormattable => value.ToString(null, null);

        private static string FlaggedSpanTryWrite(decimal d) { Span<char> buffer = stackalloc char[64]; buffer.TryWrite($"{d}", out int n); return new string(buffer[..n]); }

        private static string FlaggedValueTupleToString(decimal d) => (d, 1).ToString();

        private static string FlaggedTimeSpanInterpolationFormatG(TimeSpan t) => $"{t:g}";

        private static string FlaggedStringFormatBoxedTimeSpan(TimeSpan t) => string.Format("{0:g}", t);

        private static string CleanTimeSpanToString(TimeSpan t) => t.ToString();

        private static string CleanTimeSpanInterpolation(TimeSpan t) => $"{t}";

        private static string CleanNullableTimeSpanToString(TimeSpan? t) => t.ToString()!;

        private static string CleanToLowerInvariantCulture(string s) => s.ToLower(CultureInfo.InvariantCulture);

        private static string CleanInvariantNumberFormat(decimal d) => d.ToString(CultureInfo.InvariantCulture.NumberFormat);

        private static string CleanSpanTryWriteInvariant(decimal d) { Span<char> buffer = stackalloc char[64]; buffer.TryWrite(CultureInfo.InvariantCulture, $"{d}", out int n); return new string(buffer[..n]); }

        private static string CleanStringFormatCompositeInvariant(decimal d) => string.Format(CultureInfo.InvariantCulture, CompositeFormat.Parse("{0}"), d);

        private static string CleanValueTupleOfIntsToString(int i) => (i, 1).ToString();

        private static string CleanDateTimeOffsetToStringO(DateTimeOffset d) => d.ToString("O");

        private static string CleanDateTimeToStringLowerO(DateTime d) => d.ToString("o");

        private static string CleanDateTimeToStringR(DateTime d) => d.ToString("R");

        private static string CleanDateTimeToStringLowerR(DateTime d) => d.ToString("r");

        private static string CleanDateTimeToStringS(DateTime d) => d.ToString("s");

        private static string CleanDateTimeToStringLowerU(DateTime d) => d.ToString("u");

        private static string CleanDateOnlyToStringO(DateOnly d) => d.ToString("O");

        private static string CleanTimeSpanToStringC(TimeSpan t) => t.ToString("c");

        private static string CleanDateTimeTryFormatO(DateTime d) { Span<char> buffer = stackalloc char[64]; d.TryFormat(buffer, out int n, "O"); return new string(buffer[..n]); }

        private static string CleanInterpolationFormatO(DateTimeOffset d) => $"{d:O}";

        private static string CleanToStringONullProvider(DateTime d) => d.ToString("O", null);

        private static string CleanFormattableStringInvariant(DateTime d) => FormattableString.Invariant($"{d}");

        private static string CleanFormattableToStringInvariantProvider(DateTime d) { FormattableString f = $"{d}"; return f.ToString(CultureInfo.InvariantCulture); }

        private static string CleanStringFormatInvariant(DateTime d) => string.Format(CultureInfo.InvariantCulture, "{0}", d);

        private static string CleanStringCreateInvariant(double x) => string.Create(CultureInfo.InvariantCulture, $"{x}");

        private static string CleanDecimalTryFormatInvariant(decimal d) { Span<char> buffer = stackalloc char[64]; d.TryFormat(buffer, out int n, default, CultureInfo.InvariantCulture); return new string(buffer[..n]); }

        private static decimal CleanConvertToDecimalInvariant(string s) => Convert.ToDecimal(s, CultureInfo.InvariantCulture);

        private static string CleanConvertToStringMethodGroupOfStrings(IEnumerable<string> ss) => string.Join(",", ss.Select(Convert.ToString));

        private static string CleanIntToString(int i) => i.ToString();

        private static string CleanLongInterpolation(long l) => $"{l}";

        private static string CleanStringJoinStrings(IEnumerable<string> ss) => string.Join(",", ss);
    }
#pragma warning restore CA1305, CA1304, CA1311, CA1310, CA1309, CA1308
}
