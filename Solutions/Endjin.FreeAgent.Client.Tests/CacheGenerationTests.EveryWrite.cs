// <copyright file="CacheGenerationTests.EveryWrite.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Collections;
using System.Collections.Immutable;
using System.Net;
using System.Reflection;

using Endjin.FreeAgent.Domain;

using Microsoft.Extensions.Logging;

namespace Endjin.FreeAgent.Client.Tests;

/// <summary>
/// A behavioural check, for every public write method of every resource class, that the write expires the
/// cache: when it succeeds, when the server answers 500, and when the request throws.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="CacheConventionTests"/> reads the IL to check that each write sends its request through
/// <see cref="CacheGeneration.InvalidateAfterAsync{T}(Task{T})"/>, but IL cannot show every way a write can
/// skip the invalidation or finish before it. The other behavioural tests in this class run one write per
/// class. These run them all.
/// </para>
/// <para>
/// A write method is a public instance method of a resource class that returns a <see cref="Task"/> and whose
/// name does not start with <c>Get</c>. Its arguments come from <see cref="EveryWriteArgument"/>, or from
/// <see cref="EveryWriteOverrides"/> when the generated ones would fail validation before a request is sent.
/// A method that can be run neither way must be in <see cref="EveryWriteSkipped"/> with a reason, or
/// <see cref="EveryWriteMethod_IsRunOrSkipped"/> fails.
/// </para>
/// <para>
/// Each run primes a cached read of the class (see <see cref="ReadCaseFor"/>), holds the write's response at
/// the handler, and checks that the write does not complete while its response is held, that a read made
/// while it is held still comes from the cache (the write must not expire the cache before its request
/// completes), and that the read after the write goes to the network again.
/// </para>
/// </remarks>
public partial class CacheGenerationTests
{
    private static readonly TimeSpan EveryWriteTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Gets calls for write methods whose generated arguments would fail the method's own validation before
    /// it sends a request.
    /// </summary>
    private static Dictionary<string, Func<FreeAgentClient, Task>> EveryWriteOverrides { get; } = new(StringComparer.Ordinal)
    {
        ["BankStatementUploads.UploadStatementAsync(Uri, String, String, CancellationToken)"] =
            c => c.BankStatementUploads.UploadStatementAsync(BankAccount, Convert.ToBase64String([1, 2, 3]), "csv"),
        ["BankStatementUploads.UploadStatementFromBytesAsync(Uri, Byte[], String, CancellationToken)"] =
            c => c.BankStatementUploads.UploadStatementFromBytesAsync(BankAccount, [1, 2, 3], "csv"),
        ["BankStatementUploads.UploadStatementFromStreamAsync(Uri, Stream, String, CancellationToken)"] =
            c => c.BankStatementUploads.UploadStatementFromStreamAsync(BankAccount, new MemoryStream([1, 2, 3]), "csv"),
        ["BankStatementUploads.UploadStatementFromFileAsync(Uri, String, CancellationToken)"] = UploadStatementFromTemporaryFileAsync,
        ["EstimateItems.CreateAsync(EstimateItem, CancellationToken)"] =
            c => c.EstimateItems.CreateAsync(new EstimateItem { Estimate = new Uri(c.ApiBaseUrl, "v2/estimates/1") }),
        ["SalesTaxPeriods.CreateAsync(SalesTaxPeriod, CancellationToken)"] = c => c.SalesTaxPeriods.CreateAsync(new SalesTaxPeriod
        {
            SalesTaxName = "VAT",
            SalesTaxRegistrationStatus = default(SalesTaxRegistrationStatus),
            SalesTaxIsValueAdded = true,
            SalesTaxRate1 = 20m,
            EffectiveDate = new DateOnly(2024, 4, 1),
        }),
        ["Tasks.CreateAsync(TaskItem, CancellationToken)"] = c => c.Tasks.CreateAsync(new TaskItem { Name = "T", IsBillable = false, Status = "Active", Project = new Uri(c.ApiBaseUrl, "v2/projects/1") }),
        ["Tasks.UpdateTaskAsync(TaskItem, CancellationToken)"] = c => c.Tasks.UpdateTaskAsync(new TaskItem { Name = "T", IsBillable = false, Status = "Active", Url = new Uri(c.ApiBaseUrl, "v2/tasks/1") }),
#pragma warning disable CS0618 // The obsolete overload is still a write that must expire the cache.
        ["Timeslips.UpdateAsync(Timeslip, CancellationToken)"] = c => c.Timeslips.UpdateAsync(new Timeslip { Url = new Uri(c.ApiBaseUrl, "v2/timeslips/1") }),
#pragma warning restore CS0618
    };

