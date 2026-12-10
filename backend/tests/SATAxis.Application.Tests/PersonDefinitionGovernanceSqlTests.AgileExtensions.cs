using System.Data;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class PersonDefinitionGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("AgileTribe")] [InlineData("AgileSquad")] [InlineData("AgileRole")]
    [InlineData("AgileStructureRoleConfiguration")] [InlineData("PersonAgileRoleAssignment")]
    public async Task AgileExtensionAllowsAbsentReasonWhenItsSourcePolicyIsOptional(string sourceType)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, _) = await ActorsAsync(db);
        var (_, _, role, assignment) = await AgileAuthoritySourceAsync(db);
        var oldEnd = DateTimeOffset.UtcNow.AddDays(2);
        var source = await ExtensionSourceAsync(db, sourceType, role, assignment, oldEnd);
        var authority = ModelBusinessActionScopes.Resolve(
            new(sourceType, ExecutionOperationTypes.UpdateAttributes), structureType: "Chapter");
        db.Add(new ActionGovernancePolicy
        {
            Code = "EXTEND-OPTIONAL", Name = "Prórroga sin Motivo obligatorio", EntityType = authority.EntityType,
            OperationType = authority.OperationType, Status = "Active", ExecutionMode = ActionExecutionModes.Governed,
            OperationReasonMode = nameof(ActionOperationReasonMode.Optional)
        });
        await db.SaveChangesAsync();
        var service = new AgileExpirationService(db, PartialUpdateSqlFixture.Audit(db), Tasks(db, requester));
        await service.DiscoverDueAsync(DateTimeOffset.UtcNow);
        var expiry = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType.StartsWith("AgileExpiration:" + sourceType + ":")
            && x.EntityId == source.Id);
        Assert.Equal(OperationReasonMode.Optional, await service.ResolveExtensionReasonModeAsync(expiry, default));
        var response = await service.ExtendAsync(expiry.PublicId, new(oldEnd.AddDays(2), null));
        Assert.True((int)response.Status < 400);
        var receipt = Assert.IsType<GovernedUpdateReceipt>(response.Value);
        var proposal = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == receipt.ReconciliationTaskId);
        using var payload = System.Text.Json.JsonDocument.Parse(proposal.PayloadJson);
        Assert.Equal(System.Text.Json.JsonValueKind.Null, payload.RootElement.GetProperty("reason").ValueKind);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AgileExtensionUsesTheCommonFourThousandCharacterReasonLimit()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, _) = await ActorsAsync(db);
        var (_, _, role, row) = await AgileAuthoritySourceAsync(db);
        var oldEnd = DateTimeOffset.UtcNow.AddDays(2); role.ValidTo = oldEnd; row.StartDate = null;
        db.Add(new ActionGovernancePolicy
        {
            Code = "EXTEND-LENGTH", Name = "Prórroga con Motivo opcional", EntityType = nameof(AgileRole),
            OperationType = ExecutionOperationTypes.UpdateAttributes, Status = "Active",
            ExecutionMode = ActionExecutionModes.Governed, OperationReasonMode = nameof(ActionOperationReasonMode.Optional)
        });
        await db.SaveChangesAsync();
        var service = new AgileExpirationService(db, PartialUpdateSqlFixture.Audit(db), Tasks(db, requester));
        await service.DiscoverDueAsync(DateTimeOffset.UtcNow);
        var expiry = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal(UseCaseHttpStatus.BadRequest,
            (await service.ExtendAsync(expiry.PublicId, new(oldEnd.AddDays(2), new string('x', 4001)))).Status);
        Assert.Empty(await db.AccessChangeEntitySnapshots.ToArrayAsync());
        var response = await service.ExtendAsync(expiry.PublicId, new(oldEnd.AddDays(2), new string('x', 4000)));
        Assert.True((int)response.Status < 400);
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)] [InlineData(true)]
    public async Task AgileRenewalRetainsKnownDestinationsWhileAnotherSourceIsNotEffective(bool configurationChange)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, _) = await ActorsAsync(db);
        var (person, _, role, _) = await AgileAuthoritySourceAsync(db);
        var configuration = await db.AgileStructureRoleConfigurations.SingleAsync();
        var end = DateTimeOffset.UtcNow.AddMinutes(-1); role.ValidTo = configuration.ValidTo = end;
        var permissions = await TemporalAssignmentSqlCatalog.AddPermissionsAsync(db, 1);
        db.AddRange(new BusinessApplicationConnector { BusinessApplicationId = permissions[0].BusinessApplicationId, ConnectorId = permissions[0].ConnectorId },
            new AgileStructureRoleTechnicalPermission { AgileStructureRoleConfigurationId = configuration.Id, TechnicalPermissionId = permissions[0].Id });
        await db.SaveChangesAsync();
        var type = configurationChange ? nameof(AgileStructureRoleConfiguration) : nameof(AgileRole);
        var service = new AgileExpirationService(db, PartialUpdateSqlFixture.Audit(db), Tasks(db, requester));
        await service.DiscoverDueAsync(DateTimeOffset.UtcNow);
        var expiry = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType.StartsWith("AgileExpiration:" + type + ":"));
        expiry.Status = ExecutionQueueStatuses.Failed; await db.SaveChangesAsync();
        var response = await service.ExtendAsync(expiry.PublicId, new(DateTimeOffset.UtcNow.AddDays(2), "Renovar la fuente"));
        var receipt = Assert.IsType<GovernedUpdateReceipt>(response.Value);
        var proposal = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == receipt.ReconciliationTaskId);
        Assert.Equal(new[] { permissions[0].Id }, PolicyAccessReconciliationCheckpoint.Read(proposal.ResultJson)!
            .PersonScopes[person.Id].GrantTechnicalPermissionIds);
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AgileExtensionRejectionKeepsItsSourceAndItsOriginalExpiry()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver) = await ActorsAsync(db);
        var (_, _, role, row) = await AgileAuthoritySourceAsync(db); var end = DateTimeOffset.UtcNow.AddDays(2);
        role.ValidTo = end; row.StartDate = null;
        db.Add(new ActionGovernancePolicy { Code = "EXTEND", Name = "Prórroga", EntityType = nameof(AgileRole),
            OperationType = ExecutionOperationTypes.UpdateAttributes, Status = "Active", ExecutionMode = ActionExecutionModes.Governed,
            RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = approver.PublicId }] });
        await db.SaveChangesAsync();
        var service = new AgileExpirationService(db, PartialUpdateSqlFixture.Audit(db), Tasks(db, requester));
        await service.DiscoverDueAsync(DateTimeOffset.UtcNow); var expiry = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal(OperationReasonMode.Required, await service.ResolveExtensionReasonModeAsync(expiry, default));
        Assert.Equal(UseCaseHttpStatus.BadRequest,
            (await service.ExtendAsync(expiry.PublicId, new(end.AddDays(2), null))).Status);
        Assert.Empty(await db.AccessChangeEntitySnapshots.ToArrayAsync());
        var receipt = Assert.IsType<GovernedUpdateReceipt>((await service.ExtendAsync(expiry.PublicId, new(end.AddDays(2), "Ampliar"))).Value);
        var flow = await db.ApprovalWorkflows.SingleAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, approver).RejectAsync(receipt.ReconciliationTaskId, new("No ampliar", flow.PublicId))).Status);
        db.ChangeTracker.Clear();
        Assert.Equal(end, (await db.AgileRoles.SingleAsync()).ValidTo);
        Assert.Equal(ExecutionQueueStatuses.Scheduled, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == expiry.Id)).Status);
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        Assert.Equal(1, await db.ExecutionQueueItems.CountAsync(x => x.RequestSource == "SATAxis.AgileExpiration"));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AgileExtensionAuditFailureRollsBackItsProposalAndKeepsTheCalendar()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, _) = await ActorsAsync(db);
        var (_, _, role, row) = await AgileAuthoritySourceAsync(db); var end = DateTimeOffset.UtcNow.AddDays(2);
        role.ValidTo = end; row.StartDate = null; await db.SaveChangesAsync();
        await new AgileExpirationService(db).DiscoverDueAsync(DateTimeOffset.UtcNow);
        var expiry = await db.ExecutionQueueItems.SingleAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => new AgileExpirationService(db, new FailingExtensionAudit(), Tasks(db, requester))
            .ExtendAsync(expiry.PublicId, new(end.AddDays(2), "Fallo al auditar")));
        await using var check = fixture.CreateContext();
        Assert.Equal(end, (await check.AgileRoles.SingleAsync()).ValidTo);
        Assert.Equal(ExecutionQueueStatuses.Scheduled, (await check.ExecutionQueueItems.SingleAsync()).Status);
        Assert.Empty(await check.AccessChangeEntitySnapshots.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AgileExtensionDoesNotOverwriteAChangedBusinessDefinition()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, _) = await ActorsAsync(db);
        var (_, _, _, assignment) = await AgileAuthoritySourceAsync(db); var end = DateTimeOffset.UtcNow.AddDays(2);
        assignment.EndDate = end; assignment.StartDate = null; assignment.AssignmentMode = "Temporal"; await db.SaveChangesAsync();
        var service = new AgileExpirationService(db, PartialUpdateSqlFixture.Audit(db), Tasks(db, requester));
        await service.DiscoverDueAsync(DateTimeOffset.UtcNow);
        var expiry = await db.ExecutionQueueItems.SingleAsync();
        var receipt = Assert.IsType<GovernedUpdateReceipt>((await service.ExtendAsync(expiry.PublicId, new(end.AddDays(2), "Ampliar"))).Value);
        var proposal = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == receipt.ReconciliationTaskId);
        proposal.Status = ExecutionQueueStatuses.Running; assignment.StartDate = DateTimeOffset.UtcNow.AddDays(-2);
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => new AgileEnterpriseService(db, Tasks(db, requester)).ApplyAssignmentPlanAsync(assignment.Id, proposal.Id));
        db.ChangeTracker.Clear(); Assert.Equal(end, (await db.PersonAgileRoleAssignments.SingleAsync()).EndDate);
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("AgileTribe")] [InlineData("AgileSquad")] [InlineData("AgileRole")]
    [InlineData("AgileStructureRoleConfiguration")] [InlineData("PersonAgileRoleAssignment")]
    public async Task AgileExtensionWaitsForItsAttributeApprovalAndReschedulesOnlyAfterApplication(string sourceType)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver) = await ActorsAsync(db);
        var (person, _, role, assignment) = await AgileAuthoritySourceAsync(db);
        var oldEnd = DateTimeOffset.UtcNow.AddDays(2); var newEnd = oldEnd.AddDays(3);
        var source = await ExtensionSourceAsync(db, sourceType, role, assignment, oldEnd);
        var permissions = await TemporalAssignmentSqlCatalog.AddPermissionsAsync(db, 2);
        db.Add(new BusinessApplicationConnector { BusinessApplicationId = permissions[0].BusinessApplicationId,
            ConnectorId = permissions[0].ConnectorId });
        var configuration = await db.AgileStructureRoleConfigurations.SingleAsync();
        db.Add(new AgileStructureRoleTechnicalPermission { AgileStructureRoleConfigurationId = configuration.Id,
            TechnicalPermissionId = permissions[0].Id });
        var authority = ModelBusinessActionScopes.Resolve(new(sourceType, ExecutionOperationTypes.UpdateAttributes), structureType: "Chapter");
        db.Add(new ActionGovernancePolicy { Code = "EXTEND", Name = "Prorrogar con aprobación", EntityType = authority.EntityType,
            OperationType = authority.OperationType, Status = "Active", ExecutionMode = ActionExecutionModes.Governed,
            RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = approver.PublicId }] });
        await db.SaveChangesAsync();
        var service = new AgileExpirationService(db, PartialUpdateSqlFixture.Audit(db), Tasks(db, requester));
        await service.DiscoverDueAsync(DateTimeOffset.UtcNow);
        var expiry = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType.StartsWith("AgileExpiration:" + sourceType + ":") && x.EntityId == source.Id);
        var receipt = Assert.IsType<GovernedUpdateReceipt>((await service.ExtendAsync(expiry.PublicId, new(newEnd, "Extender el período"))).Value);
        Assert.False(receipt.Saved); Assert.NotNull(receipt.Task);
        Assert.Equal(oldEnd, await ExtensionEndAsync(db, sourceType, source.Id));
        Assert.Equal(ExecutionQueueStatuses.Scheduled, (await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == expiry.Id)).Status);
        var proposal = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == receipt.ReconciliationTaskId);
        var flow = await db.ApprovalWorkflows.SingleAsync();
        Assert.NotNull(PolicyAccessReconciliationCheckpoint.Read(proposal.ResultJson));
        Assert.Equal(new[] { permissions[0].Id }, PolicyAccessReconciliationCheckpoint.Read(proposal.ResultJson)!
            .PersonScopes[person.Id].GrantTechnicalPermissionIds);
        Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, approver).ApproveAsync(proposal.PublicId, new("Apruebo", flow.PublicId))).Status);
        db.ChangeTracker.Clear();
        proposal = await db.ExecutionQueueItems.SingleAsync(x => x.Id == proposal.Id);
        proposal.Status = ExecutionQueueStatuses.Running; proposal.Attempts = 1; await db.SaveChangesAsync();
        if (sourceType == nameof(PersonAgileRoleAssignment))
        {
            var current = await db.PersonAgileRoleAssignments.SingleAsync(x => x.Id == assignment.Id);
            current.DerivedTechnicalPermissionCount = 2; await db.SaveChangesAsync();
        }
        var snapshot = await db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync(x => x.ExecutionQueueItemId == proposal.Id);
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            if (sourceType == nameof(PersonAgileRoleAssignment))
                Assert.Equal(UseCaseHttpStatus.Ok, (await new AgileEnterpriseService(db, Tasks(db, requester))
                    .ApplyAssignmentPlanAsync(source.Id, proposal.Id)).Status);
            else
            {
                var impact = RemovalImpact(db, requester);
                if (sourceType == nameof(AgileRole)) await impact.ApplyAgileRoleChangeByInternalIdAsync(source.Id, snapshot.AfterJson, proposal.Id);
                else if (sourceType == nameof(AgileStructureRoleConfiguration))
                    await impact.ApplyAgileStructureRoleConfigurationChangeByInternalIdAsync(source.Id, snapshot.AfterJson, proposal.Id);
                else await impact.ApplyAgileStructureChangeByInternalIdAsync(sourceType == nameof(AgileTribe) ? "Tribe" : "Squad",
                    source.Id, snapshot.AfterJson, proposal.Id);
            }
            await using var heartbeat = fixture.CreateContext(); using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await heartbeat.Database.OpenConnectionAsync(timeout.Token);
            await using var command = heartbeat.Database.GetDbConnection().CreateCommand();
            command.CommandTimeout = 5;
            command.CommandText = "SET LOCK_TIMEOUT 3000; UPDATE sataxis.ExecutionQueueItem SET LastHeartbeatAt=SYSDATETIMEOFFSET(),ProgressPercent=66 WHERE Id=@id AND Status=N'Running';";
            var id = command.CreateParameter(); id.ParameterName = "@id"; id.Value = proposal.Id; command.Parameters.Add(id);
            try { Assert.Equal(1, await command.ExecuteNonQueryAsync(timeout.Token)); }
            catch (Exception error) { throw new Xunit.Sdk.XunitException("La prórroga bloqueó el progreso del Worker: " + error.Message); }
            await transaction.CommitAsync();
        });
        db.ChangeTracker.Clear();
        Assert.Equal(newEnd, await ExtensionEndAsync(db, sourceType, source.Id));
        Assert.Equal(ExecutionQueueStatuses.Cancelled, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == expiry.Id)).Status);
        Assert.Equal(newEnd, (await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == $"AgileExpiration:{sourceType}:{newEnd.UtcTicks}"
            && x.EntityId == source.Id)).AvailableAt);
        Assert.NotNull((await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == proposal.Id)).AppliedAt);
        Assert.Single(await db.ApprovalWorkflowDecisions.ToArrayAsync());
        Assert.Contains(await db.AuditLogs.ToArrayAsync(), x => x.Action == "RequestValidityExtension");
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
        Assert.Equal(person.Id, assignment.PersonId);
    }

    private static async Task<PublicEntity> ExtensionSourceAsync(SataxisDbContext db, string type, AgileRole role,
        PersonAgileRoleAssignment assignment, DateTimeOffset end)
    {
        if (type == nameof(AgileRole)) { role.ValidTo = end; return role; }
        if (type == nameof(PersonAgileRoleAssignment)) { assignment.EndDate = end; assignment.AssignmentMode = "Temporal"; return assignment; }
        var configuration = await db.AgileStructureRoleConfigurations.SingleAsync();
        if (type == nameof(AgileStructureRoleConfiguration)) { configuration.ValidTo = end; return configuration; }
        var owners = Enumerable.Range(1, 3).Select(i => new Person { EmployeeNumber = $"EXT-OWNER-{i}", FirstName = "Responsable",
            LastName = i.ToString(), EmploymentStatus = "Active" }).ToArray();
        db.AddRange(owners); await db.SaveChangesAsync();
        var tribe = new AgileTribe { Code = "EXT-TR", Name = "Tribu", Status = "Activo", TribeOwnerPersonId = owners[0].Id,
            EndDate = type == nameof(AgileTribe) ? end : null };
        db.Add(tribe); await db.SaveChangesAsync();
        PublicEntity source = tribe;
        if (type == nameof(AgileTribe))
        {
            assignment.ChapterId = null; configuration.ChapterId = null;
            assignment.StructureType = configuration.StructureType = "Tribe";
            assignment.TribeId = configuration.TribeId = tribe.Id;
        }
        else
        {
            var squad = new AgileSquad { Code = "EXT-SQ", Name = "Squad", TribeId = tribe.Id, EndDate = end, Status = "Activo",
                ProductOwnerPersonId = owners[1].Id, TechnicalLeadPersonId = owners[2].Id };
            db.Add(squad); await db.SaveChangesAsync(); source = squad;
            assignment.ChapterId = null; configuration.ChapterId = null;
            assignment.StructureType = configuration.StructureType = "Squad";
            assignment.SquadId = configuration.SquadId = squad.Id;
        }
        return source;
    }

    private static Task<DateTimeOffset?> ExtensionEndAsync(SataxisDbContext db, string type, long id) => type switch
    {
        nameof(AgileRole) => db.AgileRoles.AsNoTracking().Where(x => x.Id == id).Select(x => x.ValidTo).SingleAsync(),
        nameof(AgileTribe) => db.AgileTribes.AsNoTracking().Where(x => x.Id == id).Select(x => x.EndDate).SingleAsync(),
        nameof(AgileSquad) => db.AgileSquads.AsNoTracking().Where(x => x.Id == id).Select(x => x.EndDate).SingleAsync(),
        nameof(AgileStructureRoleConfiguration) => db.AgileStructureRoleConfigurations.AsNoTracking().Where(x => x.Id == id).Select(x => x.ValidTo).SingleAsync(),
        _ => db.PersonAgileRoleAssignments.AsNoTracking().Where(x => x.Id == id).Select(x => x.EndDate).SingleAsync()
    };

    private sealed class FailingExtensionAudit : SATAxis.Application.Abstractions.IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId, object? oldValues = null, object? newValues = null,
            string result = "Success", string justification = "", CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null, string? source = null,
            Guid? sysUserPublicIdOverride = null, string? usernameOverride = null)
            => action == "RequestValidityExtension" ? throw new InvalidOperationException("Fallo simulado de auditoría de prórroga.") : Task.CompletedTask;
    }
}
