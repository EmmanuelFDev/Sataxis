using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class RemainingCatalogGovernanceSqlTests
{
    [Fact]
    public void InitialSchemaMatchesTheFinalGovernedModel()
    {
        // Sólo compara metadatos EF; no abre una conexión ni crea una base.
        using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer("Server=localhost;Database=SATAxisModelMetadataOnly;Integrated Security=True;Encrypt=False").Options);
        Assert.False(db.Database.HasPendingModelChanges());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task GovernedCatalogCreationRequiresHumanReasonBeforeReservingAnEntity()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, _, _, _) = await SeedAsync(db);
        var service = Groups(db, requester);
        var missing = await service.CreateAsync(new MatrixGroup { Name = "Sin motivo", Description = "No se reserva" });
        Assert.Equal(OperationStatus.ValidationError, missing.Status);
        Assert.Equal("Debe indicar un motivo.", missing.Error);
        Assert.Empty(await db.MatrixGroups.IgnoreQueryFilters().ToArrayAsync());
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());

        var created = await service.CreateAsync(new MatrixGroup { Name = "Con motivo", Description = "Se reserva" },
            operationReason: "  El responsable pidió este grupo.  ");
        Assert.Equal(OperationStatus.Success, created.Status);
        var task = await TaskAsync(db, created.Value!.GovernedTask!);
        using var payload = JsonDocument.Parse(task.PayloadJson);
        Assert.Equal("El responsable pidió este grupo.", payload.RootElement.GetProperty("reason").GetString());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task MatrixGroupCreationAndAttributesStayPendingAndDeletionRequiresItsApprovedEvidence()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver, _, _) = await SeedAsync(db);
        var service = Groups(db, requester);
        var result = await service.CreateAsync(new MatrixGroup { Name = "Grupo reservado", Description = "Detalle" }, operationReason: "Crear grupo de prueba.");
        Assert.True(result.Status == OperationStatus.Success, result.Error);
        var created = result.Value!; Assert.True(created.CreationPending);
        Assert.False(await db.MatrixGroups.AnyAsync(x => x.PublicId == created.Id));
        Assert.NotNull(await service.GetDefinitionAsync(created.Id));
        Assert.Contains((await service.SearchDefinitionsAsync(new())).Items, x => x.Id == created.Id);
        var task = await TaskAsync(db, created.GovernedTask!);
        await ApproveAllAsync(db, approver, task); await ApplyAsync(db, requester, task);
        var original = (await service.GetDefinitionAsync(created.Id))!;
        Assert.False(original.CreationPending);
        await CompleteAsync(db, task);
        Assert.Null((await service.UpdateAsync(original.Id, PutMatrixGroupRequest.From(original))).Value!.GovernedTask);
        var update = await service.UpdateAsync(original.Id, new() { Name = "Grupo nuevo", Description = "Otro detalle", RowVersion = original.RowVersion,
            OperationReason = "Actualizar grupo de prueba." });
        Assert.Equal("Grupo reservado", (await service.GetDefinitionAsync(original.Id))!.Name);
        var editTask = await TaskAsync(db, update.Value!.GovernedTask!);
        Assert.Equal(UseCaseHttpStatus.Conflict, (await service.DeleteAsync(original.Id,
            operationReason: "Comprobar el bloqueo de una edición pendiente del grupo.")).Status);
        await ApproveAllAsync(db, approver, editTask); await ApplyAsync(db, requester, editTask);
        await CompleteAsync(db, editTask);
        Assert.Equal("Grupo nuevo", (await service.GetDefinitionAsync(original.Id))!.Name);
        Assert.Equal(UseCaseHttpStatus.Created, (await service.DeleteAsync(original.Id,
            operationReason: "Retirar el grupo luego de aplicar su edición.")).Status);
        var deleteTask = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(MatrixGroup) && x.OperationType == ExecutionOperationTypes.Delete);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyDeleteByInternalIdAsync(deleteTask.EntityId!.Value, deleteTask.Id));
        db.ChangeTracker.Clear(); deleteTask = await db.ExecutionQueueItems.SingleAsync(x => x.Id == deleteTask.Id);
        await ApproveAllAsync(db, approver, deleteTask); await ApplyAsync(db, requester, deleteTask);
        await using var verify = fixture.CreateContext();
        var deleted = await verify.MatrixGroups.IgnoreQueryFilters().SingleAsync(x => x.PublicId == original.Id);
        Assert.True(deleted.IsDeleted); Assert.Equal("Grupo nuevo", deleted.Name);
        Assert.NotNull((await verify.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == deleteTask.Id)).AppliedAt);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TemplateHeaderAndWholeFieldDefinitionApplyTogetherAndFieldEndpointCannotBypassGovernance()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver, _, _) = await SeedAsync(db);
        var service = Templates(db, requester);
        var result = await service.SaveDefinitionAsync(null, new("PLANTILLA", "Plantilla", "Detalle", "ByUser", null, null)
            { Fields = [new("cuenta", "Cuenta", "Text", true, 1, "")], OperationReason = "Crear plantilla de prueba." });
        Assert.True(result.Status == OperationStatus.Success, result.Error); Assert.True(result.Value!.CreationPending);
        Assert.Empty(await db.MatrixTemplateFields.ToArrayAsync());
        Assert.False(await db.MatrixTemplates.AnyAsync(x => x.PublicId == result.Value.Id));
        var task = await TaskAsync(db, result.Value.GovernedTask!); await ApproveAllAsync(db, approver, task); await ApplyAsync(db, requester, task);
        await CompleteAsync(db, task);
        var current = (await service.GetDefinitionAsync(result.Value.Id))!;
        var input = PutMatrixTemplateRequest.From(current).ToSaveRequest() with { Name = "Nueva cabecera", Fields = [new("persona", "Persona", "Text", false, 2, "Nueva definición")],
            OperationReason = "Actualizar plantilla de prueba." };
        var request = PutTemplate(input, current.RowVersion);
        var edited = await service.SaveDefinitionAsync(current.Id, input, request);
        Assert.Equal("Plantilla", (await service.GetDefinitionAsync(current.Id))!.Name);
        Assert.Equal("cuenta", (await db.MatrixTemplateFields.SingleAsync()).InternalName);
        var editTask = await TaskAsync(db, edited.Value!.GovernedTask!); await ApproveAllAsync(db, approver, editTask); await ApplyAsync(db, requester, editTask);
        await CompleteAsync(db, editTask);
        current = (await service.GetDefinitionAsync(current.Id))!;
        Assert.Equal("Nueva cabecera", current.Name); Assert.Equal("persona", Assert.Single(current.Fields).InternalName);
        Assert.True((await db.MatrixTemplateFields.IgnoreQueryFilters().SingleAsync(x => x.InternalName == "cuenta")).IsDeleted);
        var field = await service.AddFieldAsync(current.Id, new(current.Id, "tercero", "Tercero", "Text", false, 3, "")
            { RowVersion = current.RowVersion, OperationReason = "Agregar campo de prueba." });
        Assert.True(field.Status == OperationStatus.Success, field.Error); Assert.True(field.Value!.IsProposed); Assert.NotNull(field.Value.GovernedTask);
        Assert.False(await db.MatrixTemplateFields.AnyAsync(x => x.InternalName == "tercero"));
        var fieldTask = await TaskAsync(db, field.Value.GovernedTask!); await ApproveAllAsync(db, approver, fieldTask); await ApplyAsync(db, requester, fieldTask);
        Assert.Equal(2, await db.MatrixTemplateFields.CountAsync());
        await CompleteAsync(db, fieldTask);
        var retainedId = (await db.MatrixTemplateFields.SingleAsync(x => x.InternalName == "persona")).Id;
        current = (await service.GetDefinitionAsync(current.Id))!;
        input = PutMatrixTemplateRequest.From(current).ToSaveRequest() with
        {
            OperationReason = "Revisar campos de plantilla.",
            Fields = current.Fields.Select(x => x.InternalName == "persona" ? x with { InternalName = "PERSONA", DisplayName = "Persona revisada" } : x)
                .Append(new("cuenta", "Cuenta nueva", "Text", false, 3, "Nueva definición sin restaurar historia")).ToArray()
        };
        var repeated = await service.SaveDefinitionAsync(current.Id, input, PutTemplate(input, current.RowVersion));
        Assert.True(repeated.Status == OperationStatus.Success, repeated.Error);
        var repeatedTask = await TaskAsync(db, repeated.Value!.GovernedTask!);
        await ApproveAllAsync(db, approver, repeatedTask); await ApplyAsync(db, requester, repeatedTask);
        Assert.Equal(retainedId, (await db.MatrixTemplateFields.SingleAsync(x => x.InternalName == "PERSONA")).Id);
        Assert.Equal(2, await db.MatrixTemplateFields.IgnoreQueryFilters().CountAsync(x => x.InternalName == "cuenta"));
        Assert.Single(await db.MatrixTemplateFields.Where(x => x.InternalName == "cuenta").ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SoDRuleAttributesAndStateRequireIndependentApprovalsAndDoNotRewriteHistoricalViolations()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver, first, second) = await SeedAsync(db);
        var service = Rules(db, requester);
        var result = await service.SaveDefinitionAsync(null, RuleRequest(first, second));
        Assert.True(result.Status == OperationStatus.Success, result.Error); Assert.True(result.Value!.CreationPending); Assert.Equal("Inactive", result.Value.Status);
        var task = await TaskAsync(db, result.Value.GovernedTask!); await ApproveAllAsync(db, approver, task); await ApplyAsync(db, requester, task);
        await CompleteAsync(db, task);
        var current = (await service.GetDefinitionAsync(result.Value.Id))!;
        var after = RuleRequest(first, second) with { Name = "Conflicto corregido", Severity = "Critical", Status = "Inactive" };
        var request = PutSoDRuleRequest.From(current);
        var node = JsonSerializer.SerializeToNode(request, GovernedJson)!.AsObject(); node["name"] = after.Name; node["severity"] = after.Severity; node["status"] = after.Status;
        request = node.Deserialize<PutSoDRuleRequest>(GovernedJson)!;
        var edited = await service.SaveDefinitionAsync(current.Id, after, request);
        Assert.True(edited.Status == OperationStatus.Success, edited.Error);
        var editTask = await TaskAsync(db, edited.Value!.GovernedTask!);
        var flows = await db.ApprovalWorkflows.Where(x => x.SourceId == editTask.PublicId).OrderBy(x => x.Id).ToArrayAsync(); Assert.Equal(2, flows.Length);
        await new AccessChangeTaskApplicationService(db, new Actor(approver)).ApproveAsync(editTask.PublicId, new("Revisado", flows[0].PublicId));
        Assert.Equal("Active", (await service.GetDefinitionAsync(current.Id))!.Status); Assert.Equal("High", (await service.GetDefinitionAsync(current.Id))!.Severity);
        await new AccessChangeTaskApplicationService(db, new Actor(approver)).ApproveAsync(editTask.PublicId, new("Revisado", flows[1].PublicId));
        await ApplyAsync(db, requester, editTask);
        await CompleteAsync(db, editTask);
        Assert.Equal(UseCaseHttpStatus.Created, (await service.DeleteAsync(current.Id,
            operationReason: "Retirar la regla luego de revisar el conflicto.")).Status);
        var deletion = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(SoDRule)
            && x.OperationType == ExecutionOperationTypes.Delete);
        using (var payload = JsonDocument.Parse(deletion.PayloadJson))
            Assert.Equal("Retirar la regla luego de revisar el conflicto.", payload.RootElement.GetProperty("reason").GetString());
        await ApproveAllAsync(db, approver, deletion);
        await ApplyAsync(db, requester, deletion);
        await using var verify = fixture.CreateContext(); var stored = await verify.SoDRules.IgnoreQueryFilters().SingleAsync(x => x.PublicId == current.Id);
        Assert.Equal("Critical", stored.Severity); Assert.Equal("Inactive", stored.Status); Assert.True(stored.IsDeleted);
        var deletionAudit = await verify.AuditLogs.OrderByDescending(x => x.Id).FirstAsync(x => x.TargetEntityType == nameof(SoDRule)
            && x.Action == "Delete" && x.TargetEntityPublicId == current.Id);
        Assert.Equal("Retirar la regla luego de revisar el conflicto.", deletionAudit.Justification);
        Assert.Contains(deletion.PublicId.ToString(), deletionAudit.OperationReasonContextJson);
        Assert.Empty(await verify.SoDViolations.ToArrayAsync()); Assert.Empty(await verify.Accounts.ToArrayAsync());
    }

    private static readonly JsonSerializerOptions GovernedJson = new(JsonSerializerDefaults.Web);
    private static MatrixGroupManagementService Groups(SataxisDbContext db, SysUser actor, IAuditWriter? audit = null) => new(db, Tasks(db, actor), audit ?? PartialUpdateSqlFixture.Audit(db));
    private static MatrixTemplateApplicationService Templates(SataxisDbContext db, SysUser actor, IAuditWriter? audit = null) => new(db, new MatrixPublicBoundaryService(db), Tasks(db, actor), audit ?? PartialUpdateSqlFixture.Audit(db));
    private static SoDRuleLifecycleService Rules(SataxisDbContext db, SysUser actor, IAuditWriter? audit = null) => new(db, Tasks(db, actor), audit ?? PartialUpdateSqlFixture.Audit(db));
    private static AccessChangeTaskApplicationService Tasks(SataxisDbContext db, SysUser actor) => new(db, new Actor(actor));
    private static Task<ExecutionQueueItem> TaskAsync(SataxisDbContext db, AccessChangeTaskDto task) => db.ExecutionQueueItems.SingleAsync(x => x.PublicId == task.Id);
    private static PutMatrixTemplateRequest PutTemplate(SaveMatrixTemplateRequest value, byte[] version) => new() { Code = value.Code, Name = value.Name, Description = value.Description, MatrixType = value.MatrixType, TechnicalPlatformId = value.TechnicalPlatformId, BusinessApplicationId = value.BusinessApplicationId, Fields = value.Fields, RowVersion = version, OperationReason = value.OperationReason };
    private static SaveSoDRuleRequest RuleRequest(TechnicalRole first, TechnicalRole second) => new("REGLA", "Incompatibilidad", "Detalle", null, null, first.PublicId, second.PublicId, null, null, "MutuallyExclusiveRoles", "Manual", null, "High", true, null, null, "Active") { OperationReason = "Registrar regla de prueba." };

    private static async Task ApproveAllAsync(SataxisDbContext db, SysUser approver, ExecutionQueueItem task)
    {
        var flows = await db.ApprovalWorkflows.Where(x => x.SourceId == task.PublicId && x.IsCurrent).OrderBy(x => x.Id).ToArrayAsync(); Assert.NotEmpty(flows);
        foreach (var flow in flows) Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, approver).ApproveAsync(task.PublicId, new("Revisado", flow.PublicId))).Status);
    }
    private static async Task ApplyAsync(SataxisDbContext db, SysUser requester, ExecutionQueueItem task)
    {
        task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var item = (await new ExecutionQueueService(db).GetByInternalIdAsync(task.Id))!;
        var handler = new AccessImpactQueueJobHandler(null!, null!, null!, null!, null!, null!, null!,
            matrixGroups: Groups(db, requester), matrixTemplates: Templates(db, requester), soDRules: Rules(db, requester), sysUsers: Users(db, requester),
            governancePolicyModels: PolicyModels(db, requester));
        await handler.HandleAsync(new(item, QueuePayload.Parse(item.PayloadJson), new Runtime()), CancellationToken.None);
    }
    private static async Task<(SysUser Requester, SysUser Approver, TechnicalRole First, TechnicalRole Second)> SeedAsync(SataxisDbContext db)
    {
        var admin = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true };
        var requester = new SysUser { Username = "solicitante", Email = "solicitante@example.invalid", DisplayName = "Solicitante", IsActive = true };
        var approver = new SysUser { Username = "aprobador", Email = "aprobador@example.invalid", DisplayName = "Aprobador", IsActive = true };
        var platform = new TechnicalPlatform { Code = "PLATAFORMA", Name = "Plataforma" };
        var application = new BusinessApplication { Code = "APP", Name = "Aplicación" };
        db.AddRange(admin, requester, approver, platform, application); await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "CONEXION", Name = "Conexión", TechnicalPlatformId = platform.Id };
        db.Add(connection); await db.SaveChangesAsync(); var connector = new Connector { Code = "CONECTOR", Name = "Conector", TechnicalConnectionId = connection.Id };
        db.Add(connector); await db.SaveChangesAsync();
        var first = new TechnicalRole { Code = "PRIMERO", Name = "Primer Rol", BusinessApplicationId = application.Id, ConnectorId = connector.Id, MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement };
        var second = new TechnicalRole { Code = "SEGUNDO", Name = "Segundo Rol", BusinessApplicationId = application.Id, ConnectorId = connector.Id, MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement };
        db.AddRange(first, second, new SysUserRole { SysUserId = requester.Id, SysRoleId = admin.Id }, new SysUserRole { SysUserId = approver.Id, SysRoleId = admin.Id });
        foreach (var definition in ModelActionExecutionPolicies.Defaults.Where(x => x.EntityType is nameof(MatrixGroup) or nameof(MatrixTemplate) or nameof(SoDRule) or nameof(SysUser)))
            db.Add(new ActionGovernancePolicy { Code = definition.EntityType + definition.OperationType, Name = "Gobierno " + definition.OperationType,
                EntityType = definition.EntityType, OperationType = definition.OperationType, ExecutionMode = ActionExecutionModes.Governed,
                Status = GovernancePolicyStatuses.Active, RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = approver.PublicId }] });
        await db.SaveChangesAsync(); return (requester, approver, first, second);
    }
    private static async Task CompleteAsync(SataxisDbContext db, ExecutionQueueItem task)
    {
        await new SATAxis.Infrastructure.Services.ExecutionQueueService(db).CompleteByInternalIdAsync(task.Id, new(true));
    }
    private sealed class Actor(SysUser user) : ICurrentSysUserService
    {
        public Guid? ModelSubmissionKey { get; init; }
        public long? SysUserId => user.Id; public Guid? SysUserPublicId => user.PublicId; public string Username => user.Username;
        public IReadOnlyList<string> Roles => [SysRoleCodes.SuperAdministrator]; public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba SQL de catálogos"; public string CorrelationId => "catalogos-gobernados"; public string RequestPath => "/api/matrixgroups"; public string HttpMethod => "PUT";
    }
    private sealed class Runtime : IExecutionQueueJobRuntime
    {
        public CancellationToken Token => CancellationToken.None;
        public Task EnsureCanContinueAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task UpdateProgressAsync(int? percent, long? current, long? total, string message, CancellationToken cancellationToken, string? checkpointToken = null) => Task.CompletedTask;
    }
}
