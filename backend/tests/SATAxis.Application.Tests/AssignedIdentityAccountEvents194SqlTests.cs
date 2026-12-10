using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;
using Xunit.Abstractions;

namespace SATAxis.Application.Tests;

public sealed partial class AssignedIdentityAccountEvents194SqlTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> StateVariants194()
    {
        foreach (var entity in new[] { "Person", "Account" })
            foreach (var activating in new[] { false, true })
                foreach (var governed in new[] { false, true }) yield return [entity, activating, governed];
    }

    [LiveSqlServerTheory, MemberData(nameof(StateVariants194)), Trait("Category", "LiveConnector")]
    public async Task AssignedIdentityAccountStateEvents194KeepTheirOwnCauseAndTheOtherReceiver(string entity, bool activating, bool governed)
        => await VerifyAssignedIdentityAccountStateEvents194Async(entity, activating, governed, false);

    private async Task VerifyAssignedIdentityAccountStateEvents194Async(string entity, bool activating, bool governed, bool changeProfile)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext();
        var requester = new SysUser { Username = "solicita194", Email = "solicita194@example.invalid", IsActive = true };
        var systemRole = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true };
        var focus = new Person { EmployeeNumber = "ALCANZADA194", FirstName = "Persona", LastName = "Alcanzada",
            Email = "alcanzada194@example.invalid",
            EmploymentStatus = entity == "Person" && activating ? "Inactive" : "Active" };
        var other = new Person { EmployeeNumber = "AJENA194", FirstName = "Persona", LastName = "Ajena" };
        setup.AddRange(requester, systemRole, focus, other, new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" });
        await setup.SaveChangesAsync(); setup.Add(new SysUserRole { SysUserId = requester.Id, SysRoleId = systemRole.Id });
        var access = await AssignedCatalogEvent194Sql.SeedAccessAsync(setup, focus, other);
        var receiverAccount = await setup.Accounts.SingleAsync(x => x.PersonId == focus.Id);
        var originalReceiverVersion = receiverAccount.RowVersion.ToArray();
        var target = new Account { PersonId = focus.Id, TechnicalPlatformId = receiverAccount.TechnicalPlatformId,
            Username = "secundaria194", NormalizedUsername = "SECUNDARIA194", Status = activating ? "Inactive" : "Active" };
        if (entity == "Account") setup.Add(target);
        await setup.SaveChangesAsync();
        if (entity == "Person") await ExplicitGovernanceTestPolicies.ImmediateAsync(setup, nameof(SysUser));
        await AssignedCatalogEvent194Sql.PoliciesAsync(setup, entity, governed);
        var actor = new Actor(requester); await using var db = new SataxisDbContext(fixture.Options, actor);
        var actions = new AccessChangeTaskApplicationService(db, actor, audit: PartialUpdateSqlFixture.Audit(db));
        var queue = new ExecutionQueueService(db, actor);
        var accounts = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
            new AccessGovernancePolicyService(db), PartialUpdateSqlFixture.Audit(db), modelTasks: actions);
        var impact = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), new EffectiveAccessCalculationService(db), null!,
            AgileGovernedLifecycleRuntimeTests.RecipientAccessWithoutExternalEffects(), modelTasks: actions);
        var formal = new FormalOrganizationLifecycleService(db, PartialUpdateSqlFixture.Audit(db), null!, actions);
        var handler = new AccessImpactQueueJobHandler(impact, new AccessImpactPopulationQuery(db), null!, formal, null!, null!, null!,
            executionQueue: queue, accountModels: accounts, sodActivationGuard: new SoDActivationGuard(db));
        var status = activating ? "Active" : "Inactive";
        if (entity == "Person")
        {
            var row = await db.Persons.SingleAsync(x => x.Id == focus.Id);
            var proposed = new Person { EmployeeNumber = row.EmployeeNumber, FirstName = changeProfile ? "Perfil actualizado" : row.FirstName, LastName = row.LastName,
                Email = row.Email, EmploymentType = row.EmploymentType, EmploymentStatus = status, Notes = row.Notes, RowVersion = row.RowVersion };
            var response = await actions.UpdatePersonByInternalIdAsync(focus.Id, proposed, operationReason: "Motivo privado 194", canManageLinkedUser: true);
            Assert.True((int)response.Status < 400, JsonSerializer.Serialize(response.Value));
        }
        else
        {
            var row = await db.Accounts.SingleAsync(x => x.Id == target.Id);
            var response = await accounts.SaveModelAsync(focus.PublicId, target.PublicId, Request(row, status));
            if (activating)
            {
                Assert.Equal(UseCaseHttpStatus.Conflict, response.Status);
                Assert.Contains("sin Aplicaciones activas asociadas", JsonSerializer.Serialize(response.Value));
                await using var rejected = fixture.CreateContext();
                Assert.Equal("Inactive", (await rejected.Accounts.SingleAsync(x => x.Id == target.Id)).Status);
                Assert.Equal(originalReceiverVersion, (await rejected.Accounts.SingleAsync(x => x.Id == receiverAccount.Id)).RowVersion);
                Assert.Empty(await rejected.NotificationOccurrences.ToArrayAsync()); Assert.Empty(await rejected.ExecutionQueueItems.ToArrayAsync());
                Assert.Empty(await rejected.AccessRemediationTasks.ToArrayAsync());
                var unchanged = await new EffectiveAccessCalculationService(rejected).CalculateAsync(focus.Id, DateTimeOffset.UtcNow);
                Assert.Contains(unchanged!.Permissions, x => x.AccessId == access.Shared.Id && x.Expected);
                output.WriteLine(JsonSerializer.Serialize(new { entity, activating, governed, result = "Rejected", focus = focus.PublicId,
                    target = target.PublicId, facts = Array.Empty<object>(), copies = Array.Empty<object>(), jobs = Array.Empty<object>() }));
                return;
            }
            Assert.True(response.Status == UseCaseHttpStatus.Ok, JsonSerializer.Serialize(response.Value));
        }
        var started = false;
        long? markedId = null;
        for (var step = 0; step < 24 && !await db.NotificationOccurrences.AnyAsync(x => x.SourceType == "Catalog" && x.Kind == "ProcessResult"); step++)
        {
            var root = await db.ExecutionQueueItems.Where(x => x.ParentExecutionQueueItemId == null && x.Status != ExecutionQueueStatuses.Completed)
                .OrderBy(x => x.Id).FirstOrDefaultAsync();
            if (root is not null && (await actions.GetByIdAsync(root.PublicId))?.WorkerDispatch?.Status == WorkerDispatchStatuses.WaitingManual)
                Assert.Equal(UseCaseHttpStatus.Ok, (await actions.ApplyNowAsync(new([root.PublicId]))).Status);
            var work = Assert.IsType<ExecutionQueueItemDto>(await queue.ClaimNextAsync("worker-persona-cuenta194", TimeSpan.FromMinutes(5)));
            if (work.ParentExecutionQueueItemId is null && entity == "Person")
                Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog").ToArrayAsync());
            var result = await handler.HandleAsync(new(work, QueuePayload.Parse(work.PayloadJson), new Runtime(fixture, work.Id)), default);
            await handler.HandleAsync(new((await queue.GetByInternalIdAsync(work.Id))!, QueuePayload.Parse(work.PayloadJson), new Runtime(fixture, work.Id)), default);
            var start = await db.NotificationOccurrences.SingleOrDefaultAsync(x => x.SourceType == "Catalog" && x.Kind == "ProcessStarted");
            if (start is not null && !started)
            {
                var copy = await db.UserNotifications.SingleAsync(x => x.NotificationOccurrenceId == start.Id);
                copy.IsRead = true; copy.ReadAt = DateTimeOffset.UtcNow; copy.IsArchived = true; await db.SaveChangesAsync(); markedId = copy.Id; started = true;
            }
            db.ChangeTracker.Clear();
            Assert.NotNull(await queue.CompleteOwnedByInternalIdAsync(work.Id, "worker-persona-cuenta194", new(true, JsonSerializer.Serialize(result))));
        }
        await using var verify = fixture.CreateContext();
        var facts = await verify.NotificationOccurrences.Where(x => x.SourceType == "Catalog").ToArrayAsync();
        Assert.Equal(entity == "Person" ? 2 : 1, facts.Length);
        Assert.Equal(entity == "Person" ? 1 : 0, facts.Count(x => x.Kind == "ProcessStarted"));
        Assert.Equal("Success", Assert.Single(facts, x => x.Kind == "ProcessResult").Severity);
        var copies = await verify.UserNotifications.ToArrayAsync(); Assert.Equal(facts.Length, copies.Length);
        Assert.All(copies, copy => Assert.Equal(requester.Id, copy.RecipientSysUserId));
        Assert.All(facts, fact => Assert.DoesNotContain("Motivo privado", fact.Summary));
        Assert.Empty(await verify.NotificationOccurrences.Where(x => x.SourceType == "Model" && x.Kind == "ProcessResult").ToArrayAsync());
        var expected = await new EffectiveAccessCalculationService(verify).CalculateAsync(focus.Id, DateTimeOffset.UtcNow);
        Assert.Equal(entity == "Account" || activating, expected!.Permissions.Any(x => x.AccessId == access.Shared.Id && x.Expected));
        var unaffected = await new EffectiveAccessCalculationService(verify).CalculateAsync(other.Id, DateTimeOffset.UtcNow);
        Assert.Contains(unaffected!.Permissions, x => x.AccessId == access.Unrelated.Id && x.Expected);
        if (entity == "Account")
        {
            var saved = await verify.Accounts.SingleAsync(x => x.Id == target.Id); Assert.Equal(status, saved.Status);
            Assert.Equal(originalReceiverVersion, (await verify.Accounts.SingleAsync(x => x.Id == receiverAccount.Id)).RowVersion);
            Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync());
            Assert.False(await verify.ApplicationConnectorAccountRecipients.AnyAsync(x => x.AccountTechnicalConnection.AccountId == target.Id));
            var copy = Assert.Single(copies); copy.IsRead = true; copy.ReadAt = DateTimeOffset.UtcNow; copy.IsArchived = true; await verify.SaveChangesAsync(); markedId = copy.Id;
            Assert.False(Assert.IsType<AccountModelSaveResponse>((await accounts.SaveModelAsync(focus.PublicId, target.PublicId, Request(saved, status))).Value).Changed);
        }
        else
        {
            var savedPerson = await verify.Persons.SingleAsync(x => x.Id == focus.Id);
            Assert.Equal(status, savedPerson.EmploymentStatus);
            if (changeProfile)
            {
                Assert.Equal("Perfil actualizado", savedPerson.FirstName);
                Assert.Single(facts.Select(x => x.SourceId).Distinct());
                var sourceId = facts.Single(x => x.Kind == "ProcessResult").SourceId;
                var root = await verify.ExecutionQueueItems.SingleAsync(x => x.PublicId == sourceId);
                var requirements = ModelChangeApprovalRequirements.Read(root.PayloadJson);
                Assert.Contains(requirements, x => x.EntityType == nameof(Person) && x.OperationType == ExecutionOperationTypes.UpdateAttributes);
                Assert.Contains(requirements, x => x.EntityType == nameof(Person) && x.OperationType == (activating ? ExecutionOperationTypes.Activate : ExecutionOperationTypes.Deactivate));
                var context = await NotificationContextQuery.ForExecutionAsync(verify, root, facts[0].Reference, default);
                var name = Assert.Single(context.Changes, x => x.Field == "Nombres");
                Assert.Equal("Persona", name.Before); Assert.Equal("Perfil actualizado", name.After);
                var employment = Assert.Single(context.Changes, x => x.Field == "Estado laboral");
                Assert.Equal(activating ? "Inactivo" : "Activo", employment.Before);
                Assert.Equal(activating ? "Activo" : "Inactivo", employment.After);
            }
        }
        verify.ChangeTracker.Clear();
        var marked = await verify.UserNotifications.SingleAsync(x => x.Id == markedId); Assert.True(marked.IsRead); Assert.True(marked.IsArchived);
        Assert.Equal(facts.Length, await verify.NotificationOccurrences.CountAsync());
        var jobs = await verify.ExecutionQueueItems.ToArrayAsync();
        Assert.All(jobs, job => { Assert.Equal(ExecutionQueueStatuses.Completed, job.Status); Assert.InRange(job.Attempts, 0, 1); });
        output.WriteLine(JsonSerializer.Serialize(new { entity, activating, governed, focus = focus.PublicId,
            target = entity == "Person" ? focus.PublicId : target.PublicId,
            facts = facts.Select(x => new { x.Id, x.PublicId, x.SourceId, x.Kind, x.Title, x.Severity }),
            copies = await verify.UserNotifications.Select(x => new { x.NotificationOccurrenceId, x.RecipientSysUserId, x.IsRead, x.IsArchived }).ToArrayAsync(),
            jobs = jobs.Select(x => new { x.Id, x.PublicId, x.ParentExecutionQueueItemId, x.JobType, x.EntityId, x.Status, x.Attempts }) }));
    }

    private static SaveAccountModelRequest Request(Account row, string status) => new()
    {
        RowVersion = row.RowVersion.ToArray(), Username = row.Username, Domain = row.Domain, Notes = row.Notes,
        IsPrivileged = row.IsPrivileged, Status = status, MainAccountChange = null, AddedConnectorIds = [], RemovedRecipients = [], OperationReason = "Motivo privado 194"
    };

    private sealed class Actor(SysUser user) : ICurrentSysUserService
    {
        public long? SysUserId => user.Id; public Guid? SysUserPublicId => user.PublicId; public string Username => user.Username;
        public IReadOnlyList<string> Roles => [SysRoleCodes.SuperAdministrator]; public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba SQL de Identidad y Cuenta"; public string CorrelationId => "identidad-cuenta194";
        public string RequestPath => "/api/accesschangetasks"; public string HttpMethod => "POST";
    }

    private sealed class Runtime(PartialUpdateSqlFixture fixture, long taskId) : IExecutionQueueJobRuntime
    {
        public CancellationToken Token => default;
        public Task EnsureCanContinueAsync(CancellationToken cancellationToken) { cancellationToken.ThrowIfCancellationRequested(); return Task.CompletedTask; }
        public async Task UpdateProgressAsync(int? percent, long? current, long? total, string message, CancellationToken cancellationToken, string? checkpointToken = null)
        {
            await using var db = fixture.CreateContext();
            await new ExecutionQueueService(db).UpdateOwnedProgressByInternalIdAsync(taskId, "worker-persona-cuenta194", TimeSpan.FromMinutes(5),
                new(percent, current, total, message, checkpointToken), cancellationToken);
        }
    }
}
