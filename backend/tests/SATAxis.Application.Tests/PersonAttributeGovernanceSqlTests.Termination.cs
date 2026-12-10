using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class PersonAttributeGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("Active")] [InlineData("Inactive")] [InlineData("Suspended")] [InlineData("Leave")]
    public async Task DefinitiveTerminationClosesCurrentAndFutureAssignmentsPreservingHistoryAndRetries(string initialStatus)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var person = await TerminationScenarioAsync(db); person.EmploymentStatus = initialStatus; await db.SaveChangesAsync();
        var history = await db.PersonOrganizationalAssignments.AsNoTracking().SingleAsync(x => x.PersonId == person.Id && x.ValidTo < DateTimeOffset.UtcNow);
        var proposed = Copy(person); proposed.EmploymentStatus = "Terminated"; proposed.TerminationDate = DateTimeOffset.UtcNow.AddDays(-1);
        var response = await Tasks(db).UpdatePersonByInternalIdAsync(person.Id, proposed, operationReason: "Egreso definitivo de prueba");
        Assert.Equal(UseCaseHttpStatus.Accepted, response.Status);
        Assert.Equal(2, await db.PersonOrganizationalAssignments.CountAsync(x => x.PersonId == person.Id && (!x.ValidTo.HasValue || x.ValidTo > DateTimeOffset.UtcNow)));
        var task = await db.ExecutionQueueItems.SingleAsync(); Assert.Equal(ExecutionQueueTypes.AgilePersonLifecycle, task.JobType);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await ApplyStateAsync(db, task, false);
        db.ChangeTracker.Clear();
        var current = await db.Persons.SingleAsync(x => x.Id == person.Id);
        Assert.Equal("Terminated", current.EmploymentStatus);
        Assert.Equal(proposed.TerminationDate, current.TerminationDate);
        await AssertTerminationAssignmentsAsync(db, person.Id, history);
        var audits = await db.AuditLogs.CountAsync();
        await ApplyStateAsync(db, task, false);
        Assert.Equal(audits, await db.AuditLogs.CountAsync());
        Assert.All(await db.AuditLogs.Where(x => x.Action == "EmploymentTermination").ToArrayAsync(), audit =>
            Assert.Equal("Egreso definitivo de prueba", audit.Justification));
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("Inactive")] [InlineData("Suspended")] [InlineData("Leave")]
    public async Task TemporaryUnavailabilityPreservesAssignments(string nextStatus)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var person = await TerminationScenarioAsync(db);
        var versions = await db.PersonOrganizationalAssignments.AsNoTracking().Where(x => x.PersonId == person.Id).OrderBy(x => x.Id)
            .Select(x => Convert.ToBase64String(x.RowVersion)).ToArrayAsync();
        var proposed = Copy(person); proposed.EmploymentStatus = nextStatus;
        Assert.Equal(UseCaseHttpStatus.Accepted, (await Tasks(db).UpdatePersonByInternalIdAsync(person.Id, proposed)).Status);
        var task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await ApplyStateAsync(db, task, false); db.ChangeTracker.Clear();
        Assert.Equal(versions, await db.PersonOrganizationalAssignments.AsNoTracking().Where(x => x.PersonId == person.Id).OrderBy(x => x.Id)
            .Select(x => Convert.ToBase64String(x.RowVersion)).ToArrayAsync());
        Assert.Equal(2, await db.PersonAdditionalLaborRoleAssignments.CountAsync(x => x.PersonId == person.Id && x.Status == "Active"));
        Assert.Equal(2, await db.PersonAgileRoleAssignments.CountAsync(x => x.PersonId == person.Id));
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)] [InlineData(true)]
    public async Task DeletionRetiresTheWholeIdentityIncludingActiveAccountsWithoutLosingHistory(bool withAccount)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var person = await TerminationScenarioAsync(db);
        var history = await db.PersonOrganizationalAssignments.AsNoTracking().SingleAsync(x => x.PersonId == person.Id && x.ValidTo < DateTimeOffset.UtcNow);
        Account? account = null;
        if (withAccount)
        {
            var platform = new TechnicalPlatform { Code = "PL", Name = "Plataforma" }; db.Add(platform); await db.SaveChangesAsync();
            account = new Account { Username = "cuenta", PersonId = person.Id, TechnicalPlatformId = platform.Id, Status = "Active" };
            db.Add(account); await db.SaveChangesAsync();
        }
        var recipients = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
            new AccessGovernancePolicyService(db), PartialUpdateSqlFixture.Audit(db), modelTasks: Tasks(db));
        var lifecycle = new FormalOrganizationLifecycleService(db, PartialUpdateSqlFixture.Audit(db), null!, Tasks(db), recipients);
        var response = await lifecycle.DeletePersonAsync(person.PublicId, operationReason: "Eliminar el agregado de Identidad");
        Assert.True((int)response.Status < 400, System.Text.Json.JsonSerializer.Serialize(response.Value));
        Assert.False((await db.Persons.AsNoTracking().SingleAsync(x => x.Id == person.Id)).IsDeleted);
        var task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await lifecycle.ApplyDeletePersonByInternalIdAsync(person.Id, task.Id)).Status);
        db.ChangeTracker.Clear();
        var deleted = await db.Persons.IgnoreQueryFilters().SingleAsync(x => x.Id == person.Id);
        Assert.True(deleted.IsDeleted); Assert.Equal("Active", deleted.EmploymentStatus);
        await AssertTerminationAssignmentsAsync(db, person.Id, history);
        if (account is not null) Assert.True((await db.Accounts.IgnoreQueryFilters().SingleAsync(x => x.Id == account.Id)).IsDeleted);
        var audits = await db.AuditLogs.CountAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await lifecycle.ApplyDeletePersonByInternalIdAsync(person.Id, task.Id)).Status);
        Assert.Equal(audits, await db.AuditLogs.CountAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task IdentityDeletionRequiresEveryIncludedAccountApprovalBeforeChangingAnything()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, person) = await SeedAsync(db, activate: false);
        var platform = new TechnicalPlatform { Code = "PL", Name = "Plataforma" }; db.Add(platform); await db.SaveChangesAsync();
        var account = new Account { Username = "cuenta", PersonId = person.Id, TechnicalPlatformId = platform.Id, Status = "Active" };
        db.Add(account);
        foreach (var operation in new[] { ExecutionOperationTypes.Delete, ExecutionOperationTypes.Deactivate })
            db.Add(new ActionGovernancePolicy { Code = "Cuenta-" + operation, Name = "Aprobar " + operation,
                EntityType = nameof(Account), OperationType = operation, ExecutionMode = "Governed", Status = "Active",
                RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = approver.PublicId }] });
        await db.SaveChangesAsync();
        var recipients = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
            new AccessGovernancePolicyService(db), PartialUpdateSqlFixture.Audit(db), modelTasks: Tasks(db, requester));
        var lifecycle = new FormalOrganizationLifecycleService(db, PartialUpdateSqlFixture.Audit(db), null!, Tasks(db, requester), recipients);
        var response = await lifecycle.DeletePersonAsync(person.PublicId, operationReason: "Eliminar con aprobación de Cuentas",
            linkedUserAction: ExecutionOperationTypes.Deactivate, canManageLinkedUser: true);
        Assert.Equal(UseCaseHttpStatus.Created, response.Status);
        var root = await db.ExecutionQueueItems.SingleAsync();
        var flows = await db.ApprovalWorkflows.OrderBy(x => x.OperationType).ToArrayAsync();
        Assert.Equal(2, flows.Length);
        Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, approver).ApproveAsync(root.PublicId, new("Primer alcance", flows[0].PublicId))).Status);
        Assert.False(await ModelChangeApprovalGate.IsSatisfiedAsync(db, root, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => lifecycle.ApplyDeletePersonByInternalIdAsync(person.Id, root.Id));
        db.ChangeTracker.Clear();
        Assert.False((await db.Persons.SingleAsync(x => x.Id == person.Id)).IsDeleted);
        var unchanged = await db.Accounts.SingleAsync(x => x.Id == account.Id);
        Assert.False(unchanged.IsDeleted); Assert.Equal("Active", unchanged.Status);
        Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, approver).ApproveAsync(root.PublicId, new("Segundo alcance", flows[1].PublicId))).Status);
        root = await db.ExecutionQueueItems.SingleAsync(x => x.Id == root.Id);
        Assert.True(await ModelChangeApprovalGate.IsSatisfiedAsync(db, root, default));
        Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, requester).ApplyNowAsync(new([root.PublicId]))).Status);
        var claim = await new ExecutionQueueService(db).ClaimNextAsync("worker-aprobaciones", TimeSpan.FromMinutes(5));
        Assert.NotNull(claim); Assert.Equal(root.Id, claim.Id);
        Assert.Equal(UseCaseHttpStatus.Ok, (await lifecycle.ApplyDeletePersonByInternalIdAsync(person.Id, root.Id)).Status);
        Assert.True((await db.Accounts.IgnoreQueryFilters().SingleAsync(x => x.Id == account.Id)).IsDeleted);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConcurrentAssignmentChangeBlocksTerminationWithoutApplyingPartOfTheAggregate()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var person = await TerminationScenarioAsync(db);
        var proposed = Copy(person); proposed.EmploymentStatus = "Terminated"; proposed.TerminationDate = DateTimeOffset.UtcNow.AddDays(-1);
        await Tasks(db).UpdatePersonByInternalIdAsync(person.Id, proposed);
        var task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await using (var other = fixture.CreateContext())
        {
            var row = await other.PersonAdditionalLaborRoleAssignments.FirstAsync(x => x.PersonId == person.Id);
            row.Notes = "Cambio concurrente"; await other.SaveChangesAsync();
        }
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => ApplyStateAsync(db, task, false));
        db.ChangeTracker.Clear();
        Assert.Equal("Active", (await db.Persons.SingleAsync(x => x.Id == person.Id)).EmploymentStatus);
        Assert.Equal(2, await db.PersonOrganizationalAssignments.CountAsync(x => x.PersonId == person.Id && (!x.ValidTo.HasValue || x.ValidTo > DateTimeOffset.UtcNow)));
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        Assert.Empty(await db.AuditLogs.Where(x => x.Action == "EmploymentTermination").ToArrayAsync());
    }

    private static async Task<Person> TerminationScenarioAsync(SataxisDbContext db)
    {
        var person = NewPerson("EGRESO"); var other = NewPerson("AJENA");
        var type = new OrganizationUnitType { Code = "T", Name = "Tipo" };
        var position = new Position { Code = "P", Name = "Puesto" }; var role = new LaborRole { Code = "R", Name = "Rol" };
        var agileRole = new AgileRole { Code = "A", Name = "Agile" }; var chapter = new AgileChapter { Code = "CH", Name = "Chapter" };
        db.AddRange(person, other, type, position, role, agileRole, chapter); await db.SaveChangesAsync();
        var unit = new OrganizationUnit { Code = "U", Name = "Unidad", OrganizationUnitTypeId = type.Id }; db.Add(unit); await db.SaveChangesAsync();
        var pair = new OrganizationUnitPosition { OrganizationUnitId = unit.Id, PositionId = position.Id }; db.Add(pair); await db.SaveChangesAsync();
        var now = DateTimeOffset.UtcNow;
        foreach (var start in new[] { now.AddDays(-2), now.AddDays(2) })
        {
            DateTimeOffset? end = start < now ? now.AddDays(1) : null;
            db.Add(new PersonOrganizationalAssignment { PersonId = person.Id, OrganizationUnitPositionId = pair.Id, ValidFrom = start, ValidTo = end });
            db.Add(new PersonAdditionalLaborRoleAssignment { PersonId = person.Id, LaborRoleId = role.Id, ValidFrom = start, ValidTo = end });
            db.Add(new PersonAgileRoleAssignment { PersonId = person.Id, AgileRoleId = agileRole.Id, ChapterId = chapter.Id,
                StructureType = "Chapter", StartDate = start, EndDate = end });
        }
        db.Add(new PersonOrganizationalAssignment { PersonId = person.Id, OrganizationUnitPositionId = pair.Id,
            ValidFrom = now.AddDays(-10), ValidTo = now.AddDays(-5), ClosureReason = PersonOrganizationalAssignmentClosureReasons.ManualClosure });
        db.Add(new PersonOrganizationalAssignment { PersonId = other.Id, OrganizationUnitPositionId = pair.Id, ValidFrom = now.AddDays(-2) });
        await db.SaveChangesAsync(); return person;
    }

    private static async Task AssertTerminationAssignmentsAsync(SataxisDbContext db, long personId, PersonOrganizationalAssignment history)
    {
        var now = DateTimeOffset.UtcNow;
        Assert.Empty(await db.PersonOrganizationalAssignments.IgnoreQueryFilters().Where(x => x.PersonId == personId
            && !x.IsDeleted && (!x.ValidTo.HasValue || x.ValidTo > now)).ToArrayAsync());
        Assert.Single(await db.PersonOrganizationalAssignments.IgnoreQueryFilters().Where(x => x.PersonId == personId && x.IsDeleted).ToArrayAsync());
        var savedHistory = await db.PersonOrganizationalAssignments.IgnoreQueryFilters().SingleAsync(x => x.Id == history.Id);
        Assert.Equal(history.RowVersion, savedHistory.RowVersion); Assert.Equal(history.ValidTo, savedHistory.ValidTo);
        Assert.Empty(await db.PersonAdditionalLaborRoleAssignments.IgnoreQueryFilters().Where(x => x.PersonId == personId && !x.IsDeleted
            && x.Status == "Active" && (!x.ValidTo.HasValue || x.ValidTo > now)).ToArrayAsync());
        Assert.All(await db.PersonAgileRoleAssignments.IgnoreQueryFilters().Where(x => x.PersonId == personId).ToArrayAsync(), x =>
        { Assert.True(x.IsDeleted); Assert.Equal("Removido", x.Status); Assert.NotNull(x.RemovalCompletedAt); });
        Assert.Single(await db.PersonOrganizationalAssignments.Where(x => x.PersonId != personId && x.ValidTo == null).ToArrayAsync());
    }
}
