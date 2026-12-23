// <copyright file="CapitalAssetReferenceJsonConverter.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using Endjin.FreeAgent.Domain;

using System.Text.Json;

namespace Endjin.FreeAgent.Converters;

/// <summary>
/// Converts <see cref="CapitalAssetReference"/> to and from JSON, which is either the URL of the capital asset or an
/// object that contains its depreciation profile.
/// </summary>
public class CapitalAssetReferenceJsonConverter : JsonConverter<CapitalAssetReference>
{
    /// <inheritdoc/>
    public override CapitalAssetReference? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            return new CapitalAssetReference { Url = JsonSerializer.Deserialize<Uri>(ref reader, options) };
        }

        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonException($"Expected the URL of a capital asset or an object, but got {reader.TokenType}.");
        }

        using JsonDocument document = JsonDocument.ParseValue(ref reader);
        JsonElement root = document.RootElement;

        return new CapitalAssetReference
        {
            Url = root.TryGetProperty("url", out JsonElement url) ? url.Deserialize<Uri>(options) : null,
            DepreciationProfile = root.TryGetProperty("depreciation_profile", out JsonElement profile) ? profile.Deserialize<CapitalAssetDepreciationSettings>(options) : null,
        };
    }

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, CapitalAssetReference value, JsonSerializerOptions options)
    {
        if (value.DepreciationProfile is null)
        {
            JsonSerializer.Serialize(writer, value.Url, options);
            return;
        }

        writer.WriteStartObject();
        writer.WritePropertyName("depreciation_profile");
        JsonSerializer.Serialize(writer, value.DepreciationProfile, options);
        writer.WriteEndObject();
    }
}