    private static Uri BankAccount => new("https://api.freeagent.com/v2/bank_accounts/1");

    /// <summary>
    /// Gets the write methods that are not run, with the reason.
    /// </summary>
    private static Dictionary<string, string> EveryWriteSkipped { get; } = new(StringComparer.Ordinal)
    {
    };

    /// <summary>
    /// Gets how the fake handler answers the write request.
    /// </summary>
    public enum WriteOutcome
    {
        /// <summary>200 with an empty JSON object.</summary>
        Succeeds,

        /// <summary>500.</summary>
        ServerError,

        /// <summary>The request throws <see cref="HttpRequestException"/>, as for a lost connection.</summary>
        Throws,
    }

    /// <summary>
    /// Gets every write method, each with every outcome.
    /// </summary>
    public static IEnumerable<object[]> EveryWriteCase => EveryWriteMethods()
        .Where(m => !EveryWriteSkipped.ContainsKey(Signature(m)))
        .SelectMany(m => Enum.GetValues<WriteOutcome>().Select(outcome => new object[] { Signature(m), outcome }));

    [TestMethod]
    public void EveryWriteMethod_IsRunOrSkipped()
    {
        // Arrange
        string[] signatures = [.. EveryWriteMethods().Select(Signature)];

        // Act
        string[] notRunnable = [.. EveryWriteMethods()
            .Where(m => !EveryWriteSkipped.ContainsKey(Signature(m)) && !EveryWriteOverrides.ContainsKey(Signature(m)))
            .Where(m => m.GetParameters().Any(p => !CanCreate(p)))
            .Select(m => $"{Signature(m)}: no argument for {string.Join(", ", m.GetParameters().Where(p => !CanCreate(p)).Select(p => p.Name))}")];
        string[] stale = [.. EveryWriteSkipped.Keys.Concat(EveryWriteOverrides.Keys).Where(s => !signatures.Contains(s))];
        string[] both = [.. EveryWriteSkipped.Keys.Intersect(EveryWriteOverrides.Keys)];

        // Assert
        signatures.Length.ShouldBeGreaterThan(100, "The scan should find the resource classes' write methods.");
        notRunnable.ShouldBeEmpty("Add an argument factory, an override or a skip entry with a reason for these new write methods.");
        stale.ShouldBeEmpty("These entries name write methods that no longer exist.");
        both.ShouldBeEmpty("A method is either run or skipped.");
        EveryWriteSkipped.Values.ShouldAllBe(reason => !string.IsNullOrWhiteSpace(reason));
    }

