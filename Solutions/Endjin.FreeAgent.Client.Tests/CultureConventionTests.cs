// <copyright file="CultureConventionTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;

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
/// functions):
/// </para>
/// <list type="bullet">
/// <item>a call to <c>ToString</c>, <c>Parse</c>, <c>TryParse</c>, <c>ParseExact</c> or <c>TryParseExact</c> on
/// one of the <see cref="CultureSensitiveTypes"/> (or its nullable form) through an overload that takes no
/// <see cref="IFormatProvider"/>, including a constrained call to <see cref="object.ToString"/>;</item>
/// <item>a call to <see cref="DefaultInterpolatedStringHandler"/>'s <c>AppendFormatted&lt;T&gt;</c> for one of
/// those types or its nullable form, which is what <c>$"{date:yyyy-MM-dd}"</c> compiles to;</item>
/// <item>a call to <see cref="string.ToLower()"/> or <see cref="string.ToUpper()"/>.</item>
/// </list>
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

    private static readonly string[] FormatAndParseNames = ["ToString", "Parse", "TryParse", "ParseExact", "TryParseExact"];

    /// <summary>
    /// Findings that are deliberate, keyed by the finding text the test reports, with the reason each is safe.
    /// </summary>
    private static readonly Dictionary<string, string> AllowList = new()
    {
    };

    /// <summary>
    /// TEMPORARY: types whose culture fixes are being made in parallel work packages (5A and 5C). Integration
    /// removes this exclusion, after which their findings must be fixed or added to <see cref="AllowList"/>.
    /// </summary>
    private static readonly string[] TemporarilyExcludedClientTypes =
    [
        // 5A
        "Mileages", "CorporationTaxReturns", "FinalAccountsReports", "SelfAssessmentReturns",
        "EcMossSalesTaxRates", "TrialBalances", "PayrollProfiles", "RecurringInvoices",

        // 5C
        "CacheGeneration", "ClientBase", "FreeAgentClient",
    ];

    /// <summary>
    /// TEMPORARY: the domain assembly's culture fixes are being made in work package 5C. Integration sets
    /// this to <see langword="false"/> (and removes it).
    /// </summary>
    private const bool DomainAssemblyTemporarilyExcluded = true;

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
        IEnumerable<Type> client = typeof(FreeAgentClient).Assembly.GetTypes()
            .Where(type => !TemporarilyExcludedClientTypes.Contains(ClientIl.OuterType(type).Name));

#pragma warning disable CS0162 // Unreachable code: the exclusion is temporary.
        IEnumerable<Type> domain = DomainAssemblyTemporarilyExcluded ? [] : typeof(Contact).Assembly.GetTypes();
#pragma warning restore CS0162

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

    private static IEnumerable<string> Findings(MethodBase method)
    {
        Type? constrainedType = null;

        foreach (ClientIl.Instruction instruction in ClientIl.Instructions(method))
        {
            if (instruction.OpCode == OpCodes.Constrained)
            {
                constrainedType = ResolveType(method, instruction.Operand);
                continue;
            }

            if (instruction.OpCode.OperandType == OperandType.InlineMethod
                && ClientIl.ResolveMethod(method, instruction.Operand) is MethodBase called
                && Finding(called, constrainedType) is string finding)
            {
                yield return finding;
            }

            constrainedType = null;
        }
    }

    private static string? Finding(MethodBase called, Type? constrainedType)
    {
        Type declaring = called.DeclaringType!;
        ParameterInfo[] parameters = called.GetParameters();

        if (declaring == typeof(string)
            && called.Name is nameof(string.ToLower) or nameof(string.ToUpper)
            && parameters.Length == 0)
        {
            return $"string.{called.Name}()";
        }

        if (declaring == typeof(DefaultInterpolatedStringHandler)
            && called.Name == nameof(DefaultInterpolatedStringHandler.AppendFormatted)
            && called is MethodInfo { IsGenericMethod: true } generic
            && IsCultureSensitive(generic.GetGenericArguments()[0]))
        {
            return $"AppendFormatted<{Name(generic.GetGenericArguments()[0])}>";
        }

        Type? target = IsCultureSensitive(declaring) ? declaring
            : declaring == typeof(object) && constrainedType is not null && IsCultureSensitive(constrainedType) ? constrainedType
            : null;

        if (target is not null
            && FormatAndParseNames.Contains(called.Name)
            && !parameters.Any(p => p.ParameterType == typeof(IFormatProvider)))
        {
            return $"{Name(target)}.{called.Name}({string.Join(", ", parameters.Select(p => Name(p.ParameterType)))})";
        }

        return null;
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
        Nullable.GetUnderlyingType(type) is Type underlying ? $"{underlying.Name}?" : type.IsByRef ? $"{Name(type.GetElementType()!)}&" : type.Name;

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
}
