using SATAxis.Application.Operations;
using System.ComponentModel.DataAnnotations;

namespace SATAxis.Application.Tests;

public sealed class RecipientRetentionPolicyTests
{
    [Theory]
    [InlineData("Inherit", "Retire", "Retire")]
    [InlineData("Inherit", "Keep", "Keep")]
    [InlineData("Keep", "Retire", "Keep")]
    [InlineData("Retire", "Keep", "Retire")]
    public void ConnectorChoiceOverridesOnlyWhenExplicit(string selected, string general, string effective)
    {
        var result = AccountRecipientRetentionPolicy.Resolve(selected, new(general, "version"));
        Assert.Equal(effective, result.EffectiveMode);
        Assert.Equal(selected == "Inherit" ? "General" : "Connector", result.Source);
        Assert.Equal(effective == "Retire", result.CanRetire);
    }

    [Theory]
    [InlineData("{}", "Inherit")]
    [InlineData("{\"recipientRetentionMode\":\"Keep\"}", "Keep")]
    [InlineData("{\"recipientRetentionMode\":\"Retire\"}", "Retire")]
    [InlineData("{\"recipientRetentionMode\":null}", "")]
    [InlineData("{\"recipientRetentionMode\":true}", "")]
    [InlineData("invalid", "")]
    [InlineData("[]", "")]
    [InlineData("null", "")]
    public void MissingInitialConfigurationInheritsButInvalidDataDoesNotAuthorizeClosure(string json, string mode)
    {
        var configured = AccountRecipientRetentionPolicy.ReadConnectorMode(json);
        Assert.Equal(mode, configured);
        var policy = AccountRecipientRetentionPolicy.Resolve(configured, new("Retire", "initial"));
        Assert.Equal(mode == "Inherit" || mode == "Retire", policy.CanRetire);
    }

    [Fact]
    public void InvalidGeneralRulePreventsAutomaticRetirementWithoutOverridingAnExplicitConnector()
    {
        Assert.False(AccountRecipientRetentionPolicy.Resolve("Inherit", new("unknown", "v")).CanRetire);
        Assert.True(AccountRecipientRetentionPolicy.Resolve("Retire", new("unknown", "v")).CanRetire);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("unknown")]
    public void InvalidEditableModeFailsValidation(string? mode)
    {
        var request = new PutConnectorConfigurationRequest { RecipientRetentionMode = mode! };
        Assert.False(Validator.TryValidateObject(request, new(request), [], true));
    }
}