    [TestMethod]
    [DynamicData(nameof(EveryWriteCase))]
    public async Task EveryWriteMethod_ExpiresTheCacheAndDoesNotFinishBeforeItsRequest(string signature, WriteOutcome outcome)
    {
        // Arrange
        MethodInfo method = EveryWriteMethods().Single(m => Signature(m) == signature);
        using MemoryCache cache = new(new MemoryCacheOptions());
        using WriteGateHandler gate = new() { Outcome = outcome };
        using HttpClient httpClient = new(gate);
        IHttpClientFactory factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(Arg.Any<string>()).Returns(httpClient);
        FreeAgentClient client = new(new FreeAgentOptionsBuilder().Build(), cache, factory, Substitute.For<ILoggerFactory>());
        await TestHelper.SetupForTestingAsync(client, factory).ConfigureAwait(false);

        ReadCase read = ReadCaseFor(method.DeclaringType!.Name);
        gate.ReadBody = read.Body;
        await read.ReadAsync(client, cache).ConfigureAwait(false);
        await read.ReadAsync(client, cache).ConfigureAwait(false);
        gate.Reads.ShouldBe(1, "The second read should come from the cache.");

        // Act: from here until the write ends, every request is the write's, whatever its method, because some
        // FreeAgent actions are GETs.
        gate.Writing = true;
        Task write = Invoke(client, cache, method);
        await Task.WhenAny(write, gate.WriteReceived, Task.Delay(EveryWriteTimeout)).ConfigureAwait(false);
        bool sent = gate.WriteReceived.IsCompleted;

        // A correct write cannot complete while its response is held; one that does not wait for its request
        // completes at once.
        if (sent)
        {
            await Task.WhenAny(write, Task.Delay(TimeSpan.FromMilliseconds(100))).ConfigureAwait(false);
        }

        bool completedWhileHeld = sent && write.IsCompleted;

        // While the response is held, the write has not completed, so the cache must still serve the read. A
        // write that expires the cache before its request completes lets this read go to the network, where the
        // handler holds it as part of the write.
        int requestsWhileHeld = gate.WriteRequests;
        Task readWhileHeld = read.ReadAsync(client, cache);
        await Task.WhenAny(readWhileHeld, Task.Delay(TimeSpan.FromSeconds(2))).ConfigureAwait(false);
        bool readWhileHeldWentToTheNetwork = gate.WriteRequests != requestsWhileHeld || !readWhileHeld.IsCompleted;

        gate.Release();
        Exception? failure = await Catch(write).ConfigureAwait(false);
        await Catch(readWhileHeld).ConfigureAwait(false);
        gate.Writing = false;

        int readsBefore = gate.Reads;
        await read.ReadAsync(client, cache).ConfigureAwait(false);

        // Assert
        sent.ShouldBeTrue($"{signature} sent no write request: {failure?.GetType().Name} {failure?.Message}");
        completedWhileHeld.ShouldBeFalse($"{signature} completed before the response to its request arrived.");
        readWhileHeldWentToTheNetwork.ShouldBeFalse($"{signature} expired the cache before its request completed.");
        gate.Reads.ShouldBe(readsBefore + 1, $"After {signature} ({outcome}), the read came from the cache.");
        if (outcome != WriteOutcome.Succeeds)
        {
            failure.ShouldNotBeNull($"{signature} ({outcome}) should throw.");
        }
    }

    private static IEnumerable<MethodInfo> EveryWriteMethods() => ClientIl.ResourceTypes
        .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        .Where(m => !m.Name.StartsWith("Get", StringComparison.Ordinal) && typeof(Task).IsAssignableFrom(m.ReturnType))
        .OrderBy(Signature, StringComparer.Ordinal);

    private static string Signature(MethodInfo method) =>
        $"{method.DeclaringType!.Name}.{method.Name}({string.Join(", ", method.GetParameters().Select(p => TypeName(p.ParameterType)))})";

    private static string TypeName(Type type) =>
        Nullable.GetUnderlyingType(type) is Type underlying ? $"{TypeName(underlying)}?"
        : type.IsGenericType ? $"{type.Name[..type.Name.IndexOf('`', StringComparison.Ordinal)]}<{string.Join(", ", type.GetGenericArguments().Select(TypeName))}>"
        : type.Name;

    private static Task Invoke(FreeAgentClient client, IMemoryCache cache, MethodInfo method)
    {
        try
        {
            if (EveryWriteOverrides.TryGetValue(Signature(method), out Func<FreeAgentClient, Task>? call))
            {
                return call(client);
            }

            object resource = Resource(client, cache, method.DeclaringType!);
            return (Task)method.Invoke(resource, [.. method.GetParameters().Select(EveryWriteArgument)])!;
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            return Task.FromException(ex.InnerException);
        }
    }

    /// <summary>
    /// Gets the resource instance the client exposes for a type, or a new one for a type it does not expose.
    /// </summary>
    private static object Resource(FreeAgentClient client, IMemoryCache cache, Type type)
    {
        if (typeof(FreeAgentClient).GetProperties().FirstOrDefault(p => p.PropertyType == type) is PropertyInfo property)
        {
            return property.GetValue(client)!;
        }

        ConstructorInfo? withCache = type.GetConstructor([typeof(FreeAgentClient), typeof(IMemoryCache)]);
        return withCache is not null
            ? withCache.Invoke([client, cache])
            : type.GetConstructor([typeof(FreeAgentClient)])!.Invoke([client]);
    }

