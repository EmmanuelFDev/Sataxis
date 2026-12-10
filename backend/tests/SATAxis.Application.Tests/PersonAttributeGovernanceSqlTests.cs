using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class PersonAttributeGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task EveryProfileAttributeIsDeferredAndAppliedWithoutAccessReconciliation()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var company = new Company { Code = "C", Name = "Empresa" };
        db.Add(company); await db.SaveChangesAsync();
        var center = new CostCenter { Code = "CC", Name = "Centro", CompanyId = company.Id };
        db.Add(center); await db.SaveChangesAsync();
        var edits = new (string Field, Action<Person> Edit)[]
        {
            ("employeeNumber", p => p.EmployeeNumber += "N"), ("firstName", p => p.FirstName = "Nuevo"),
            ("lastName", p => p.LastName = "Apellido nuevo"), ("email", p => p.Email = "nuevo@example.invalid"),
            ("documentNumber", p => p.DocumentNumber = "DOC"), ("employmentType", p => p.EmploymentType = "Contractor"),
            ("employmentStatus", p => p.EmploymentStatus = "Inactivo"),
            ("hireDate", p => p.HireDate = DateTimeOffset.UtcNow.AddDays(-2)),
            ("terminationDate", p => p.TerminationDate = DateTimeOffset.UtcNow.AddDays(10)),
            ("companyId", p => p.CompanyId = null), ("costCenterId", p => p.CostCenterId = center.Id),
            ("notes", p => p.Notes = "Nota nueva")
        };
        for (var index = 0; index < edits.Length; index++)
        {
            var person = NewPerson("P" + index); person.CompanyId = company.Id;
            // Un alias del mismo estado cambia la ficha sin iniciar otro ciclo de vida.
            person.EmploymentStatus = "Inactive"; db.Add(person); await db.SaveChangesAsync();
            var original = await db.Persons.AsNoTracking().SingleAsync(x => x.Id == person.Id);
            var proposed = Copy(original); edits[index].Edit(proposed);
            var reason = $"Se actualiza {edits[index].Field} para comprobar la procedencia del Motivo.";
            var result = await Tasks(db).UpdatePersonByInternalIdAsync(person.Id, proposed,
                requestedProperties: [edits[index].Field], operationReason: reason);
            Assert.Equal(UseCaseHttpStatus.Accepted, result.Status);
            var receipt = Assert.IsType<GovernedUpdateReceipt>(result.Value); Assert.False(receipt.Saved);
            var saved = await db.Persons.AsNoTracking().SingleAsync(x => x.Id == person.Id);
            Assert.Equal(original.RowVersion, saved.RowVersion);
            var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == receipt.ReconciliationTaskId);
            Assert.Equal(ExecutionQueueTypes.FormalOrganizationLifecycle, task.JobType);
            Assert.Equal(ExecutionOperationTypes.UpdateAttributes, task.OperationType);
            using (var payload = JsonDocument.Parse(task.PayloadJson)) Assert.Empty(payload.RootElement.GetProperty("personIds").EnumerateArray());
            task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
            await Formal(db).ApplyPersonProfileByInternalTaskIdAsync(task.Id);
            db.ChangeTracker.Clear(); saved = await db.Persons.SingleAsync(x => x.Id == person.Id);
            Assert.Equal(Definition(proposed), Definition(saved));
            var appliedAudit = await db.AuditLogs.SingleAsync(x => x.TargetEntityPublicId == person.PublicId
                && x.Action == ExecutionOperationTypes.UpdateAttributes);
            Assert.Equal(reason, appliedAudit.Justification);
            using (var context = JsonDocument.Parse(appliedAudit.OperationReasonContextJson))
                Assert.Equal(task.PublicId.ToString(), context.RootElement.GetProperty("originTaskId").GetString());
            var version = saved.RowVersion.ToArray();
            await Formal(db).ApplyPersonProfileByInternalTaskIdAsync(task.Id);
            Assert.Equal(version, (await db.Persons.AsNoTracking().SingleAsync(x => x.Id == person.Id)).RowVersion);
            task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id); task.Status = ExecutionQueueStatuses.Completed; await db.SaveChangesAsync();
        }
        Assert.Equal(edits.Length, await db.ExecutionQueueItems.CountAsync());
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
        Assert.Equal(edits.Length, await db.AccessChangeEntitySnapshots.CountAsync(x => x.AppliedAt != null));
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ProfileAndStateKeepIndependentApprovalsAndNeverApplyPartially(bool activate)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver, person) = await SeedAsync(db, activate);
        var original = Copy(person); var input = Copy(person); input.FirstName = "Aprobado"; input.Email = "aprobado@example.invalid";
        input.EmploymentStatus = activate ? "Active" : "Inactive";
        const string reason = "Se ajusta el estado de la Identidad con aprobación.";
        var pending = await Tasks(db, requester).UpdatePersonByInternalIdAsync(person.Id, input, operationReason: reason,
            canManageLinkedUser: true);
        Assert.Equal(UseCaseHttpStatus.Accepted, pending.Status);
        var task = await db.ExecutionQueueItems.SingleAsync(); var flows = await db.ApprovalWorkflows.OrderBy(x => x.OperationType).ToArrayAsync();
        Assert.Equal(2, flows.Length);
        Assert.Equal(2, await db.UserNotifications.CountAsync(x => x.RecipientSysUserId == approver.Id));
        var decisions = Tasks(db, approver);
        Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.ApproveAsync(task.PublicId, new("Primer alcance", flows[0].PublicId))).Status);
        Assert.Equal(original.RowVersion, (await db.Persons.AsNoTracking().SingleAsync()).RowVersion);
        // El aplicador vuelve a comprobar los flujos aunque alguien haya despachado mal la cola.
        await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyStateAsync(db, task, activate));
        db.ChangeTracker.Clear();
        Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.ApproveAsync(task.PublicId, new("Segundo alcance", flows[1].PublicId))).Status);
        Assert.Equal(2, await db.ApprovalWorkflowDecisions.CountAsync(x => x.SysUserId == approver.Id));
        await ApplyStateAsync(db, task, activate);
        db.ChangeTracker.Clear(); var saved = await db.Persons.SingleAsync();
        Assert.Equal("Aprobado", saved.FirstName); Assert.Equal(input.EmploymentStatus, saved.EmploymentStatus);
        var appliedAudit = await db.AuditLogs.SingleAsync(x => x.TargetEntityPublicId == person.PublicId
            && x.Action == (activate ? ExecutionOperationTypes.Activate : ExecutionOperationTypes.Deactivate));
        Assert.Equal(reason, appliedAudit.Justification);
        using (var context = JsonDocument.Parse(appliedAudit.OperationReasonContextJson))
        {
            Assert.Equal("HumanReused", context.RootElement.GetProperty("origin").GetString());
            Assert.Equal(task.PublicId.ToString(), context.RootElement.GetProperty("originTaskId").GetString());
        }
        var linked = await db.SysUsers.SingleAsync(x => x.PersonId == saved.Id);
        Assert.Equal("Aprobado Prueba", linked.DisplayName); Assert.Equal(input.Email, linked.Email);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RejectionPreservesThePreviousVoteAndRejectsTheWholePersonProposal()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver, person) = await SeedAsync(db, false);
        var input = Copy(person); input.Notes = "No aplicar"; input.EmploymentStatus = "Inactive";
        var requested = await Tasks(db, requester).UpdatePersonByInternalIdAsync(person.Id, input,
            operationReason: "Validar la propuesta gobernada de Identidad", canManageLinkedUser: true);
        Assert.Equal(UseCaseHttpStatus.Accepted, requested.Status);
        var task = await db.ExecutionQueueItems.SingleAsync(); var first = await db.ApprovalWorkflows.FirstAsync();
        var decisions = Tasks(db, approver);
        Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.ApproveAsync(task.PublicId, new("Un alcance", first.PublicId))).Status);
        Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.RejectAsync(task.PublicId, new("Rechazo el cambio completo"))).Status);
        db.ChangeTracker.Clear();
        Assert.Equal(new[] { "Approved", "Rejected" }, await db.ApprovalWorkflows.OrderBy(x => x.Status).Select(x => x.Status).ToArrayAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyStateAsync(db, task, false));
        Assert.Equal(person.RowVersion, (await db.Persons.AsNoTracking().SingleAsync()).RowVersion);
        Assert.Null((await db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync()).AppliedAt);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ImmediateAttributesAreAuditedAndNoOpOrPendingProposalCannotCreateAnotherChange()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var person = NewPerson("I"); db.Add(person); await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db).UpdatePersonByInternalIdAsync(person.Id, Copy(person))).Status);
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        await ExplicitGovernanceTestPolicies.ImmediateAsync(db, nameof(Person));
        var input = Copy(person); input.Notes = "Directo explícito";
        Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db).UpdatePersonByInternalIdAsync(person.Id, input)).Status);
        Assert.Contains(await db.AuditLogs.ToArrayAsync(), x => x.TargetEntityType == nameof(Person) && x.Action == "Update");
        foreach (var policy in await db.ActionGovernancePolicies.ToListAsync())
            policy.Status = GovernancePolicyStatuses.Inactive;
        await db.SaveChangesAsync();
        person = await db.Persons.AsNoTracking().SingleAsync(); input = Copy(person); input.FirstName = "Pendiente";
        Assert.Equal(UseCaseHttpStatus.Accepted, (await Tasks(db).UpdatePersonByInternalIdAsync(person.Id, input)).Status);
        input.Notes = "No reemplazar propuesta";
        Assert.Equal(UseCaseHttpStatus.Conflict, (await Tasks(db).UpdatePersonByInternalIdAsync(person.Id, input)).Status);
        Assert.Single(await db.ExecutionQueueItems.ToArrayAsync());
    }

    private static Person NewPerson(string number) => new() { EmployeeNumber = number, FirstName = "Original", LastName = "Prueba",
        Email = "original@example.invalid", EmploymentType = "Employee", EmploymentStatus = "Active", Notes = "" };

    private static Person Copy(Person person, byte[]? version = null) => new()
    {
        EmployeeNumber = person.EmployeeNumber, FirstName = person.FirstName, LastName = person.LastName, Email = person.Email,
        DocumentNumber = person.DocumentNumber, EmploymentType = person.EmploymentType, EmploymentStatus = person.EmploymentStatus,
        HireDate = person.HireDate, TerminationDate = person.TerminationDate, CompanyId = person.CompanyId, CostCenterId = person.CostCenterId,
        Notes = person.Notes, RowVersion = version ?? person.RowVersion.ToArray()
    };

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("", "Inactive", ExecutionOperationTypes.Deactivate)]
    [InlineData("Activo", "Inactive", ExecutionOperationTypes.Deactivate)]
    [InlineData("Inactive", "Active", ExecutionOperationTypes.Activate)]
    [InlineData("Inactive", "Inactivo", ExecutionOperationTypes.UpdateAttributes)]
    [InlineData("Inactive", "Suspended", ExecutionOperationTypes.Deactivate)]
    public async Task StatusClassificationPreservesTheExistingActiveAliasesAndSeparatesInactiveAttributes(string before, string after, string operation)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var person = NewPerson("ESTADO"); person.EmploymentStatus = before;
        db.Add(person); await db.SaveChangesAsync(); var input = Copy(person); input.EmploymentStatus = after;
        Assert.Equal(UseCaseHttpStatus.Accepted, (await Tasks(db).UpdatePersonByInternalIdAsync(person.Id, input)).Status);
        var task = await db.ExecutionQueueItems.SingleAsync(); Assert.Equal(operation, task.OperationType);
        using var payload = JsonDocument.Parse(task.PayloadJson);
        Assert.Equal(new[] { operation }, payload.RootElement.GetProperty("operationTypes").EnumerateArray().Select(x => x.GetString()));
    }

    private static string Definition(Person person) => JsonSerializer.Serialize(new
    {
        person.EmployeeNumber, person.FirstName, person.LastName, person.Email, person.DocumentNumber, person.EmploymentType,
        person.EmploymentStatus, person.HireDate, person.TerminationDate, person.CompanyId, person.CostCenterId, person.Notes
    });

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TerminationDateAndStatusAreAppliedTogetherAfterApproval(bool wasActive)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, person) = await SeedAsync(db, activate: !wasActive);
        if (!wasActive)
        {
            db.Add(new ActionGovernancePolicy { Code = "EGRESO", Name = "Aprobar el egreso de una Identidad inactiva",
                EntityType = nameof(Person), OperationType = ExecutionOperationTypes.Deactivate,
                ExecutionMode = "Governed", Status = "Active", RequiredApprovalCount = 1,
                ApprovalLevels = [new() { UserId = approver.PublicId }] });
            await db.SaveChangesAsync();
        }
        var proposed = Copy(person);
        proposed.EmploymentStatus = "Terminated";
        var service = Tasks(db, requester);
        Assert.Equal(UseCaseHttpStatus.BadRequest, (await service.UpdatePersonByInternalIdAsync(person.Id, proposed)).Status);
        proposed.TerminationDate = DateTimeOffset.UtcNow.AddDays(1);
        Assert.Equal(UseCaseHttpStatus.BadRequest, (await service.UpdatePersonByInternalIdAsync(person.Id, proposed)).Status);
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());

        proposed.TerminationDate = DateTimeOffset.UtcNow.AddDays(-1);
        var pending = await service.UpdatePersonByInternalIdAsync(person.Id, proposed, requestedProperties: ["employmentStatus", "terminationDate"],
            operationReason: "Egreso de la Identidad", linkedUserAction: ExecutionOperationTypes.Deactivate,
            canManageLinkedUser: true);
        Assert.Equal(UseCaseHttpStatus.Accepted, pending.Status);
        var job = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal(ExecutionOperationTypes.Deactivate, job.OperationType);
        var before = await db.Persons.AsNoTracking().SingleAsync();
        Assert.Equal(person.EmploymentStatus, before.EmploymentStatus);
        Assert.Null(before.TerminationDate);
        Assert.Equal(person.RowVersion, before.RowVersion);
        var flows = await db.ApprovalWorkflows.AsNoTracking().OrderBy(x => x.OperationType).ToArrayAsync();
        Assert.Equal(2, flows.Length);
        foreach (var flow in flows)
            Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, approver).ApproveAsync(job.PublicId, new("Aprobado", flow.PublicId))).Status);
        db.ChangeTracker.Clear();
        var claimed = await db.ExecutionQueueItems.SingleAsync(item => item.Id == job.Id);
        claimed.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();

        Assert.Equal(ExecutionQueueTypes.AgilePersonLifecycle, job.JobType);
        await ApplyStateAsync(db, job, activate: false);

        db.ChangeTracker.Clear();
        var applied = await db.Persons.SingleAsync();
        Assert.Equal("Terminated", applied.EmploymentStatus);
        Assert.Equal(proposed.TerminationDate, applied.TerminationDate);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PersonCatalogMatchesOnlyEquivalentEmploymentStatusesAndSortsByTheirLabels()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var values = new[] { "Inactive", "Baja", "Terminated", "Leave", "Suspended", "Activo", "Inactive-extra" };
        db.AddRange(values.Select((status, index) =>
        {
            var person = NewPerson($"FILTER-{index}");
            person.EmploymentStatus = status;
            return person;
        }));
        await db.SaveChangesAsync();
        var catalog = new CrudService<Person>(db, PartialUpdateSqlFixture.Audit(db));
        var terminated = await catalog.ListAsync(new(1, 1, null, "status", "asc",
            new Dictionary<string, string> { ["employmentStatus"] = "Terminated" }));
        Assert.Equal(2, terminated.Total);
        Assert.Equal("Baja", Assert.Single(terminated.Items).EmploymentStatus);
        var inactive = await catalog.ListAsync(new(1, 10, null, "status", "asc",
            new Dictionary<string, string> { ["employmentStatus"] = "Inactive" }));
        Assert.Equal("Inactive", Assert.Single(inactive.Items).EmploymentStatus);
        var sorted = await catalog.ListAsync(new(1, 4, null, "status", "asc"));
        Assert.Equal(new[] { "Activo", "Baja", "Terminated", "Inactive-extra" }, sorted.Items.Select(x => x.EmploymentStatus));
    }

    private static async Task<(SysUser Requester, SysUser Approver, Person Person)> SeedAsync(SataxisDbContext db, bool activate)
    {
        var requester = new SysUser { Username = "solicitante", Email = "solicitante@example.invalid" };
        var approver = new SysUser { Username = "aprobador", Email = "aprobador@example.invalid" };
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador" };
        var person = NewPerson("A"); person.EmploymentStatus = activate ? "Inactive" : "Active";
        db.AddRange(requester, approver, role, person); await db.SaveChangesAsync();
        db.AddRange(new SysUserRole { SysUserId = requester.Id, SysRoleId = role.Id }, new SysUserRole { SysUserId = approver.Id, SysRoleId = role.Id },
            new SysUser { Username = "vinculado", PersonId = person.Id, Email = person.Email, DisplayName = person.FullName });
        foreach (var operation in new[] { ExecutionOperationTypes.UpdateAttributes, activate ? ExecutionOperationTypes.Activate : ExecutionOperationTypes.Deactivate })
            db.Add(new ActionGovernancePolicy { Code = operation, Name = operation, EntityType = nameof(Person), OperationType = operation,
                ExecutionMode = "Governed", Status = "Active", RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = approver.PublicId }] });
        await db.SaveChangesAsync(); return (requester, approver, person);
    }

    private static AccessChangeTaskApplicationService Tasks(SataxisDbContext db, SysUser? actor = null) =>
        new(db, actor is null ? PartialUpdateSqlFixture.CurrentUser() : new Actor(actor), audit: PartialUpdateSqlFixture.Audit(db));
    private static FormalOrganizationLifecycleService Formal(SataxisDbContext db, IAuditWriter? audit = null) =>
        new(db, audit ?? PartialUpdateSqlFixture.Audit(db), null!, Tasks(db));

    private static async Task ApplyStateAsync(SataxisDbContext db, ExecutionQueueItem task, bool activate)
    {
        if (activate)
        {
            var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id);
            Assert.Equal(UseCaseHttpStatus.Ok, (await Formal(db).ApplyPersonStateChangeByInternalIdAsync(task.EntityId!.Value, snapshot.AfterJson, task.Id)).Status);
        }
        else
            await new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, null!)
                .ApplyPersonAgileLifecycleByInternalIdAsync(task.EntityId!.Value, "Deactivate", task.Id);
    }

    private sealed class Actor(SysUser user) : ICurrentSysUserService
    {
        public long? SysUserId => user.Id; public Guid? SysUserPublicId => user.PublicId; public string Username => user.Username;
        public IReadOnlyList<string> Roles => [SysRoleCodes.SuperAdministrator]; public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba de gobierno de Identidad"; public string CorrelationId => "persona-atributos";
        public string RequestPath => "/api/persons"; public string HttpMethod => "PUT";
    }
}
