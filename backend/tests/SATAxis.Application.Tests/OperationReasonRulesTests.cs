using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using SATAxis.Application.Operations;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class OperationReasonRulesTests
{
    [Theory]
    [InlineData("{}", null)]
    [InlineData("{\"operationReason\":null}", null)]
    [InlineData("{\"OperationReason\":\"Cambio humano\"}", "Cambio humano")]
    public void ReadsReasonMetadataWithoutTreatingOtherFieldsAsReason(string json, string? expected)
    {
        using var payload = JsonDocument.Parse(json);
        Assert.Equal(expected, OperationReasonRules.ReadMetadata(payload.RootElement));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("{\"operationReason\":42}")]
    [InlineData("{\"operationReason\":\"Uno\",\"OperationReason\":\"Dos\"}")]
    public void RejectsInvalidOrDuplicatedReasonMetadata(string json)
    {
        using var payload = JsonDocument.Parse(json);
        Assert.Throws<ValidationException>(() => OperationReasonRules.ReadMetadata(payload.RootElement));
    }

    [Theory]
    [InlineData(OperationReasonMode.Hidden, ActionOperationReasonMode.Inherit, OperationReasonMode.Hidden)]
    [InlineData(OperationReasonMode.Optional, ActionOperationReasonMode.Inherit, OperationReasonMode.Optional)]
    [InlineData(OperationReasonMode.Required, ActionOperationReasonMode.Inherit, OperationReasonMode.Required)]
    [InlineData(OperationReasonMode.Required, ActionOperationReasonMode.Hidden, OperationReasonMode.Hidden)]
    [InlineData(OperationReasonMode.Hidden, ActionOperationReasonMode.Hidden, OperationReasonMode.Hidden)]
    [InlineData(OperationReasonMode.Optional, ActionOperationReasonMode.Hidden, OperationReasonMode.Hidden)]
    [InlineData(OperationReasonMode.Hidden, ActionOperationReasonMode.Optional, OperationReasonMode.Optional)]
    [InlineData(OperationReasonMode.Optional, ActionOperationReasonMode.Optional, OperationReasonMode.Optional)]
    [InlineData(OperationReasonMode.Required, ActionOperationReasonMode.Optional, OperationReasonMode.Optional)]
    [InlineData(OperationReasonMode.Hidden, ActionOperationReasonMode.Required, OperationReasonMode.Required)]
    [InlineData(OperationReasonMode.Optional, ActionOperationReasonMode.Required, OperationReasonMode.Required)]
    [InlineData(OperationReasonMode.Required, ActionOperationReasonMode.Required, OperationReasonMode.Required)]
    public void ResolvesBaseAndPreservesItWhenApprovalForcesReason(OperationReasonMode general,
        ActionOperationReasonMode action, OperationReasonMode expected)
    {
        var normal = OperationReasonRules.Resolve(general, action, false, false);
        Assert.Equal(expected, normal.BaseMode);
        Assert.Equal(expected, normal.EffectiveMode);
        var approval = OperationReasonRules.Resolve(general, action, true, false);
        Assert.Equal(expected, approval.BaseMode);
        Assert.Equal(OperationReasonMode.Required, approval.EffectiveMode);
        Assert.True(approval.RequiredByApproval);
        Assert.Equal(OperationReasonMode.Required, OperationReasonRules.Resolve(general, action, false, true).EffectiveMode);
    }

    [Fact]
    public void ValidatesLengthAndWhitespaceWithoutLosingHiddenInput()
    {
        Assert.Null(OperationReasonRules.NormalizeAndValidate("   ", OperationReasonMode.Optional));
        Assert.Throws<ValidationException>(() => OperationReasonRules.NormalizeAndValidate("   ", OperationReasonMode.Required));
        Assert.Equal("razón", OperationReasonRules.NormalizeAndValidate(" razón ", OperationReasonMode.Hidden));
        Assert.Equal(4000, OperationReasonRules.NormalizeAndValidate(new string('x', 4000), OperationReasonMode.Required)!.Length);
        Assert.Throws<ValidationException>(() => OperationReasonRules.NormalizeAndValidate(new string('x', 4001), OperationReasonMode.Optional));
    }

    [Fact]
    public void ASharedSaveUsesTheMostDemandingIntention()
    {
        var hidden = OperationReasonRules.Resolve(OperationReasonMode.Hidden, ActionOperationReasonMode.Inherit, false, false);
        var optional = OperationReasonRules.Resolve(OperationReasonMode.Optional, ActionOperationReasonMode.Inherit, false, false);
        var required = OperationReasonRules.Resolve(OperationReasonMode.Optional, ActionOperationReasonMode.Inherit, true, false);
        Assert.Equal(OperationReasonMode.Optional, OperationReasonRules.MostDemanding([hidden, optional]));
        Assert.Equal(OperationReasonMode.Required, OperationReasonRules.MostDemanding([hidden, optional, required]));
        Assert.Throws<ArgumentException>(() => OperationReasonRules.MostDemanding([]));
    }

    [Fact]
    public void MissingGeneralConfigurationDefaultsToOptionalAndInvalidValuesFailClosed()
    {
        Assert.Equal(OperationReasonMode.Optional, OperationReasonRules.ParseGeneralMode(null));
        Assert.Equal(OperationReasonMode.Required, OperationReasonRules.ParseGeneralMode("required"));
        Assert.Throws<InvalidOperationException>(() => OperationReasonRules.ParseGeneralMode("1"));
        Assert.Throws<InvalidOperationException>(() => OperationReasonRules.ParseGeneralMode("desconocido"));
    }
}