    private static bool CanCreate(ParameterInfo parameter)
    {
        try
        {
            _ = EveryWriteArgument(parameter);
            return true;
        }
        catch (NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>
    /// Gets an argument for a write method's parameter: its default value if it has one, or a value of its type.
    /// </summary>
    private static object? EveryWriteArgument(ParameterInfo parameter) =>
        parameter.HasDefaultValue ? parameter.DefaultValue is null && parameter.ParameterType.IsValueType ? Activator.CreateInstance(parameter.ParameterType) : parameter.DefaultValue
        : parameter.Name == "updated" ? Changed(EveryWriteValue(parameter.ParameterType)!)
        : EveryWriteValue(parameter.ParameterType);

    /// <summary>
    /// Changes one value of a resource, because an update without a change sends no request.
    /// </summary>
    private static object Changed(object resource)
    {
        PropertyInfo property = resource.GetType().GetProperties().First(p => p.CanWrite
            && (p.PropertyType == typeof(string) || p.PropertyType == typeof(decimal?))
            && p.GetCustomAttribute<System.Text.Json.Serialization.JsonPropertyNameAttribute>() is not null);
        property.SetValue(resource, property.PropertyType == typeof(string) ? "changed" : 1m);
        return resource;
    }

    private static object? EveryWriteValue(Type type)
    {
        Type? underlying = Nullable.GetUnderlyingType(type);
        if (underlying is not null)
        {
            return EveryWriteValue(underlying);
        }

        if (type == typeof(string)) { return "1"; }
        if (type == typeof(Uri)) { return new Uri("https://api.freeagent.com/v2/contacts/1"); }
        if (type == typeof(DateOnly)) { return new DateOnly(2024, 3, 31); }
        if (type == typeof(DateTime)) { return new DateTime(2024, 3, 31, 0, 0, 0, DateTimeKind.Utc); }
        if (type == typeof(DateTimeOffset)) { return new DateTimeOffset(2024, 3, 31, 0, 0, 0, TimeSpan.Zero); }
        if (type == typeof(int)) { return 2024; }
        if (type == typeof(long)) { return 1L; }
        if (type == typeof(decimal)) { return 1m; }
        if (type == typeof(bool)) { return true; }
        if (type == typeof(CancellationToken)) { return CancellationToken.None; }
        if (type == typeof(Stream)) { return new MemoryStream([1, 2, 3]); }
        if (type == typeof(byte[])) { return new byte[] { 1, 2, 3 }; }
        if (type.IsEnum) { return Enum.GetValues(type).GetValue(0); }

        if (type.IsArray)
        {
            Array array = Array.CreateInstance(type.GetElementType()!, 1);
            array.SetValue(EveryWriteValue(type.GetElementType()!), 0);
            return array;
        }

        if (type.IsGenericType && typeof(IEnumerable).IsAssignableFrom(type))
        {
            Type element = type.GetGenericArguments()[0];
            IList list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(element))!;
            list.Add(EveryWriteValue(element));
            Type definition = type.GetGenericTypeDefinition();
            return definition == typeof(ImmutableList<>) ? typeof(ImmutableList).GetMethods().First(m => m.Name == nameof(ImmutableList.CreateRange)).MakeGenericMethod(element).Invoke(null, [list])
                : definition == typeof(ImmutableArray<>) ? typeof(ImmutableArray).GetMethods().First(m => m.Name == nameof(ImmutableArray.CreateRange) && m.GetParameters().Length == 1).MakeGenericMethod(element).Invoke(null, [list])
                : type.IsAssignableFrom(list.GetType()) ? list
                : throw new NotSupportedException($"No value for {type}.");
        }

        if (type.IsClass && type.Namespace == typeof(Contact).Namespace && type.GetConstructor(Type.EmptyTypes) is not null)
        {
            return Activator.CreateInstance(type);
        }

        throw new NotSupportedException($"No value for {type}.");
    }

    private static async Task UploadStatementFromTemporaryFileAsync(FreeAgentClient client)
    {
        string path = Path.Combine(Path.GetTempPath(), $"freeagent-statement-{Guid.NewGuid():N}.csv");
        await File.WriteAllTextAsync(path, "date,amount").ConfigureAwait(false);
        try
        {
            await client.BankStatementUploads.UploadStatementFromFileAsync(BankAccount, path).ConfigureAwait(false);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static async Task<Exception?> Catch(Task task)
    {
        try
        {
            await task.WaitAsync(EveryWriteTimeout).ConfigureAwait(false);
            return null;
        }
        catch (Exception ex)
        {
            return ex;
        }
    }

    /// <summary>
    /// Answers every request made outside a write with the read body, counting them, and holds every
    /// request made during a write until released, then answers it as <see cref="Outcome"/> says.
    /// </summary>
    private sealed class WriteGateHandler : HttpMessageHandler
    {
        private readonly TaskCompletionSource writeReceived = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int reads;
        private int writeRequests;

        public string ReadBody { get; set; } = "{}";

        public WriteOutcome Outcome { get; init; }

        public int Reads => Volatile.Read(ref this.reads);

        public int WriteRequests => Volatile.Read(ref this.writeRequests);

        public Task WriteReceived => this.writeReceived.Task;

        public bool Writing { get; set; }

        public void Release() => this.release.TrySetResult();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (!this.Writing)
            {
                Interlocked.Increment(ref this.reads);
                return Json(this.ReadBody);
            }

            Interlocked.Increment(ref this.writeRequests);
            this.writeReceived.TrySetResult();
            await this.release.Task.WaitAsync(cancellationToken).ConfigureAwait(false);

            return this.Outcome switch
            {
                WriteOutcome.Succeeds => Json("{}"),
                WriteOutcome.ServerError => new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent(string.Empty) },
                _ => throw new HttpRequestException("The connection was lost."),
            };
        }
    }

    /// <summary>
    /// Gets the writes that need a response body, with the reason. FreeAgent documents a body for all of them.
    /// </summary>
    private static Dictionary<string, string> WritesThatNeedABody { get; } = new(StringComparer.Ordinal)
    {
        ["Categories.DeleteAsync(String, CancellationToken)"] = "The category it returns no longer exists.",
        ["Estimates.DuplicateAsync(String, CancellationToken)"] = "Only the body has the new estimate's URL.",
        ["Invoices.ConvertToCreditNoteAsync(String, CancellationToken)"] = "Only the body has the new credit note's URL.",
        ["Invoices.DuplicateAsync(String, CancellationToken)"] = "Only the body has the new invoice's URL.",
    };

    /// <summary>
    /// Gets the updates and actions that return the resource they changed.
    /// </summary>
    public static IEnumerable<object[]> WritesThatReturnAnExistingResource => EveryWriteMethods()
        .Where(m => m.ReturnType.IsGenericType
            && !m.Name.StartsWith("Create", StringComparison.Ordinal)
            && !m.Name.StartsWith("Upload", StringComparison.Ordinal)
            && !m.Name.StartsWith("Add", StringComparison.Ordinal)
            && !WritesThatNeedABody.ContainsKey(Signature(m)))
        .Select(m => new object[] { Signature(m) });

    [TestMethod]
    [DynamicData(nameof(WritesThatReturnAnExistingResource))]
    public async Task WriteWhoseResponseHasNoBody_ReadsTheResourceInstead(string signature)
    {
        // Arrange: the write succeeds without a body, and the read that follows gets a 404, which identifies it.
        List<(HttpMethod Method, string Path)> requests = [];
        this.handler.Responder = request =>
        {
            requests.Add((request.Method, request.RequestUri!.AbsolutePath));
            return Task.FromResult(new HttpResponseMessage(requests.Count == 1 ? HttpStatusCode.OK : HttpStatusCode.NotFound) { Content = new StringContent(string.Empty) });
        };

        // Act
        Exception? failure = await Catch(Invoke(this.freeAgentClient, this.cache, EveryWriteMethods().Single(m => Signature(m) == signature)));

        // Assert
        if (signature.StartsWith("EstimateItems.", StringComparison.Ordinal))
        {
            // FreeAgent has no endpoint that reads one estimate item.
            failure.ShouldBeNull();
            requests.Count.ShouldBe(1);
            return;
        }

        failure.ShouldBeOfType<FreeAgentApiException>().StatusCode.ShouldBe(HttpStatusCode.NotFound);
        requests.Count.ShouldBe(2);
        requests[1].Method.ShouldBe(HttpMethod.Get);
        requests[0].Path.ShouldStartWith(requests[1].Path);
    }

    [TestMethod]
    public async Task ActionWhoseResponseHasNoBody_ReturnsTheResourceItReads()
    {
        // Arrange
        this.handler.WriteBody = string.Empty;
        this.handler.ListBody = """{"invoice":{"url":"https://api.freeagent.com/v2/invoices/1","status":"Sent"}}""";

        // Act
        Invoice invoice = await this.freeAgentClient.Invoices.SendEmailAsync("1", new InvoiceEmail());

        // Assert: the email was requested once.
        invoice.Status.ShouldBe("Sent");
        this.handler.WriteRequests.ShouldBe(1);
        this.handler.ListRequests.ShouldBe(1);
    }
}