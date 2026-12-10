using System.Text.Json;
using SATAxis.Application.Common;

namespace SATAxis.Application.Tests;

public sealed class PartialUpdateTemporalComparisonTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly DateTimeOffset Instant = DateTimeOffset.Parse("2026-10-24T20:55:56.6270817+00:00");

    [Theory]
    [InlineData(-3), InlineData(0), InlineData(5.5), InlineData(14)]
    public void EquivalentOffsetsDoNotChangeNullableOrNestedInstants(double hours)
    {
        var before = Input(Instant);
        var after = Input(Instant.ToOffset(TimeSpan.FromHours(hours)));
        var intent = PartialUpdateContract<TemporalPut>.Describe(before, after, Json, ["at", "periods"]);
        Assert.Empty(intent.ChangedProperties);
        Assert.Equal(new[] { "at", "periods" }, intent.RequestedProperties);
    }

    [Fact]
    public void TheSameClockInAnotherOffsetChangesTheActualInstant()
    {
        var before = Input(Instant);
        var after = Input(Instant);
        after.At = new DateTimeOffset(Instant.DateTime, TimeSpan.FromHours(-3));
        Assert.Equal(new[] { "at" }, PartialUpdateContract<TemporalPut>.Describe(before, after, Json).ChangedProperties);
    }

    [Fact]
    public void SubMillisecondChangesAndNestedPeriodChangesRemainEffective()
    {
        var before = Input(Instant);
        var after = Input(Instant.AddTicks(1));
        Assert.Equal(new[] { "at", "periods" }, PartialUpdateContract<TemporalPut>.Describe(before, after, Json).ChangedProperties);
    }

    [Fact]
    public void NullAndAnActualInstantRemainDifferent()
    {
        var before = Input(Instant); before.At = null;
        var after = Input(Instant);
        Assert.Equal(new[] { "at" }, PartialUpdateContract<TemporalPut>.Describe(before, after, Json).ChangedProperties);
        after.At = null;
        Assert.Empty(PartialUpdateContract<TemporalPut>.Describe(before, after, Json).ChangedProperties);
    }

    [Fact]
    public void DateLikeTextIsComparedLiterally()
    {
        var before = Input(Instant); before.Label = Instant.ToString("o");
        var after = Input(Instant.ToOffset(TimeSpan.FromHours(-3))); after.Label = after.At!.Value.ToString("o");
        Assert.Equal(new[] { "label" }, PartialUpdateContract<TemporalPut>.Describe(before, after, Json).ChangedProperties);
    }

    [Fact]
    public void ComparisonDoesNotChangeTheSharedSerializationOfDates()
    {
        var value = Input(Instant.ToOffset(TimeSpan.FromHours(-3)));
        var serialized = JsonSerializer.Serialize(value, Json);
        PartialUpdateContract<TemporalPut>.Describe(Input(Instant), value, Json);
        Assert.Equal(serialized, JsonSerializer.Serialize(value, Json));
        Assert.Contains("-03:00", serialized);
        Assert.Empty(Json.Converters);
    }

    private static TemporalPut Input(DateTimeOffset value) => new() { At = value, Periods = [new(value)], Label = "Sin cambios", RowVersion = [1] };
    private sealed class TemporalPut : PutRequest
    {
        public DateTimeOffset? At { get; set; }
        public IReadOnlyList<Period> Periods { get; set; } = [];
        public string Label { get; set; } = "";
    }
    private sealed record Period(DateTimeOffset From);
}
