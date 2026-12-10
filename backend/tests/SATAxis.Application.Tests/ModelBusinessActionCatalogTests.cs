using System.Text.Json;
using SATAxis.Application.Operations;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class ModelBusinessActionCatalogTests
{
    [Theory]
    [InlineData("Squad")]
    [InlineData("Tribe")]
    [InlineData("Chapter")]
    [InlineData("Guild")]
    public void EquivalentAssignmentEntriesHaveOneAuthority(string structure)
    {
        var scopes = ModelBusinessActionCatalog.DistinctScopes([
            new("Person", "AssignAgileRoleIn" + structure),
            new("Agile" + structure, "AssignIdentity"),
            new("AgileRole", "AssignAgileRoleIn" + structure)]);

        Assert.Equal(new ModelChangePolicyScope("Person", "AssignAgileRoleIn" + structure), Assert.Single(scopes));
    }

    [Fact]
    public void ConfigurationCompositionIsSharedAcrossAllStructures()
    {
        var scopes = ModelBusinessActionCatalog.DistinctScopes(
            new[] { "AgileRole", "AgileSquad", "AgileTribe", "AgileChapter", "AgileGuild" }
                .Select(entity => new ModelChangePolicyScope(entity, "ChangeTechnicalComposition")));

        Assert.Equal(new ModelChangePolicyScope("AgileRole", "ChangeTechnicalComposition"), Assert.Single(scopes));
    }

    [Fact]
    public void DifferentIntentionsAndStructureTypesKeepIndependentAuthorities()
    {
        var scopes = ModelBusinessActionCatalog.DistinctScopes([
            new("AgileSquad", "AssignIdentity"), new("AgileChapter", "AssignIdentity"),
            new("AgileSquad", "RemoveIdentityAssignment"), new("AgileSquad", "ExtendAgileAssignment")]);

        Assert.Equal(4, scopes.Count);
    }

    [Fact]
    public void PublicCatalogDoesNotExposeStorageRelationshipsOrInventInverseWrites()
    {
        Assert.Equal(34, ModelBusinessActionCatalog.All.Select(x => x.EntityType).Distinct().Count());
        Assert.DoesNotContain(ModelBusinessActionCatalog.All, x => x.EntityType is
            "PositionLaborRole" or "OrganizationUnitPosition" or "OrganizationUnitPositionLaborRole" or
            "PersonOrganizationalAssignment" or "PersonAdditionalLaborRoleAssignment" or
            "PersonAgileRoleAssignment" or "AgileStructureRoleConfiguration" or
            "BusinessApplicationConnector" or "AccountTechnicalConnection");
        Assert.Null(ModelBusinessActionCatalog.Find("OrganizationUnit", "AssignIdentity"));
        Assert.NotNull(ModelBusinessActionCatalog.Find("Person", "AssignOrganizationalPosition"));
        Assert.Equal(209, ModelBusinessActionCatalog.All.Select(x => x.PolicyKey).Distinct().Count());
    }

    [Fact]
    public void EveryAliasResolvesToAPublicCanonicalAction()
    {
        foreach (var action in ModelBusinessActionCatalog.All)
        {
            var canonical = ModelBusinessActionCatalog.CanonicalScope(action.EntityType, action.OperationType);
            Assert.Equal(canonical, ModelBusinessActionCatalog.CanonicalScope(canonical.EntityType, canonical.OperationType));
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("[]")]
    public void HistoricalInvalidPayloadDoesNotBreakTaskPresentation(string payload)
    {
        Assert.Equal("Crear Posición", AccessTaskOperationLabels.ModelFromPayload("AccessModelReconciliation", "Create", "Position", payload));
    }

    [Fact]
    public void TaskPresentationUsesTheFrozenBusinessAction()
    {
        var payload = JsonSerializer.Serialize(new { businessPolicyScopes = new[] { new ModelChangePolicyScope("Person", "RemoveAgileAssignmentInSquad") } });
        var label = AccessTaskOperationLabels.ModelFromPayload("AgilePersonLifecycle", "UpdateAttributes", "PersonAgileRoleAssignment", payload);
        Assert.Contains("Retirar asignación", label);
        Assert.Contains("Squad", label);
        Assert.DoesNotContain("Actualizar", label);
    }

    [Fact]
    public void ApplicationConnectorReplacementKeepsBothCommandsButOnePolicyAuthority()
    {
        using var payload = JsonDocument.Parse(JsonSerializer.Serialize(new
        {
            entityType = "BusinessApplicationConnector", operationTypes = new[] { "AssignRelation", "Delete" },
            policyScopes = new[] { new ModelChangePolicyScope("BusinessApplicationConnector", "AssignRelation"),
                new ModelChangePolicyScope("BusinessApplicationConnector", "Delete") },
            businessPolicyScopes = new[] { new ModelChangePolicyScope("BusinessApplication", "UpdateConnectors") },
            approvalRequirements = new[] { new ModelChangeApprovalRequirement("UpdateConnectors", null, "Predeterminada", null,
                "Governed", 0, false, [], "BusinessApplication") }
        }));
        Assert.Equal("BusinessApplication/UpdateConnectors", Assert.Single(ModelChangeApprovalRequirements.Read(payload.RootElement)).FlowKey);
    }

    [Fact]
    public void AProposalCannotReplaceItsBusinessAuthorityWithADifferentAction()
    {
        using var payload = JsonDocument.Parse(JsonSerializer.Serialize(new
        {
            entityType = "PositionLaborRole", operationTypes = new[] { "Create" },
            businessPolicyScopes = new[] { new ModelChangePolicyScope("Position", "Create") },
            approvalRequirements = new[] { new ModelChangeApprovalRequirement("Create", null, "Alta", null,
                "Governed", 0, false, [], "Position") }
        }));
        Assert.Throws<InvalidOperationException>(() => ModelChangeApprovalRequirements.Read(payload.RootElement));
    }

    [Fact]
    public void RepointingARoleRelationshipRequiresRemoveAndAddAndContextualAnchorDoesNotAddAnotherPolicy()
    {
        using var payload = JsonDocument.Parse(JsonSerializer.Serialize(new
        {
            beforeJson = JsonSerializer.Serialize(new { PositionId = 1, LaborRoleId = 2, Status = "Active" }),
            afterJson = JsonSerializer.Serialize(new { PositionId = 1, LaborRoleId = 3, Status = "Active" })
        }));
        var scopes = ModelBusinessActionScopes.Resolve([new("PositionLaborRole", "UpdateAttributes")], payload.RootElement);
        Assert.Equal(new[] { "Position/AddLaborRole", "Position/RemoveLaborRole" }, scopes.Select(x => x.Key).Order());
        var contextual = ModelBusinessActionScopes.Resolve([
            new("OrganizationUnitPosition", "UpdateAttributes"), new("OrganizationUnitPositionLaborRole", "Create"),
            new("OrganizationUnitPositionLaborRole", "Delete")], payload.RootElement);
        Assert.Equal(2, contextual.Count);
        Assert.All(contextual, x => Assert.Equal("OrganizationUnit", x.EntityType));
    }
}
