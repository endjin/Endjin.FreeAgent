// <copyright file="ActionEndpointRetryConventionTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Reflection;
using System.Reflection.Emit;
using System.Text.RegularExpressions;

namespace Endjin.FreeAgent.Client.Tests;

/// <summary>
/// Checks, by reading the client's IL, that every request to a FreeAgent action endpoint is sent with
/// <see cref="RetryMode.NonIdempotent"/>, so it is retried only after a 429.
/// </summary>
/// <remarks>
/// <para>
/// Action endpoints (<c>/transitions/...</c>, <c>mark_as_...</c>, <c>send_email</c>, <c>duplicate</c>,
/// <c>direct_debit</c>, <c>convert_...</c> and the timeslip <c>timer</c>) change state each time they are
/// called. A PUT or GET to one of them must not get the retry rules for its method, because after a 5xx
/// or a transport failure the server may already have acted.
/// </para>
/// <para>
/// The test reads the IL of every method in the client assembly, including the state machines of async
/// methods. A method that loads a string literal naming an action endpoint must send every request it
/// makes through a <see cref="ClientBase"/> helper overload that takes a <see cref="RetryMode"/>, and the
/// last integer constant loaded before that call (the <see cref="RetryMode"/> argument, as the
/// cancellation token that follows it is not a constant) must be <see cref="RetryMode.NonIdempotent"/>.
/// </para>
/// </remarks>
[TestClass]
public class ActionEndpointRetryConventionTests
{
    /// <summary>
    /// The number of requests to action endpoints in the client. Update it when an action is added or removed.
    /// </summary>
    private const int ExpectedActionRequestCount = 36;

    private const BindingFlags AllDeclared =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static readonly string[] PipelineMethodNames =
        ["SendAsync", "GetAsync", "PostAsync", "PutAsync", "DeleteAsync", "PostJsonAsync", "PutJsonAsync"];

    private static readonly Regex ActionEndpointLiteral = new(
        @"/transitions/|/mark_as_\w+$|/send_email$|/duplicate$|/direct_debit$|/timer$|/convert_\w+$",
        RegexOptions.CultureInvariant);

    private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(field => (OpCode)field.GetValue(null)!)
        .ToDictionary(opCode => opCode.Value);

    [TestMethod]
    public void RequestsToActionEndpoints_AreSentAsNonIdempotent()
    {
        // Arrange
        List<ActionRequest> requests = FindActionRequests(typeof(FreeAgentClient).Assembly);

        // Act
        List<string> failures = [.. requests
            .Where(r => r.RetryMode != RetryMode.NonIdempotent)
            .Select(r => $"{r.Caller}: {r.Called} for {string.Join(", ", r.Paths)} ({(r.RetryMode is null ? "no RetryMode argument" : $"RetryMode.{r.RetryMode}")})")
            .Order()];

        // Assert
        requests.Count.ShouldBe(
            ExpectedActionRequestCount,
            $"Requests to action endpoints found:{Environment.NewLine}{string.Join(Environment.NewLine, requests.Select(r => $"{r.Caller}: {string.Join(", ", r.Paths)}").Order())}");
        failures.ShouldBeEmpty(
            $"These requests to action endpoints are not sent with RetryMode.NonIdempotent:{Environment.NewLine}{string.Join(Environment.NewLine, failures)}");
    }

    [TestMethod]
    public void ActionEndpointPattern_MatchesActionsButNotResources()
    {
        // Assert: guards the pattern the convention test relies on.
        ActionEndpointLiteral.IsMatch("/transitions/convert_to_invoice").ShouldBeTrue();
        ActionEndpointLiteral.IsMatch("/mark_as_unpaid").ShouldBeTrue();
        ActionEndpointLiteral.IsMatch("/send_email").ShouldBeTrue();
        ActionEndpointLiteral.IsMatch("/timer").ShouldBeTrue();
        ActionEndpointLiteral.IsMatch("v2/invoices").ShouldBeFalse();
        ActionEndpointLiteral.IsMatch("/pdf").ShouldBeFalse();
        ActionEndpointLiteral.IsMatch("/timeline").ShouldBeFalse();
    }

