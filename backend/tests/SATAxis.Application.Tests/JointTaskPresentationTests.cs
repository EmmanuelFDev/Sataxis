using System.Text.Json;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed class JointTaskPresentationTests
{
    private static readonly string Payload = JsonSerializer.Serialize(new
    {
        operationTypes = new[] { "Deactivate", "UpdateAttributes" },
        businessPolicyScopes = new[] { new ModelChangePolicyScope("Person", "Deactivate"), new ModelChangePolicyScope("Person", "UpdateAttributes") }
    });

    [Fact]
    public void WholeTaskUsesBothFrozenActionsWhileEachWorkflowKeepsItsOwnLabel()
    {
        Assert.Equal("Desactivar Persona y actualizar Persona", Label(Payload));
        Assert.Equal("Desactivación y edición", Compact(Payload));
        Assert.Equal("Desactivar Persona", AccessTaskOperationLabels.Model("AgilePersonLifecycle", "Deactivate", "Person"));
        Assert.Equal("Actualizar Persona", AccessTaskOperationLabels.Model("AgilePersonLifecycle", "UpdateAttributes", "Person"));
    }

    [Fact]
    public void OlderTaskWithoutFrozenBusinessScopesStillUsesItsDeclaredOperations()
    {
        var payload = "{\"operationTypes\":[\"Deactivate\",\"UpdateAttributes\"]}";
        Assert.Equal(Label(Payload), Label(payload)); Assert.Equal(Compact(Payload), Compact(payload));
    }

    [Fact]
    public void RepeatedScopesDoNotBecomeRepeatedOperationsOrExtraTasks()
    {
        var payload = JsonSerializer.Serialize(new { businessPolicyScopes = new[] {
            new ModelChangePolicyScope("Person", "Deactivate"), new ModelChangePolicyScope("Person", "UpdateAttributes"),
            new ModelChangePolicyScope("Person", "Deactivate") } });
        Assert.Equal(Label(Payload), Label(payload)); Assert.Equal(Compact(Payload), Compact(payload));
    }

    [Fact]
    public void ThreeOperationsAreJoinedWithoutDroppingTheMiddleOne()
    {
        var payload = "{\"operationTypes\":[\"UpdateAttributes\",\"ChangeTechnicalComposition\",\"Deactivate\"]}";
        Assert.Equal("Edición, composición y desactivación", AccessTaskOperationLabels.CompoundActionFromPayload(
            "LaborRoleModelApplication", "UpdateAttributes", "LaborRole", payload));
    }

    [Fact]
    public void DifferentEntitiesWithTheSameOperationRemainDistinguishable()
    {
        var payload = JsonSerializer.Serialize(new { businessPolicyScopes = new[] {
            new ModelChangePolicyScope("Person", "Create"), new ModelChangePolicyScope("Account", "Create") } });
        Assert.Equal("Crear Persona y crear Cuenta", Label(payload));
        Assert.Equal("Crear Persona y crear Cuenta", Compact(payload));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("{\"action\":\"Mensaje de progreso que no es una operación\"}")]
    public void SingleAndHistoricalInvalidPayloadsKeepTheExistingPresentation(string payload)
    {
        Assert.Equal("Desactivar Persona", Label(payload)); Assert.Null(Compact(payload));
    }

    [Fact]
    public void SummaryAndModelTaskSerializationPreserveOneIdentityAndBothActions()
    {
        var task = new ExecutionQueueItem { EntityType = nameof(Person), EntityId = 1, JobType = "AgilePersonLifecycle",
            OperationType = "Deactivate", Status = "Paused", PayloadJson = Payload };
        var summary = GovernedOperationSummaryFactory.Create(task, Guid.NewGuid(), null, null, new(0, 0, 0, 0, 0));
        Assert.Equal(task.PublicId, summary.TaskId);
        Assert.Equal("Desactivación y edición", summary.ActionLabel);
        Assert.Contains("Desactivación y edición", summary.Summary);
        Assert.Contains("Desactivación y edición", GovernedOperationPresentation.Label(summary));
        var dto = new AccessChangeTaskDto(task.PublicId, task.JobType, task.OperationType, task.Status,
            task.EntityType, null, null, null, "", "", "Propuesta completa", Payload,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 0, 0, 0, "", "", "{}");
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(dto, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        Assert.Equal(task.PublicId, json.RootElement.GetProperty("id").GetGuid());
        Assert.Equal(Label(Payload), json.RootElement.GetProperty("operationLabel").GetString());
        Assert.Equal(Compact(Payload), json.RootElement.GetProperty("actionLabel").GetString());
    }

    [Fact]
    public void ModelTaskExposesEntityTitleWithoutRepeatingTheSeparateAction()
    {
        var dto = new AccessChangeTaskDto(Guid.NewGuid(), "CertificationCampaignLifecycle", "RunManually", "Completed",
            "CertificationCampaign", null, null, null, "", "", "", "{}",
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 100, 1, 1, "", "", "{}");

        Assert.Equal("Ejecución manual · Campaña de certificación", dto.OperationLabel);
        Assert.Equal("Campaña de certificación", dto.DisplayTitle);
    }

    [Fact]
    public void ModelTaskPreservesTheFunctionalTitleForStandardChanges()
    {
        var dto = new AccessChangeTaskDto(Guid.NewGuid(), "OperationalCatalogLifecycle", "UpdateAttributes", "Completed",
            "CostCenter", null, null, null, "", "", "", "{}",
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 100, 1, 1, "", "", "{}");

        Assert.Equal("Actualizar Centro de Costo", dto.OperationLabel);
        Assert.Equal("Actualizar Centro de Costo", dto.DisplayTitle);
    }

    [Fact]
    public void ModelTaskUsesOneEntityTitleForManualExecutionAndCreationBundle()
    {
        var payload = JsonSerializer.Serialize(new { businessPolicyScopes = new[] {
            new ModelChangePolicyScope("CertificationCampaign", "RunManually"),
            new ModelChangePolicyScope("CertificationCampaign", "Create") } });
        var dto = new AccessChangeTaskDto(Guid.NewGuid(), "CertificationCampaignLifecycle", "RunManually", "Completed",
            "CertificationCampaign", null, null, null, "", "", "", payload,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 100, 1, 1, "", "", "{}");

        Assert.Contains("Ejecución manual · Campaña de certificación", dto.OperationLabel);
        Assert.Equal("Campaña de certificación", dto.DisplayTitle);
        Assert.Equal("Ejecución manual y creación", dto.ActionLabel);
    }

    [Fact]
    public void WorkerListKeepsTheWholeLabelEvenWhenItsPublicPayloadIsHidden()
    {
        var item = new ExecutionQueueItemDto(1, Guid.NewGuid(), "iam-access", "AgilePersonLifecycle", "Deactivate", 1,
            "Paused", "Normal", 100, Payload, "SATAxis.AccessChange", "Person", 1, null, null, null, "",
            DateTimeOffset.UtcNow, null, null, null, "", 0, 3, null, 0, 0, 0, "", null, "", "", null,
            false, null, "", false, null, "", "{}", "") { ListResultJson = "{}" };
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(item, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        Assert.Equal("{}", json.RootElement.GetProperty("payloadJson").GetString());
        Assert.Equal(Label(Payload), json.RootElement.GetProperty("operationLabel").GetString());
    }

    [Theory]
    [InlineData("SysGroup", "UpdateSystemRoles", "Roles")]
    [InlineData("SysUser", "UpdateSystemAssignments", "Membresías")]
    [InlineData("SysRole", "UpdateSystemGroups", "Grupos")]
    [InlineData("SysRole", "UpdateSystemPermissions", "Permisos")]
    public void SystemSecuritySingleActionsStayShort(string entityType, string operationType, string expected)
    {
        Assert.Equal(expected, AccessTaskOperationLabels.CompoundActionFromPayload(
            "OperationalCatalogLifecycle", operationType, entityType, "{}"));
        Assert.Equal(expected, AccessTaskOperationLabels.CompoundActionFromPayload(
            "OperationalCatalogLifecycle", operationType, entityType, ""));
    }

    [Fact]
    public void SystemSecurityCompoundActionsAreShortInSummaryAndTaskWithoutLosingReviewScopes()
    {
        var payload = JsonSerializer.Serialize(new { businessPolicyScopes = new[] {
            new ModelChangePolicyScope("SysGroup", "UpdateSystemRoles"),
            new ModelChangePolicyScope("SysUser", "UpdateSystemAssignments") } });
        var task = new ExecutionQueueItem { EntityType = "SysGroup", JobType = "OperationalCatalogLifecycle",
            OperationType = "UpdateSystemRoles", Status = "Queued", PayloadJson = payload };
        var summary = GovernedOperationSummaryFactory.Create(task, Guid.NewGuid(), null, null, new(0, 0, 0, 0, 0));
        var dto = new AccessChangeTaskDto(task.PublicId, task.JobType, task.OperationType, task.Status,
            task.EntityType, null, null, null, "", "", "", payload,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 0, 0, 0, "", "", "{}");
        Assert.Equal("Roles y membresías", summary.ActionLabel);
        Assert.Equal(summary.ActionLabel, dto.ActionLabel);
        Assert.Contains("Modificar Roles", dto.OperationLabel);
        Assert.Contains("Usuario del Sistema", dto.OperationLabel);
        Assert.Equal(task.PublicId, summary.TaskId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("{\"operationTypes\":[\"UpdateConnectors\"]}")]
    public void SingleApplicationConnectorActionStaysShort(string payload)
    {
        Assert.Equal("Conectores", AccessTaskOperationLabels.CompoundActionFromPayload(
            "AccessModelReconciliation", "UpdateConnectors", "BusinessApplication", payload));
        Assert.Equal("Modificar Conectores · Aplicación", AccessTaskOperationLabels.Model(
            "AccessModelReconciliation", "UpdateConnectors", "BusinessApplication"));
    }

    [Theory]
    [InlineData(false, "Edición y conectores")]
    [InlineData(true, "Edición, desactivación y conectores")]
    public void ApplicationCompoundActionsStayShortWithoutChangingReviewTitles(bool deactivate, string expected)
    {
        var operations = deactivate ? new[] { "UpdateAttributes", "Deactivate", "UpdateConnectors" }
            : new[] { "UpdateAttributes", "UpdateConnectors" };
        var payload = JsonSerializer.Serialize(new { operationTypes = operations,
            businessPolicyScopes = operations.Select(operation => new ModelChangePolicyScope("BusinessApplication", operation)) });
        var task = new ExecutionQueueItem { EntityType = "BusinessApplication", JobType = "AccessModelReconciliation",
            OperationType = "UpdateAttributes", Status = "Queued", PayloadJson = payload };
        var summary = GovernedOperationSummaryFactory.Create(task, Guid.NewGuid(), null, null, new(0, 0, 0, 0, 0));
        var dto = new AccessChangeTaskDto(task.PublicId, task.JobType, task.OperationType, task.Status,
            task.EntityType, null, null, null, "", "", "", payload,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 0, 0, 0, "", "", "{}");

        Assert.Equal(expected, summary.ActionLabel);
        Assert.Equal(expected, dto.ActionLabel);
        Assert.Contains("Actualizar Aplicación", dto.OperationLabel);
        Assert.Contains("modificar Conectores · Aplicación", dto.OperationLabel);
        Assert.Equal(task.PublicId, summary.TaskId);
        Assert.Equal(expected, AccessTaskOperationLabels.CompoundActionFromPayload(task.JobType,
            task.OperationType, task.EntityType, JsonSerializer.Serialize(new { operationTypes = operations })));
    }

    private static string Label(string payload) => AccessTaskOperationLabels.ModelFromPayload("AgilePersonLifecycle", "Deactivate", "Person", payload);
    private static string? Compact(string payload) => AccessTaskOperationLabels.CompoundActionFromPayload("AgilePersonLifecycle", "Deactivate", "Person", payload);
}
