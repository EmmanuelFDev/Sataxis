using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class DirectModelChangeRoutingTests
{
    private static readonly Dictionary<string, string> Definitions = new()
    {
        ["CostCenter"] = "Activate Create Deactivate Delete UpdateAttributes",
        ["ReportDefinition"] = "Activate Create Deactivate Delete UpdateAttributes",
        ["Company"] = "UpdateAttributes",
        ["CertificationCampaign"] = "Create Delete UpdateAttributes",
        ["TechnicalPlatform"] = "Activate Create Deactivate Delete UpdateAttributes",
        ["ActionGovernancePolicy"] = "Activate Create Deactivate Delete UpdateAttributes",
        ["SysGroup"] = "Activate Create Deactivate Delete UpdateAttributes UpdateSystemRoles UpdateSystemAssignments",
        ["MatrixGroup"] = "Create Delete UpdateAttributes",
        ["SecurityMatrix"] = "Create Delete UpdateAttributes",
        ["MatrixTemplate"] = "Create Delete UpdateAttributes",
        ["BusinessProcess"] = "Activate Create Deactivate Delete UpdateAttributes",
        ["ScheduledJob"] = "Activate Create Deactivate Delete UpdateAttributes",
        ["SoDRule"] = "Activate Create Deactivate Delete UpdateAttributes",
        ["SysRole"] = "Activate Create Deactivate Delete UpdateAttributes UpdateSystemPermissions UpdateSystemAssignments UpdateSystemGroups",
        ["OrganizationUnitType"] = "Activate Create Deactivate Delete UpdateAttributes",
        ["SysUser"] = "Activate Create Deactivate Delete UpdateAttributes UpdateSystemAssignments",
    };

    [Fact]
    public void OnlyKnownProducerVariantsAndExplicitActionsAreLocal()
    {
        var matched = 0;
        foreach (var entry in ModelBusinessActionCatalog.All)
        {
            var entity = entry.EntityType;
            var op = entry.OperationType;
            var expected = Definitions.TryGetValue(entity, out var names) && names.Split(' ').Contains(op);
            var formal = entity is "CostCenter" or "Company" or "OrganizationUnitType" or "BusinessProcess";
            var security = entity is "SysRole" or "SysGroup";
            var variant = entity == "TechnicalPlatform" ? (op == "Delete" ? "TechnicalPlatformDeletion" : "TechnicalPlatformModel")
                : entity == "CertificationCampaign" && op != "Delete" ? "CampaignDraft"
                : entity == "ActionGovernancePolicy" ? "CatalogDefinition"
                : op == "Delete" ? (security || entity is "SecurityMatrix" or "CertificationCampaign" ? null : "CatalogDeletion")
                : formal ? null : security ? "SecurityDefinition" : "CatalogDefinition";
            var input = new PrepareEntityAccessChangeTaskRequest(entity, 1, entity == "TechnicalPlatform"
                ? ExecutionQueueTypes.TechnicalCatalogLifecycle : formal ?
                ExecutionQueueTypes.FormalOrganizationLifecycle : ExecutionQueueTypes.OperationalCatalogLifecycle,
                op, "Definición", null, "{}", "{}", [], OperationVariant: variant);

            Assert.True(expected == LocalModelChangeCatalog.Matches(input), $"{entity}/{op}");
            if (!expected) continue;
            matched++;
            Assert.False(LocalModelChangeCatalog.Matches(input with { OperationVariant = "Unknown" }));
            Assert.False(LocalModelChangeCatalog.Matches(input with { JobType = ExecutionQueueTypes.AccessModelReconciliation }));
            Assert.False(LocalModelChangeCatalog.Matches(input with { OperationTypes = [op, "Unknown"] }));
            Assert.False(LocalModelChangeCatalog.Matches(input with { OperationTypes = [op, op] }));
            Assert.False(LocalModelChangeCatalog.Matches(input with { DryRun = true }));
            Assert.False(LocalModelChangeCatalog.Matches(input with { Execute = false }));
            Assert.False(LocalModelChangeCatalog.Matches(input with { InternalParentExecutionQueueItemId = 11 }));
            Assert.False(LocalModelChangeCatalog.Matches(input with { ModelDependencyTaskIds = [Guid.NewGuid()] }));
            Assert.False(LocalModelChangeCatalog.Matches(input with { LinkedUserCommandJson = "{}" }));
        }
        Assert.Equal(74, matched);
        var decision = new PrepareEntityAccessChangeTaskRequest("AccessDeviation", 1, ExecutionQueueTypes.OperationalCatalogLifecycle,
            "AcceptRisk", "Resolver", null, "{}", "{}", [123], OperationVariant: "ManualBusinessAction");
        Assert.True(LocalModelChangeCatalog.Matches(decision));
        Assert.True(LocalModelChangeCatalog.Matches(decision with { OperationType = "MarkFalsePositive" }));
        Assert.False(LocalModelChangeCatalog.Matches(decision with { OperationType = "Grant" }));
        Assert.False(LocalModelChangeCatalog.Matches(decision with { OperationType = "Revoke" }));
        var operations = new PrepareEntityAccessChangeTaskRequest("Connector", 1, ExecutionQueueTypes.TechnicalCatalogLifecycle,
            "UpdateAttributes", "Operaciones", null, "{}", "{}", [], OperationVariant: "ConnectorOperationsModel");
        Assert.True(LocalModelChangeCatalog.Matches(operations));
        Assert.False(LocalModelChangeCatalog.Matches(operations with { OperationVariant = "ConnectorModel" }));
        Assert.False(LocalModelChangeCatalog.Matches(operations with { OperationTypes = ["UpdateAttributes", "Deactivate"] }));
    }

    [Fact]
    public void CompoundChangesKeepTheOriginalEntityAndValidateEveryActionBeforeResolvingAliases()
    {
        var input = new PrepareEntityAccessChangeTaskRequest("SysRole", 1, ExecutionQueueTypes.OperationalCatalogLifecycle,
            "UpdateAttributes", "Editar Rol", null, "{}", "{}", [], OperationVariant: "SecurityDefinition",
            OperationTypes: ["UpdateAttributes", "UpdateSystemGroups", "UpdateSystemPermissions"]);
        Assert.True(LocalModelChangeCatalog.Matches(input));
        Assert.False(LocalModelChangeCatalog.Matches(input with { OperationTypes = ["UpdateAttributes", "UpdateSystemRoles"] }));
        Assert.False(LocalModelChangeCatalog.Matches(input with { OperationTypes = ["UpdateAttributes", "Delete"] }));
        Assert.False(LocalModelChangeCatalog.Matches(input with { OperationTypes = ["UpdateAttributes", "Activate", "Deactivate"] }));
        Assert.False(LocalModelChangeCatalog.Matches(input with { OperationTypes = ["UpdateSystemGroups"] }));
        Assert.False(LocalModelChangeCatalog.Matches(input with { PersonIds = [123] }));
    }
}