    private static List<ActionRequest> FindActionRequests(Assembly assembly)
    {
        List<ActionRequest> requests = [];

        foreach (Type type in assembly.GetTypes())
        {
            if (type == typeof(ClientBase) || typeof(ClientBase).IsAssignableFrom(type))
            {
                continue;
            }

            IEnumerable<MethodBase> methods = [.. type.GetMethods(AllDeclared), .. type.GetConstructors(AllDeclared)];
            foreach (MethodBase method in methods)
            {
                List<string> paths = [];
                List<(MethodInfo Called, int? LastConstant)> pipelineCalls = [];
                int? lastConstant = null;

                foreach ((OpCode opCode, int operand, bool hasIntOperand) in Instructions(method))
                {
                    if (opCode.OperandType == OperandType.InlineString)
                    {
                        string literal = method.Module.ResolveString(operand);
                        if (ActionEndpointLiteral.IsMatch(literal))
                        {
                            paths.Add(literal);
                        }
                    }
                    else if (TryGetIntConstant(opCode, operand, hasIntOperand, out int constant))
                    {
                        lastConstant = constant;
                    }
                    else if (opCode.OperandType == OperandType.InlineMethod
                        && ResolveMethod(method, operand) is MethodInfo called
                        && IsPipelineMethod(called))
                    {
                        pipelineCalls.Add((called, lastConstant));
                    }
                }

                if (paths.Count == 0)
                {
                    continue;
                }

                foreach ((MethodInfo called, int? constant) in pipelineCalls)
                {
                    bool takesRetryMode = called.GetParameters().Any(p => p.ParameterType == typeof(RetryMode));
                    requests.Add(new ActionRequest(
                        OuterTypeName(type) + "." + CallerName(method),
                        called.Name,
                        paths,
                        takesRetryMode ? (RetryMode?)constant : null));
                }
            }
        }

        return requests;
    }

    private static bool IsPipelineMethod(MethodInfo method) =>
        method.DeclaringType == typeof(ClientBase) && PipelineMethodNames.Contains(method.Name);

    private static MethodBase? ResolveMethod(MethodBase method, int token)
    {
        Type[]? typeArguments = method.DeclaringType is { IsGenericType: true } declaringType ? declaringType.GetGenericArguments() : null;
        Type[]? methodArguments = method.IsGenericMethod ? method.GetGenericArguments() : null;

        try
        {
            return method.Module.ResolveMethod(token, typeArguments, methodArguments);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static bool TryGetIntConstant(OpCode opCode, int operand, bool hasIntOperand, out int value)
    {
        if (opCode == OpCodes.Ldc_I4_M1)
        {
            value = -1;
            return true;
        }

        if (opCode.Value >= OpCodes.Ldc_I4_0.Value && opCode.Value <= OpCodes.Ldc_I4_8.Value)
        {
            value = opCode.Value - OpCodes.Ldc_I4_0.Value;
            return true;
        }

        if ((opCode == OpCodes.Ldc_I4 || opCode == OpCodes.Ldc_I4_S) && hasIntOperand)
        {
            value = operand;
            return true;
        }

        value = 0;
        return false;
    }

    /// <summary>
    /// Walks a method's IL, returning each instruction's opcode and, for instructions with an integer or
    /// token operand, that operand.
    /// </summary>
    private static IEnumerable<(OpCode OpCode, int Operand, bool HasIntOperand)> Instructions(MethodBase method)
    {
        byte[]? il = method.GetMethodBody()?.GetILAsByteArray();
        if (il is null)
        {
            yield break;
        }

        int position = 0;
        while (position < il.Length)
        {
            short value = il[position++];
            if (value == 0xFE)
            {
                value = (short)(0xFE00 | il[position++]);
            }

            OpCode opCode = OpCodesByValue[value];
            int operandSize = OperandSize(opCode, il, position);

            (int operand, bool hasIntOperand) = operandSize switch
            {
                1 when opCode.OperandType == OperandType.ShortInlineI => ((int)(sbyte)il[position], true),
                4 when opCode.OperandType != OperandType.InlineSwitch => (BitConverter.ToInt32(il, position), true),
                _ => (0, false),
            };

            yield return (opCode, operand, hasIntOperand);
            position += operandSize;
        }
    }

    private static int OperandSize(OpCode opCode, byte[] il, int position) => opCode.OperandType switch
    {
        OperandType.InlineNone => 0,
        OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
        OperandType.InlineVar => 2,
        OperandType.InlineI8 or OperandType.InlineR => 8,
        OperandType.InlineSwitch => 4 + (4 * BitConverter.ToInt32(il, position)),
        _ => 4,
    };

    private static string CallerName(MethodBase method)
    {
        // An async method's body is in MoveNext on a nested type named "<MethodName>d__N".
        if (method.Name == "MoveNext" && method.DeclaringType is { Name: string stateMachine } && stateMachine.StartsWith('<'))
        {
            return stateMachine[1..stateMachine.IndexOf('>')];
        }

        return method.Name;
    }

    private static string OuterTypeName(Type type)
    {
        while (type.DeclaringType is not null)
        {
            type = type.DeclaringType;
        }

        return type.Name;
    }

    private sealed record ActionRequest(string Caller, string Called, List<string> Paths, RetryMode? RetryMode);
}
