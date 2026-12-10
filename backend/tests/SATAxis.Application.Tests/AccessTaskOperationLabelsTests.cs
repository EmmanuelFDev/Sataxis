using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class AccessTaskOperationLabelsTests
{
    [Theory]
    [InlineData("Person", "Create", false, "Crear Cuenta lógica", "Creación de Cuenta lógica")]
    [InlineData("Account", "Create", false, "Crear Cuenta lógica", "Creación de Cuenta lógica")]
    [InlineData("Person", "UpdateConnectors", false, "Vincular Cuenta receptora", "Vinculación de Cuenta receptora")]
    [InlineData("Account", "UpdateConnectors", false, "Vincular Cuenta receptora", "Vinculación de Cuenta receptora")]
    [InlineData("Person", "Create", true, "Crear Cuentas lógicas y vincular Cuentas receptoras", "Creación y vinculación de Cuentas")]
    public void AccountPlanTitlesDescribeCreationAndRecipientLinkingAcrossSurfaces(
        string entity, string operation, bool mixed, string title, string action)
    {
        var payload = JsonSerializer.Serialize(new
        {
            operationVariant = "AccountCreationPlan", governanceEntityType = nameof(Account),
            operationTypes = mixed ? new[] { "Create", "UpdateConnectors" } : new[] { operation }
        });
        const string job = ExecutionQueueTypes.AccessModelReconciliation;
        Assert.Equal(title, AccessTaskOperationLabels.ModelFromPayload(job, operation, entity, payload));
        Assert.Equal(title, AccessTaskOperationLabels.ModelTaskDisplayTitleFromPayload(job, operation, entity, payload, title));
        Assert.Equal(action, AccessTaskOperationLabels.CompoundActionFromPayload(job, operation, entity, payload));
        Assert.Equal(title, ExecutionQueueOperationLabels.Resolve(job, operation, entity, payload));
    }

    [Fact]
    public void OrdinaryConnectorChangesKeepTheirOwnTitle()
    {
        Assert.Equal("Conectores", AccessTaskOperationLabels.CompoundActionFromPayload(
            ExecutionQueueTypes.AccessModelReconciliation, ExecutionOperationTypes.UpdateConnectors, nameof(Account), "{}"));
        Assert.Equal("Preparar Cuenta receptora", ExecutionQueueOperationLabels.Resolve(
            ExecutionQueueTypes.ResolveLogicalAccountRequirement, ExecutionOperationTypes.Create, nameof(AccessDeviation), "{}"));
        Assert.Equal("Registrar necesidad de Cuenta receptora", ExecutionQueueOperationLabels.Resolve(
            ExecutionQueueTypes.LogicalAccountRequirement, ExecutionOperationTypes.Grant, nameof(AccessDeviation), "{}"));
    }

    private const string Progress = "Se registraron las verificaciones de identidad y las consultas físicas. Los cambios esperan todas sus consultas.";

    [Theory]
    [InlineData("FormalOrganizationLifecycle", "Delete", "PersonOrganizationalAssignment", "{}", "Retiro")]
    [InlineData("FormalOrganizationLifecycle", "UpdateAttributes", "PersonOrganizationalAssignment", "{}", "Asignación principal")]
    [InlineData("FormalOrganizationLifecycle", "Delete", "PersonAdditionalLaborRoleAssignment", "{}", "Retiro")]
    public void RelationshipTasksExposeDomainVerbsInsteadOfPersistenceVerbs(
        string jobType, string operationType, string entityType, string payload, string expected)
    {
        Assert.Equal(expected, AccessTaskOperationLabels.CompoundActionFromPayload(
            jobType, operationType, entityType, payload));
    }

    [Fact]
    public void PersonDefinitionTaskKeepsTheVerbOfItsOrganizationalRelationshipScope()
    {
        var payload = JsonSerializer.Serialize(new
        {
            governanceEntityType = nameof(PersonOrganizationalAssignment),
            operationTypes = new[] { ExecutionOperationTypes.Delete }
        });

        Assert.Equal("Retiro", AccessTaskOperationLabels.CompoundActionFromPayload(
            ExecutionQueueTypes.FormalOrganizationLifecycle, ExecutionOperationTypes.Delete,
            nameof(Person), payload));
    }

    [Theory]
    [InlineData("AccessModelReconciliation", "Reconcile", "Person", "Sincronizar modelo de acceso")]
    [InlineData("AccessModelReconciliation", "UpdateAttributes", "Person", "Actualizar Persona")]
    [InlineData("TechnicalCatalogLifecycle", "Delete", "Connector", "Eliminar Conector")]
    [InlineData("TechnicalCatalogLifecycle", "RotateCredentials", "TechnicalConnection", "Cambiar credenciales de Conexión Técnica")]
    [InlineData("RoleModelApplication", "ChangeTechnicalComposition", "TechnicalRole", "Modificar composición técnica · Rol Técnico")]
    [InlineData("PositionModelApplication", "UpdateAttributes", "Position", "Actualizar Posición")]
    [InlineData("OperationalCatalogLifecycle", "Grant", "CertificationItem", "Otorgar acceso · Ítem de Certificación")]
    [InlineData("OperationalCatalogLifecycle", "Revoke", "CertificationItem", "Revocar acceso · Ítem de Certificación")]
    [InlineData("Desconocido", "Mensaje largo de fallo externo", "Mensaje largo", "Cambio de modelo")]
    public void ModelTitleIsIndependentOfProgressAndPayloadAction(string job, string operation, string entity, string expected)
    {
        var task = ModelTask(job, operation, entity);
        Assert.Equal(expected, task.OperationLabel);
        Assert.Equal(Progress, task.Summary);
        using var payload = JsonDocument.Parse(task.PayloadJson);
        Assert.Equal(Progress, payload.RootElement.GetProperty("action").GetString());
        var json = JsonSerializer.Serialize(task, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Contains("\"operationLabel\":", json);
        Assert.Equal(expected, (task with { Status = "Failed", Summary = "Error SQL 515: columna obligatoria" }).OperationLabel);
    }

    [Fact]
    public void ModelColumnOrderingUsesTheDisplayedOperationRatherThanItsMessages()
    {
        var sync = ModelTask("AccessModelReconciliation", "Reconcile", "Person") with { Summary = "AAA" };
        var deletion = ModelTask("TechnicalCatalogLifecycle", "Delete", "Connector") with { Summary = "ZZZ" };
        Assert.Equal(new[] { deletion, sync }, AccessChangeTaskDisplayOrdering.Order([sync, deletion], "identity", false));
        Assert.Equal(new[] { sync, deletion }, AccessChangeTaskDisplayOrdering.Order([sync, deletion], "identity", true));
    }

    [Theory]
    [InlineData("Grant", "Otorgar acceso")]
    [InlineData("Revoke", "Revocar acceso")]
    [InlineData("grant", "Otorgar acceso")]
    [InlineData("revoke", "Revocar acceso")]
    [InlineData("GovernedPermissionGrant", "Otorgar Permiso Técnico")]
    [InlineData("GovernedRoleRevoke", "Revocar Rol Técnico")]
    [InlineData("GovernedAccountResolveOrLink", "Verificar identidad externa")]
    [InlineData("GovernedApplicationConnectorAccountRecipientSynchronization", "Sincronizar acceso de la Aplicación")]
    [InlineData("GrantTechnicalPermission", "Otorgar Permiso Técnico")]
    [InlineData("La consulta falló. Verifique las credenciales y reintente.", "Operación de acceso")]
    public void AccessTitlesAreStableAndUnknownTypesNeverBecomeMessages(string type, string expected)
    {
        Assert.Equal(expected, AccessTaskOperationLabels.Access(type));
        Assert.Equal(expected, AccessTaskOperationLabels.AccessSortLabel.Compile()(new() { RemediationType = type }));
    }

    [Fact]
    public void ApprovalFilterUsesTheCanonicalBackendCatalogInsteadOfReportRows()
    {
        Assert.Contains("Actualizar Persona", AccessTaskOperationLabels.ApprovalFilterOptions);
        Assert.Contains("Desactivar Persona", AccessTaskOperationLabels.ApprovalFilterOptions);
        Assert.Contains("Otorgar Permiso Técnico", AccessTaskOperationLabels.ApprovalFilterOptions);
        Assert.Contains("Otorgar acceso", AccessTaskOperationLabels.ApprovalFilterOptions);
        Assert.Contains("Revocar acceso", AccessTaskOperationLabels.ApprovalFilterOptions);
        Assert.Contains("Otorgar acceso · Ítem de Certificación", AccessTaskOperationLabels.ApprovalFilterOptions);
        Assert.Contains("Revocar acceso · Ítem de Certificación", AccessTaskOperationLabels.ApprovalFilterOptions);
        Assert.Equal(AccessTaskOperationLabels.ApprovalFilterOptions.Count,
            AccessTaskOperationLabels.ApprovalFilterOptions.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Theory]
    [InlineData("Grant", "Otorgar acceso", "Asignar acceso", true)]
    [InlineData("Revoke", "Revocar acceso", "Revocar acceso", true)]
    [InlineData("Grant", "Otorgar acceso", "Asignar acceso", false)]
    [InlineData("Revoke", "Revocar acceso", "Revocar acceso", false)]
    public void CertificationItemKeepsItsOriginAcrossTaskAndPendingSummaryWithoutChangingSharedApproval(
        string operation, string action, string deviationAction, bool frozenScopes)
    {
        var requirement = new ModelChangeApprovalRequirement(operation, Guid.NewGuid(), "Política de Desvíos", null,
            "RequireApproval", 1, false, [new ApprovalLevelDefinition { UserId = Guid.NewGuid() }], nameof(AccessDeviation));
        var definition = JsonSerializer.SerializeToNode(new
        {
            governanceEntityType = nameof(AccessDeviation),
            operationTypes = new[] { operation },
            policyScopes = new[] { new ModelChangePolicyScope(nameof(AccessDeviation), operation) },
            businessPolicyScopes = new[] { new ModelChangePolicyScope(nameof(AccessDeviation), operation) },
            approvalRequirements = new[] { requirement }
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web))!.AsObject();
        // El contrato histórico conserva ámbitos de ejecución, sin el campo de negocio posterior.
        if (!frozenScopes) definition.Remove("businessPolicyScopes");
        var payload = definition.ToJsonString();
        var expected = $"{action} · Ítem de Certificación";
        var task = ModelTask(ExecutionQueueTypes.OperationalCatalogLifecycle, operation, nameof(CertificationItem)) with
        { PayloadJson = payload, GovernanceEntityType = nameof(AccessDeviation) };
        var queueItem = new ExecutionQueueItem
        {
            JobType = task.JobType, EntityType = task.EntityType, OperationType = operation,
            Status = ExecutionQueueStatuses.Paused, PayloadJson = payload
        };
        var summary = GovernedOperationSummaryFactory.Create(queueItem, Guid.NewGuid(), null, null, new(0, 0, 0, 0, 0));
        Assert.Equal(expected, task.OperationLabel);
        Assert.Equal(expected, summary.OperationLabel);
        Assert.Equal(nameof(CertificationItem), summary.EntityType);
        Assert.Equal(queueItem.PublicId, summary.TaskId);
        Assert.Equal(expected, AccessTaskOperationLabels.Model(task.JobType, operation, requirement.EntityType!, task.EntityType));
        Assert.Equal($"{deviationAction} · Desvío de acceso", AccessTaskOperationLabels.ModelFromPayload(
            task.JobType, operation, nameof(AccessDeviation), payload));
        var retained = Assert.Single(ModelChangeApprovalRequirements.Read(task.PayloadJson));
        Assert.Equal(nameof(AccessDeviation), retained.EntityType);
        Assert.Equal(requirement.PolicyId, retained.PolicyId);
        Assert.Equal(requirement.FlowKey, retained.FlowKey);
        Assert.Equal(1, retained.RequiredApprovalCount);
        Assert.False(retained.AllowRequesterSelfApproval);
        Assert.Equal(requirement.ApprovalLevels[0].UserId, Assert.Single(retained.ApprovalLevels).UserId);
        Assert.Equal(payload, queueItem.PayloadJson);
        var json = JsonSerializer.Serialize(task, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        using var serialized = JsonDocument.Parse(json);
        Assert.Equal(expected, serialized.RootElement.GetProperty("operationLabel").GetString());
    }

    [Fact]
    public async Task AccessSortingRunsInSqlBeforePaginationAndKeepsTechnicalEvidence()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var tasks = new[]
        {
            new AccessRemediationTask { TaskNumber = "AAA", RemediationType = "GovernedRoleRevoke", Status = "Failed", ErrorMessage = "Error SQL 515 original" },
            new AccessRemediationTask { TaskNumber = "ZZZ", RemediationType = "GovernedPermissionGrant", Status = "Failed", ResultSummary = Progress },
            new AccessRemediationTask { TaskNumber = "MMM", RemediationType = "GovernedApplicationConnectorAccountRecipientSynchronization", Status = "PendingExecution" },
            new AccessRemediationTask { TaskNumber = "BBB", RemediationType = "Revoke", Status = "Failed", ErrorMessage = "Error original de revocación" },
            new AccessRemediationTask { TaskNumber = "YYY", RemediationType = "grant", Status = "Failed", ResultSummary = Progress }
        };
        db.AccessRemediationTasks.AddRange(tasks);
        await db.SaveChangesAsync();
        // Se comprueba la expresión con el proveedor real, incluido el límite de CASE de SQL Server.
        var sorted = await db.AccessRemediationTasks.OrderBy(AccessTaskOperationLabels.AccessSortLabel).Select(x => x.PublicId).ToArrayAsync();
        Assert.Equal(new[] { tasks[4].PublicId, tasks[1].PublicId, tasks[3].PublicId, tasks[0].PublicId, tasks[2].PublicId }, sorted);
        var service = new AccessRemediationTaskService(db, null!, null!, null!);
        var first = await service.ListOperationalPageAsync(new(SortBy: "remediationType", SortDir: "asc"), 1, 1);
        Assert.Equal(tasks[4].PublicId, Assert.Single(first.Items).Id);
        Assert.Equal("Otorgar acceso", first.Items[0].OperationLabel);
        Assert.Equal(Progress, first.Items[0].ResultSummary);
        var reverse = await service.ListOperationalPageAsync(new(SortBy: "remediationType", SortDir: "desc"), 1, 1);
        Assert.Equal(tasks[2].PublicId, Assert.Single(reverse.Items).Id);
        Assert.Equal("Error SQL 515 original", (await service.GetOperationalAsync(tasks[0].PublicId))!.ErrorMessage);
        var revocation = (await service.GetOperationalAsync(tasks[3].PublicId))!;
        Assert.Equal("Revocar acceso", revocation.OperationLabel);
        Assert.Equal("Error original de revocación", revocation.ErrorMessage);
    }

    private static AccessChangeTaskDto ModelTask(string job, string operation, string entity)
        => new(Guid.NewGuid(), job, operation, "Completed", entity, null, null, null, "", "", Progress,
            JsonSerializer.Serialize(new { action = Progress }), DateTimeOffset.UtcNow, DateTimeOffset.UtcNow,
            100, 0, 0, "", "", "{}");
}
