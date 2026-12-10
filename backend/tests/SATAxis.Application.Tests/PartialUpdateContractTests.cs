using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using SATAxis.Application.Common;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class PartialUpdateContractTests
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
    private const string Version = "AQIDBAUGBwg=";

    [Fact]
    public void OmittedFieldsArePreservedAndNullFalseAndZeroAreExplicit()
    {
        var current = Current();
        var patch = Parse("{\"optionalName\":null,\"enabled\":false,\"count\":0}");
        var result = PartialUpdateContract<ExamplePutRequest>.Apply(current, patch, Options);

        Assert.Equal("Original", result.Name);
        Assert.Null(result.OptionalName);
        Assert.False(result.Enabled);
        Assert.Equal(0, result.Count);
        Assert.Equal(new[] { "one", "two" }, result.Items);
        Assert.Equal(new[] { "optionalName", "enabled", "count" }, patch.RequestedProperties);
        Assert.Equal("Optional", current.OptionalName);
        Assert.True(current.Enabled);
        Assert.Equal(7, current.Count);
        Assert.Equal(Convert.FromBase64String(Version), result.RowVersion);
    }

    [Fact]
    public void EmptyCollectionReplacesOnlyRequestedCollection()
    {
        var result = PartialUpdateContract<ExamplePutRequest>.Apply(Current(), Parse("{\"items\":[]}"), Options);
        Assert.Empty(result.Items);
        Assert.Equal("Original", result.Name);
    }

    [Fact]
    public void NullAndEmptyCollectionBothClearAnExplicitlyRequestedCollection()
    {
        var nullPatch = Parse("{\"items\":null}");
        var emptyPatch = Parse("{\"items\":[]}");
        var clearedByNull = PartialUpdateContract<ExamplePutRequest>.Apply(Current(), nullPatch, Options);
        var clearedByEmpty = PartialUpdateContract<ExamplePutRequest>.Apply(Current(), emptyPatch, Options);
        Assert.Empty(clearedByNull.Items);
        Assert.Equal(clearedByEmpty.Items, clearedByNull.Items);
        Assert.Equal(new[] { "items" }, nullPatch.RequestedProperties);
        Assert.Equal(new[] { "items" }, emptyPatch.RequestedProperties);
        Assert.Equal(new[] { "one", "two" }, PartialUpdateContract<ExamplePutRequest>.Apply(Current(), Parse("{\"name\":\"Otro\"}"), Options).Items);
    }

    [Fact]
    public void NullClearsCollectionsInsideDictionariesWithoutRemovingOtherEntries()
    {
        var before = new DictionaryPutRequest { RowVersion = new byte[8],
            Groups = new() { ["uno"] = ["A"], ["dos"] = ["B"] } };
        var patch = JsonSerializer.Deserialize<PatchRequest<DictionaryPutRequest>>(
            "{\"rowVersion\":\"AAAAAAAAAAA=\",\"changes\":{\"groups\":{\"uno\":null}}}", Options)!;
        var after = PartialUpdateContract<DictionaryPutRequest>.Apply(before, patch, Options);
        Assert.Empty(after.Groups["uno"]);
        Assert.Equal(new[] { "B" }, after.Groups["dos"]);
        Assert.Equal(new[] { "A" }, before.Groups["uno"]);
    }

    [Fact]
    public void PublicJsonNameIsTheAuthorityAndNamesAreCanonicalized()
    {
        var patch = Parse("{\"VISIBLE\":\"Changed\"}");
        var result = PartialUpdateContract<ExamplePutRequest>.Apply(Current(), patch, Options);
        Assert.Equal("Changed", result.AliasedName);
        Assert.Equal(new[] { "visible" }, patch.RequestedProperties);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{\"unknown\":1}")]
    [InlineData("{\"internalId\":1}")]
    [InlineData("{\"calculated\":\"x\"}")]
    [InlineData("{\"rowVersion\":\"AQIDBAUGBwg=\"}")]
    [InlineData("{\"operationReason\":\"Motivo\"}")]
    [InlineData("{\"aliasedName\":\"x\"}")]
    [InlineData("{\"name\":\"a\",\"name\":\"b\"}")]
    [InlineData("{\"name\":\"a\",\"NAME\":\"b\"}")]
    [InlineData("{\"items\":[{\"name\":1,\"name\":2}]}")]
    public void InvalidOrProtectedChangesAreRejected(string changes) =>
        Assert.Throws<JsonException>(() => Parse(changes));

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"changes\":{\"name\":\"a\"}}")]
    [InlineData("{\"rowVersion\":null,\"changes\":{\"name\":\"a\"}}")]
    [InlineData("{\"rowVersion\":\"invalid\",\"changes\":{\"name\":\"a\"}}")]
    [InlineData("{\"rowVersion\":\"AQ==\",\"changes\":{\"name\":\"a\"}}")]
    [InlineData("{\"rowVersion\":\"AQIDBAUGBwg=\",\"changes\":{\"name\":\"a\"},\"fields\":[\"name\"]}")]
    [InlineData("{\"rowVersion\":\"AQIDBAUGBwg=\",\"changes\":{\"name\":\"a\"},\"CHANGES\":{\"name\":\"b\"}}")]
    [InlineData("{\"rowVersion\":\"AQIDBAUGBwg=\",\"changes\":{\"name\":\"a\"},\"operationReason\":12}")]
    [InlineData("{\"rowVersion\":\"AQIDBAUGBwg=\",\"changes\":{\"name\":\"a\"},\"operationReason\":\"a\",\"OPERATIONREASON\":\"b\"}")]
    public void InvalidEnvelopeIsRejected(string json) =>
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<PatchRequest<ExamplePutRequest>>(json, Options));

    [Fact]
    public void NullForRequiredFieldFailsResultValidation()
    {
        Assert.Throws<ValidationException>(() =>
            PartialUpdateContract<ExamplePutRequest>.Apply(Current(), Parse("{\"name\":null}"), Options));
    }

    [Theory]
    [InlineData("{\"enabled\":null}")]
    [InlineData("{\"enabled\":\"false\"}")]
    [InlineData("{\"count\":{}}")]
    [InlineData("{\"items\":\"wrong\"}")]
    public void IncorrectTypesCannotProduceDefaultValues(string changes) =>
        Assert.Throws<JsonException>(() => PartialUpdateContract<ExamplePutRequest>.Apply(Current(), Parse(changes), Options));

    [Fact]
    public void SerializerContractModifiersAreRespected()
    {
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(info =>
        {
            if (info.Type != typeof(ExamplePutRequest)) return;
            var field = info.Properties.Single(property => property.Name == "name");
            field.IsRequired = false;
            field.Set = null;
        });
        var options = new JsonSerializerOptions(Options) { TypeInfoResolver = resolver };
        Assert.DoesNotContain("name", PartialUpdateContract<ExamplePutRequest>.EditablePropertyNames(options));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<PatchRequest<ExamplePutRequest>>(
            "{\"rowVersion\":\"AQIDBAUGBwg=\",\"changes\":{\"name\":\"changed\"}}", options));
    }

    [Fact]
    public void RoundTripDoesNotExposeInternalFieldList()
    {
        var json = JsonSerializer.Serialize(Parse("{\"name\":\"changed\"}"), Options);
        Assert.DoesNotContain("requestedProperties", json);
        Assert.Equal("changed", Parse(JsonDocument.Parse(json).RootElement.GetProperty("changes").GetRawText())
            .Changes.GetProperty("name").GetString());
    }

    [Fact]
    public void OperationReasonTravelsOutsideChangesAndDoesNotBecomeAnIntent()
    {
        var reason = new string('x', 4000);
        var json = JsonSerializer.Serialize(new { rowVersion = Version, operationReason = reason, changes = new { name = "Nuevo" } }, Options);
        var patch = JsonSerializer.Deserialize<PatchRequest<ExamplePutRequest>>(json, Options)!;
        var before = Current();
        var after = PartialUpdateContract<ExamplePutRequest>.Apply(before, patch, Options);
        var intent = PartialUpdateContract<ExamplePutRequest>.Describe(before, after, Options);
        Assert.Equal(reason, after.OperationReason);
        Assert.Equal(new[] { "name" }, intent.RequestedProperties);
        Assert.Equal(new[] { "name" }, intent.ChangedProperties);
        Assert.Equal(reason, JsonDocument.Parse(JsonSerializer.Serialize(patch, Options)).RootElement.GetProperty("operationReason").GetString());
        Assert.DoesNotContain("operationReason", PartialUpdateContract<ExamplePutRequest>.EditablePropertyNames(Options));
        var tooLong = JsonSerializer.Serialize(new { rowVersion = Version, operationReason = reason + "x", changes = new { name = "Nuevo" } }, Options);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<PatchRequest<ExamplePutRequest>>(tooLong, Options));
    }

    private static PatchRequest<ExamplePutRequest> Parse(string changes) =>
        JsonSerializer.Deserialize<PatchRequest<ExamplePutRequest>>(
            "{\"rowVersion\":\"" + Version + "\",\"changes\":" + changes + "}", Options)!;

    [Fact]
    public void IntentSeparatesRequestedFieldsFromEffectiveChangesAndKeepsPublicNames()
    {
        var before = Current();
        var after = PartialUpdateContract<ExamplePutRequest>.Apply(before,
            Parse("{\"NAME\":\"Original\",\"visible\":\"Changed\"}"), Options);
        var intent = PartialUpdateContract<ExamplePutRequest>.Describe(before, after, Options);
        Assert.Equal(new[] { "name", "visible" }, intent.RequestedProperties);
        Assert.Equal(new[] { "visible" }, intent.ChangedProperties);
        Assert.DoesNotContain("requestedProperties", JsonSerializer.Serialize(after, Options));
        Assert.DoesNotContain("Changed", JsonSerializer.Serialize(intent, Options));
    }

    [Fact]
    public void FullReplacementIntentIncludesOnlyPublicWritableFields()
    {
        var intent = PartialUpdateContract<ExamplePutRequest>.Describe(Current(), Current(), Options);
        Assert.Equal(intent.RequestedProperties, PartialUpdateContract<ExamplePutRequest>.EditablePropertyNames(Options));
        Assert.Contains("visible", intent.RequestedProperties);
        Assert.DoesNotContain("rowVersion", intent.RequestedProperties);
        Assert.DoesNotContain("internalId", intent.RequestedProperties);
        Assert.DoesNotContain("requestedProperties", intent.RequestedProperties);
        Assert.DoesNotContain("calculated", intent.RequestedProperties);
        Assert.Empty(intent.ChangedProperties);
    }

    private static ExamplePutRequest Current() => new()
    {
        Name = "Original", OptionalName = "Optional", Enabled = true, Count = 7,
        Items = ["one", "two"], AliasedName = "Alias", RowVersion = new byte[8]
    };

    public sealed class ExamplePutRequest : PutRequest
    {
        [JsonRequired, Required]
        public string Name { get; init; } = "";
        [JsonRequired]
        public string? OptionalName { get; init; }
        [JsonRequired]
        public bool Enabled { get; init; }
        [JsonRequired]
        public int Count { get; init; }
        [JsonRequired]
        public string[] Items { get; init; } = [];
        [JsonPropertyName("visible"), JsonRequired]
        public string AliasedName { get; init; } = "";
        [JsonIgnore]
        public long InternalId { get; init; }
        public string Calculated => "read only";
    }

    public sealed class DictionaryPutRequest : PutRequest
    {
        [JsonRequired] public Dictionary<string, string[]> Groups { get; init; } = new();
    }
}
