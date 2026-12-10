using System.Text.Json;
using SATAxis.Application.Agile;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Tests;

public sealed class ExactAssignmentInstantContractTests
{
    [Theory]
    [InlineData("2026-10-02")]
    [InlineData("2026-10-02T14:13:12")]
    [InlineData("2026-02-30T14:13:12Z")]
    public void ClosureRejectsCivilDatesAndMissingOffsets(string value)
    {
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<ClosePersonOrganizationalAssignmentRequest>(
            JsonSerializer.Serialize(new { EffectiveAt = value })));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<SavePersonAgileRoleAssignmentRequest>(
            JsonSerializer.Serialize(new { ValidFrom = value })));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<CancelOrganizationalPlanRequest>(
            JsonSerializer.Serialize(new { RowVersion = "version", Reason = "Vuelta", EffectiveAt = value })));
    }

    [Theory]
    [InlineData("2026-10-02T14:13:12-03:00")]
    [InlineData("2026-10-02T17:13:12Z")]
    public void SameInstantWithDifferentOffsetsRemainsExact(string value)
    {
        var request = JsonSerializer.Deserialize<ClosePersonOrganizationalAssignmentRequest>(JsonSerializer.Serialize(new { EffectiveAt = value }))!;
        Assert.Equal(new DateTimeOffset(2026, 10, 2, 17, 13, 12, TimeSpan.Zero), request.EffectiveAt);
        var assignment = JsonSerializer.Deserialize<SavePersonAgileRoleAssignmentRequest>(JsonSerializer.Serialize(new { ValidFrom = value, ValidTo = (string?)null }))!;
        Assert.Equal(request.EffectiveAt, assignment.ValidFrom);
        Assert.Null(assignment.ValidTo);
        var returning = JsonSerializer.Deserialize<CancelOrganizationalPlanRequest>(
            JsonSerializer.Serialize(new { RowVersion = "version", Reason = "Vuelta", EffectiveAt = value }))!;
        Assert.Equal(request.EffectiveAt, returning.EffectiveAt);
    }
}
