using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Access;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationCompletionSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("Parent", false)] [InlineData("Authorization", false)] [InlineData("Schedule", false)]
    [InlineData("Technical", false)] [InlineData("Matrix", false)] [InlineData("PersonContinuation", false)]
    [InlineData("System", false)] [InlineData("Parent", true)] [InlineData("Creator", false)] [InlineData("MinimumBoundary", false)]
    public async Task ScheduledAccessKeepsItsHumanRequesterAndItsRealWorkerAuthor(string originKind, bool allowSelf)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, false, reserveQueue: false);
        RequesterCase prepared;
        await using (var db = fixture.CreateContext())
        {
            prepared = await PrepareRequesterCaseAsync(db, seed, originKind, allowSelf);
            Assert.Null((await db.AccessRemediationTasks.SingleAsync(x => x.Id == prepared.TaskId)).CreatedBySysUserId);
            Assert.Null(db.Model.FindEntityType(typeof(AccessRemediationTask))!.FindProperty(nameof(AccessRemediationTask.ApprovalOriginExecutionQueueItemId)));
        }
        await using var check = fixture.CreateContext();
        var task = await check.AccessRemediationTasks.SingleAsync(x => x.Id == prepared.TaskId);
        var workflow = await check.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.PublicId && x.IsCurrent);
        Assert.Equal(originKind == "System" ? null : (long?)prepared.Requester.Id, workflow.RequesterSysUserId);
        // La reutilización o el mantenimiento del comprobante no cambia quién solicitó el acceso.
        (await check.ExecutionQueueItems.SingleAsync(x => x.Id == prepared.OriginId)).RequestedBySysUserId = prepared.Other.Id;
        await check.SaveChangesAsync();
        var self = new AccessRemediationTaskService(check, PartialUpdateSqlFixture.Audit(check), null!, new RequesterActor(prepared.Requester));
        if (!allowSelf && originKind != "System")
        {
            Assert.Contains("solicitante", (await Assert.ThrowsAsync<InvalidOperationException>(() => self.ApproveAsync(task.PublicId, "No debe permitirse"))).Message);
            await Assert.ThrowsAsync<InvalidOperationException>(() => self.RejectAsync(task.PublicId, "Tampoco puede rechazar"));
            await Assert.ThrowsAsync<InvalidOperationException>(() => new ApprovalWorkflowService(check)
                .DecideAsync("Access", task.PublicId, new RequesterActor(prepared.Requester), true, "Decisión desde notificación", default));
            Assert.Empty(await check.ApprovalWorkflowDecisions.ToArrayAsync());
            var other = new AccessRemediationTaskService(check, PartialUpdateSqlFixture.Audit(check), null!, new RequesterActor(prepared.Other));
            Assert.Equal(AccessRemediationStatuses.Approved, (await other.ApproveAsync(task.PublicId, "Aprobación independiente"))!.Status);
        }
        else
            Assert.Equal(AccessRemediationStatuses.Approved, (await self.ApproveAsync(task.PublicId, "Permitido por la regla congelada"))!.Status);
        Assert.Null(task.CreatedBySysUserId);
        Assert.Single(await check.ApprovalWorkflowDecisions.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RebuildingAnAccessWorkflowKeepsItsOriginalRequesterAfterRestart()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, false, reserveQueue: false);
        RequesterCase prepared;
        await using (var db = fixture.CreateContext()) prepared = await PrepareRequesterCaseAsync(db, seed, "Parent", false);
        await using var check = fixture.CreateContext();
        var task = await check.AccessRemediationTasks.SingleAsync(x => x.Id == prepared.TaskId);
        var original = await check.ApprovalWorkflows.SingleAsync();
        original.IsCurrent = false; original.Status = "Superseded"; original.ResolvedAt = DateTimeOffset.UtcNow;
        (await check.ExecutionQueueItems.SingleAsync(x => x.Id == prepared.OriginId)).RequestedBySysUserId = prepared.Other.Id;
        await check.SaveChangesAsync();
        task.Comment = "Recalcular el gobierno sin cambiar el solicitante.";
        await check.SaveChangesAsync();
        var current = await check.ApprovalWorkflows.SingleAsync(x => x.IsCurrent);
        Assert.NotEqual(original.Id, current.Id);
        Assert.Equal(prepared.Requester.Id, current.RequesterSysUserId);
        Assert.Null(task.CreatedBySysUserId);
    }

    private static async Task<RequesterCase> PrepareRequesterCaseAsync(SATAxis.Infrastructure.Data.SataxisDbContext db,
        Seed seed, string kind, bool allowSelf)
    {
        var requester = new SysUser { Username = "solicitante-agenda", Email = "agenda@example.invalid", IsActive = true };
        var other = new SysUser { Username = "aprobador-agenda", Email = "aprobar-agenda@example.invalid", IsActive = true };
        var group = new SysGroup { Code = "APROBADORES-AGENDA", Name = "Aprobadores", IsActive = true };
        var role = await db.SysRoles.SingleOrDefaultAsync(x => x.Code == SysRoleCodes.SuperAdministrator);
        if (role is null) { role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true }; db.Add(role); }
        db.AddRange(requester, other, group); await db.SaveChangesAsync();
        foreach (var user in new[] { requester, other })
            db.AddRange(new SysUserGroup { SysUserId = user.Id, SysGroupId = group.Id }, new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id });
        await db.SaveChangesAsync();
        var sourceKind = kind == "PersonContinuation" ? "AdditionalRole" : kind == "MinimumBoundary" ? "PersonAgileRoleAssignment" : "AgileRole";
        var (personId, clock) = await TemporalRootAsync(db, seed, sourceKind);
        using var clockPayload = JsonDocument.Parse(clock.PayloadJson);
        var end = clockPayload.RootElement.GetProperty("expirationAt").GetDateTimeOffset();
        var original = new ExecutionQueueItem { QueueName = ExecutionQueueNames.IamAccess,
            JobType = ExecutionQueueTypes.AccessModelReconciliation, EntityType = clock.EntityType, EntityId = clock.EntityId,
            Status = ExecutionQueueStatuses.Completed, RequestedBySysUserId = requester.Id, PayloadJson = "{}" };
        db.Add(original); await db.SaveChangesAsync();
        var origin = clock;
        if (kind == "Parent") clock.ParentExecutionQueueItemId = original.Id;
        if (kind == "Authorization") clock.PayloadJson = JsonSerializer.Serialize(new { expirationAt = end, authorizingTaskPublicId = original.PublicId });
        if (kind == "Creator")
        {
            clock.CreatedBySysUserId = requester.Id;
            (await db.AgileRoles.SingleAsync(x => x.Id == clock.EntityId)).CreatedBySysUserId = other.Id;
        }
        if (kind is "Schedule" or "Technical")
        {
            db.Add(new AccessChangeEntitySnapshot { ExecutionQueueItemId = original.Id, EntityType = clock.EntityType,
                EntityId = clock.EntityId!.Value, BeforeJson = "{}", AfterJson = JsonSerializer.Serialize(new { ValidTo = end }), AppliedAt = DateTimeOffset.UtcNow });
        }
        if (kind == "PersonContinuation")
            db.Add(new ExecutionQueueItem { QueueName = ExecutionQueueNames.IamAccess, JobType = ExecutionQueueTypes.AccessModelReconciliation,
                EntityType = clock.EntityType, EntityId = clock.EntityId, RequestSource = "SATAxis.PersonDefinition",
                ParentExecutionQueueItemId = original.Id, Status = ExecutionQueueStatuses.Completed, PayloadJson = "{}" });
        long sourceId = clock.EntityId!.Value;
        var sourceType = nameof(AgileRole);
        if (kind == "MinimumBoundary")
        {
            var assignment = await db.PersonAgileRoleAssignments.SingleAsync(x => x.Id == clock.EntityId);
            assignment.Status = "Active"; assignment.StartDate = end.AddDays(-2); assignment.EndDate = null;
            assignment.CreatedBySysUserId = other.Id;
            var agileRole = await db.AgileRoles.SingleAsync(x => x.Id == assignment.AgileRoleId);
            agileRole.ValidFrom = end.AddDays(-2); agileRole.ValidTo = end;
            var configuration = new AgileStructureRoleConfiguration { AgileRoleId = agileRole.Id,
                ChapterId = assignment.ChapterId, StructureType = "Chapter", ValidFrom = end.AddDays(-2), Status = "Active" };
            db.Add(configuration); await db.SaveChangesAsync();
            db.Add(new AgileStructureRoleTechnicalPermission { AgileStructureRoleConfigurationId = configuration.Id, TechnicalPermissionId = seed.AccessId });
            original.EntityType = nameof(AgileRole); original.EntityId = agileRole.Id;
            db.Add(new AccessChangeEntitySnapshot { ExecutionQueueItemId = original.Id, EntityType = nameof(AgileRole), EntityId = agileRole.Id,
                BeforeJson = "{}", AfterJson = JsonSerializer.Serialize(new { ValidTo = end }), AppliedAt = DateTimeOffset.UtcNow });
            sourceType = nameof(PersonAgileRoleAssignment);
        }
        if (kind == "Matrix")
        {
            var matrixGroup = new MatrixGroup { Code = "GRUPO", Name = "Grupo" }; db.Add(matrixGroup); await db.SaveChangesAsync();
            var matrix = new SecurityMatrix { MatrixGroupId = matrixGroup.Id, Code = "MATRIZ", Name = "Matriz", MatrixType = "ByUser" };
            db.Add(matrix); await db.SaveChangesAsync();
            var version = new SecurityMatrixVersion { SecurityMatrixId = matrix.Id, VersionNumber = 1, Status = SecurityMatrixVersionStatuses.Published };
            db.Add(version); await db.SaveChangesAsync();
            var row = new SecurityMatrixRow { SecurityMatrixVersionId = version.Id, RowNumber = 1, MatrixPattern = "ByUser", ExpectedAccessType = "Allowed", ValidTo = end };
            db.Add(row); await db.SaveChangesAsync();
            original.EntityType = nameof(SecurityMatrix); original.EntityId = matrix.Id;
            db.Add(new AccessChangeEntitySnapshot { ExecutionQueueItemId = original.Id, EntityType = nameof(SecurityMatrix), EntityId = matrix.Id,
                BeforeJson = "{}", AfterJson = JsonSerializer.Serialize(new { VersionId = version.PublicId }), AppliedAt = DateTimeOffset.UtcNow });
            sourceId = row.Id; sourceType = nameof(SecurityMatrixRow);
        }
        await db.SaveChangesAsync();
        if (kind is "Technical" or "Matrix" or "MinimumBoundary")
        {
            var state = new TechnicalAccessAssignmentStateService(db);
            await state.RecordVerifiedPermissionStateAsync(seed.AccountId, null, seed.AccessId, true,
                [TechnicalAccessAssignmentSourceContext.Justification(sourceType, sourceId.ToString(), "Fuente programada", validUntil: end.AddDays(1))], "observación de prueba");
            await db.SaveChangesAsync();
            var scheduledSource = await db.AccountTechnicalPermissionAssignmentSources.SingleAsync(x => x.SourceType == sourceType && x.SourceReference == sourceId.ToString());
            scheduledSource.ValidUntil = end; scheduledSource.ValidFrom = end.AddDays(-1); scheduledSource.CreatedAt = end.AddDays(-1);
            await db.SaveChangesAsync();
            var scopes = await state.ExpireDueJustificationsAsync(DateTimeOffset.UtcNow, 100);
            origin = await TechnicalAccessExpirationRegistration.RecordAsync(db, personId, seed.AccountId, Assert.Single(scopes).Value, DateTimeOffset.UtcNow, default);
        }
        var policy = new AccessGovernancePolicy { Code = "ACCESO-AGENDA", Name = "Aprobación de acceso programado", Status = "Active",
            RequiredApprovalCount = 1, ApprovalLevels = [new() { GroupId = group.PublicId }] };
        db.Add(policy); await db.SaveChangesAsync();
        var task = new AccessRemediationTask { TaskNumber = "ACCESO-ORIGINAL", RemediationType = "GovernedPermissionRevoke",
            AccountId = seed.AccountId, PersonId = personId, TechnicalPermissionId = seed.AccessId,
            Status = AccessRemediationStatuses.PendingApproval, RequiredApprovalCount = 1, GovernancePolicyIds = policy.PublicId.ToString(),
            Justification = "Motivo acreditado para probar el solicitante",
            AllowRequesterSelfApproval = allowSelf, ApprovalOriginExecutionQueueItemId = origin.Id };
        db.Add(task); await db.SaveChangesAsync();
        return new(task.Id, origin.Id, requester, other);
    }

    private sealed record RequesterCase(long TaskId, long OriginId, SysUser Requester, SysUser Other);
    private sealed class RequesterActor(SysUser user) : ICurrentSysUserService
    {
        public long? SysUserId => user.Id;
        public Guid? SysUserPublicId => user.PublicId;
        public string Username => user.Username;
        public IReadOnlyList<string> Roles => [SysRoleCodes.SuperAdministrator];
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba de solicitante";
        public string CorrelationId => "solicitante-programado";
        public string RequestPath => "/prueba/solicitante";
        public string HttpMethod => "POST";
    }
}
