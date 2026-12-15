// <copyright file="JsonDefaultsConventionTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Collections;
using System.Collections.Immutable;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

using Endjin.FreeAgent.Domain;

namespace Endjin.FreeAgent.Client.Tests;

/// <summary>
/// Checks that a collection property declared non-nullable is never null, and an
/// <see cref="ImmutableArray{T}"/> is never default, after deserialising JSON that omits its key.
/// </summary>
/// <remarks>
/// The source-generated serializer sets every init-only property when it builds an object, so a key that
/// is absent from the JSON overwrites the property's initializer with null or default. The check runs for
/// every type registered in <see cref="FreeAgentJsonContext"/>, with both
/// <see cref="SharedJsonOptions.SourceGenOptions"/> and <see cref="SharedJsonOptions.Instance"/>.
/// </remarks>
[TestClass]
public class JsonDefaultsConventionTests
{
    private const string SourceGen = nameof(SharedJsonOptions.SourceGenOptions);
    private const string Reflection = nameof(SharedJsonOptions.Instance);

    private static readonly NullabilityInfoContext Nullability = new();

    /// <summary>
    /// Registered types that are not FreeAgent API types and cannot be deserialised. The context registers
    /// <see cref="System.Threading.Tasks.Task"/>, apparently in error, as no Domain type is named <c>Task</c>.
    /// </summary>
    private static readonly HashSet<Type> NotApiTypes = [typeof(Task)];

    [TestMethod]
    [DataRow(SourceGen)]
    [DataRow(Reflection)]
    public void DeserializeEmptyObject_EveryRegisteredType_HasNoNullCollectionAndNoDefaultImmutableArray(string optionsName)
    {
        // Arrange: properties marked required are made optional, so that "{}" can be read for every type and
        // a type with required properties is checked like any other.
        JsonSerializerOptions options = WithoutRequiredProperties(OptionsNamed(optionsName));
        List<Type> registered = RegisteredTypes();
        List<Type> objectTypes = [.. registered.Where(t => !NotApiTypes.Contains(t) && SharedJsonOptions.SourceGenOptions.GetTypeInfo(t).Kind == JsonTypeInfoKind.Object)];
        List<string> failures = [];

        // Act
        foreach (Type type in objectTypes)
        {
            object? value;
            try
            {
                value = JsonSerializer.Deserialize("{}", type, options);
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
            {
                failures.Add($"{type.Name}: deserialising {{}} threw {ex.GetType().Name}: {ex.Message}");
                continue;
            }

            if (value is null)
            {
                failures.Add($"{type.Name}: deserialising {{}} returned null");
                continue;
            }

            failures.AddRange(FindEmptyCollectionViolations(value));
        }

        // Assert
        registered.Count.ShouldBeGreaterThan(200, "The registered types should be read from FreeAgentJsonContext's attributes.");
        objectTypes.ShouldContain(typeof(ContactsRoot));
        objectTypes.ShouldContain(typeof(Bill));
        objectTypes.ShouldContain(typeof(Project), "A type with required properties should be checked.");
        registered
            .Where(t => !objectTypes.Contains(t) && !NotApiTypes.Contains(t))
            .ShouldAllBe(t => SharedJsonOptions.SourceGenOptions.GetTypeInfo(t).Kind != JsonTypeInfoKind.Object);
        NotApiTypes.ShouldAllBe(t => registered.Contains(t), "Remove an exclusion once its type is no longer registered.");
        failures.ShouldBeEmpty(
            $"With {optionsName}:{Environment.NewLine}{string.Join(Environment.NewLine, failures)}");
    }

    [TestMethod]
    public void DeserializeEmptyObject_ImmutableListRoot_EqualsANewInstance()
    {
        // Arrange
        ContactsRoot created = new();

        // Act
        ContactsRoot deserialized = JsonSerializer.Deserialize<ContactsRoot>("{}", SharedJsonOptions.SourceGenOptions)!;

        // Assert
        deserialized.Contacts.ShouldBeEmpty();
        deserialized.ShouldBe(created);
        deserialized.GetHashCode().ShouldBe(created.GetHashCode());
    }

    [TestMethod]
    public void DeserializeEmptyObject_ImmutableArrayProperty_EqualsANewInstance()
    {
        // Arrange
        Bill created = new();

        // Act
        Bill deserialized = JsonSerializer.Deserialize<Bill>("{}", SharedJsonOptions.SourceGenOptions)!;

        // Assert
        deserialized.BillItems.IsDefault.ShouldBeFalse();
        deserialized.BillItems.ShouldBeEmpty();
        deserialized.ShouldBe(created);
    }

    [TestMethod]
    public void With_CollectionSetToNullOrDefault_ReadsAsEmpty()
    {
        // Arrange
        BankAccountsRoot accounts = new() { BankAccounts = [new BankAccount { Name = "Current" }] };
        Bill bill = new() { BillItems = [new BillItem { Description = "Item" }] };

        // Act
        BankAccountsRoot clearedAccounts = accounts with { BankAccounts = null! };
        Bill clearedBill = bill with { BillItems = default };

        // Assert
        clearedAccounts.BankAccounts.ShouldNotBeNull();
        clearedAccounts.BankAccounts.ShouldBeEmpty();
        clearedBill.BillItems.IsDefault.ShouldBeFalse();
        clearedBill.BillItems.ShouldBeEmpty();
        clearedBill.ShouldBe(new Bill());
    }

    [TestMethod]
    public void With_NoChange_KeepsTheSameCollectionAndIsEqual()
    {
        // Arrange
        BankAccountsRoot accounts = new() { BankAccounts = [new BankAccount { Name = "Current" }] };
        Bill bill = new() { BillItems = [new BillItem { Description = "Item" }] };

        // Act
        BankAccountsRoot copiedAccounts = accounts with { };
        Bill copiedBill = bill with { };

        // Assert
        copiedAccounts.BankAccounts.ShouldBeSameAs(accounts.BankAccounts);
        copiedAccounts.ShouldBe(accounts);
        copiedBill.BillItems.ShouldBe(bill.BillItems);
        copiedBill.ShouldBe(bill);
    }

    private static JsonSerializerOptions OptionsNamed(string name) => name switch
    {
        SourceGen => SharedJsonOptions.SourceGenOptions,
        Reflection => SharedJsonOptions.Instance,
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, "Unknown options."),
    };

    /// <summary>
    /// Copies options, with every property's <see cref="JsonPropertyInfo.IsRequired"/> cleared. The copy
    /// keeps the original resolver, so the source-generated metadata, and how it builds objects, is unchanged.
    /// </summary>
    private static JsonSerializerOptions WithoutRequiredProperties(JsonSerializerOptions options)
    {
        IJsonTypeInfoResolver resolver = options.TypeInfoResolver ?? new DefaultJsonTypeInfoResolver();
        return new JsonSerializerOptions(options)
        {
            TypeInfoResolver = resolver.WithAddedModifier(static typeInfo =>
            {
                foreach (JsonPropertyInfo property in typeInfo.Properties)
                {
                    property.IsRequired = false;
                }
            }),
        };
    }

    /// <summary>
    /// Gets every type named by a <see cref="JsonSerializableAttribute"/> on <see cref="FreeAgentJsonContext"/>.
    /// </summary>
    private static List<Type> RegisteredTypes() =>
        [.. typeof(FreeAgentJsonContext)
            .GetCustomAttributesData()
            .Where(a => a.AttributeType == typeof(JsonSerializableAttribute))
            .Select(a => (Type)a.ConstructorArguments[0].Value!)
            .Distinct()
            .OrderBy(t => t.FullName)];

    private static IEnumerable<string> FindEmptyCollectionViolations(object value)
    {
        Type type = value.GetType();
        foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            // A required property's key cannot be absent: the serializer rejects JSON without it. It is
            // only absent here because the test made it optional.
            if (!property.CanRead
                || property.GetIndexParameters().Length > 0
                || property.IsDefined(typeof(System.Runtime.CompilerServices.RequiredMemberAttribute)))
            {
                continue;
            }

            Type propertyType = property.PropertyType;
            if (propertyType.IsGenericType && propertyType.GetGenericTypeDefinition() == typeof(ImmutableArray<>))
            {
                object? array = property.GetValue(value);
                bool isDefault = (bool)propertyType.GetProperty(nameof(ImmutableArray<int>.IsDefault))!.GetValue(array)!;
                if (isDefault)
                {
                    yield return $"{type.Name}.{property.Name} is a default ImmutableArray";
                }

                continue;
            }

            if (propertyType == typeof(string)
                || !typeof(IEnumerable).IsAssignableFrom(propertyType)
                || Nullability.Create(property).ReadState != NullabilityState.NotNull)
            {
                continue;
            }

            if (property.GetValue(value) is null)
            {
                yield return $"{type.Name}.{property.Name} is null but is declared non-nullable";
            }
        }
    }
}
