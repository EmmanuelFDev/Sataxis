using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;
using Xunit.Abstractions;

namespace SATAxis.Application.Tests;

public sealed partial class AccountModelGovernanceSqlTests
{
    private readonly ITestOutputHelper standaloneEvents194Output;
    public AccountModelGovernanceSqlTests(ITestOutputHelper output) => standaloneEvents194Output = output;
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("RemoveConnector",false), InlineData("RemoveConnector",true)]
    [InlineData("MainAccount",false), InlineData("MainAccount",true)]
    public async Task StandaloneAccountEvent194KeepsItsOwnIntentAndOneFinalWithoutUnrelatedAccess(string operation, bool governed)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext(); var data = await SeedAsync(setup, false);
        // Una Identidad con Cuentas y un Rol Laboral adicional, sin destinos de
        // acceso que pertenezcan al cambio breve de este caso.
        setup.LaborRoleTechnicalRoleRequirements.RemoveRange(await setup.LaborRoleTechnicalRoleRequirements.ToArrayAsync());
        data.Account.Status="Active"; data.OldRecipient.Status="Active";
        setup.Add(new SysUser { Username="titular-individual194",PersonId=data.Person.Id,IsActive=true });
        foreach (var p in await setup.ActionGovernancePolicies.Where(x=>x.EntityType==nameof(Account)).ToArrayAsync())
        {p.ExecutionMode=governed ? ActionExecutionModes.Governed : ActionExecutionModes.Immediate;p.RequiredApprovalCount=0;p.ApprovalLevels=[];}
        await setup.SaveChangesAsync();
        var actor=new Actor(data.Requester); await using var db=new SataxisDbContext(fixture.Options,actor);
        var queue = new ExecutionQueueService(db, actor);
        var audit = PartialUpdateSqlFixture.Audit(db);
        var actions = new AccessChangeTaskApplicationService(db,
            governed ? actor : new LocalModelChangeTestActor(data.Requester).ForSubmission(), audit: audit);
        var model = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
            new AccessGovernancePolicyService(db), audit, modelTasks: actions);
        var account=await db.Accounts.SingleAsync(x=>x.Id==data.Account.Id);
        SaveAccountModelRequest Request(Account row) => new() {RowVersion=row.RowVersion,Username=row.Username,Domain=row.Domain,
            IsPrivileged=row.IsPrivileged,Notes=row.Notes,Status=row.Status,OperationReason="Cambio individual de Cuenta"};
        var request=Request(account);
        if(operation=="RemoveConnector") request.RemovedRecipients=[new(data.OldApplication.PublicId,data.OldConnector.PublicId,data.OldRecipient.RowVersion)];
        else request.MainAccountChange=new(true,data.Previous.PublicId,data.Previous.IdentityRevision);
        var result=await model.SaveModelAsync(data.Person.PublicId,account.PublicId,request);
        Assert.True(result.Status==UseCaseHttpStatus.Ok,JsonSerializer.Serialize(result));
        // Sólo la selección aislada con clave de envío puede completarse en la API.
        var local = !governed && operation == "MainAccount";
        if (local)
        {
            var selection = Assert.Single(await db.ModelChangeRequests.ToArrayAsync());
            Assert.Equal(ModelChangeRequestStatuses.Applied, selection.Status);
            Assert.Null(selection.ExecutionQueueItemId);
        }
        else
        {
            Assert.Empty(await db.NotificationOccurrences.ToArrayAsync());var root=Assert.Single(await db.ExecutionQueueItems.ToArrayAsync());
            if((await actions.GetByIdAsync(root.PublicId))?.WorkerDispatch?.Status==WorkerDispatchStatuses.WaitingManual)
                Assert.Equal(UseCaseHttpStatus.Ok,(await actions.ApplyNowAsync(new([root.PublicId]))).Status);
            var work=Assert.IsType<ExecutionQueueItemDto>(await queue.ClaimNextAsync("cuenta-individual194",TimeSpan.FromMinutes(5)));
            var handler=new AccessImpactQueueJobHandler(null!,null!,null!,null!,null!,null!,null!,executionQueue:queue,accountModels:model);
            var context=new ExecutionQueueJobContext(work,QueuePayload.Parse(work.PayloadJson),new StandaloneAccountRuntime194(fixture,work.Id));
            var applied=await handler.HandleAsync(context,default);await handler.HandleAsync(context,default);
            db.ChangeTracker.Clear();Assert.NotNull(await queue.CompleteOwnedByInternalIdAsync(work.Id,"cuenta-individual194",new(true,JsonSerializer.Serialize(applied))));
        }
        db.ChangeTracker.Clear();
        var fact=Assert.Single(await db.NotificationOccurrences.ToArrayAsync());Assert.Equal("Catalog",fact.SourceType);
        Assert.Equal("ProcessResult",fact.Kind);Assert.Equal("Success",fact.Severity);Assert.Equal(account.PublicId,fact.ResourceId);
        var copy=Assert.Single(await db.UserNotifications.ToArrayAsync());Assert.Equal(data.Requester.Id,copy.RecipientSysUserId);
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
        Assert.Equal(local ? 0 : 1, await db.ExecutionQueueItems.CountAsync());
        account=await db.Accounts.SingleAsync(x=>x.Id==data.Account.Id);Assert.Equal("Active",account.Status);Assert.Equal("Original",account.Notes);Assert.False(account.IsPrivileged);
        Assert.Equal(operation=="MainAccount",account.IsMainAccount);
        Assert.Equal(operation!="MainAccount",(await db.Accounts.SingleAsync(x=>x.Id==data.Previous.Id)).IsMainAccount);
        if(operation=="RemoveConnector") Assert.False(await db.ApplicationConnectorAccountRecipients.AnyAsync(x=>x.Id==data.OldRecipient.Id));
        copy.IsRead=true;copy.IsArchived=true;await db.SaveChangesAsync();var copyId=copy.Id;
        var noop=await model.SaveModelAsync(data.Person.PublicId,account.PublicId,Request(account));
        Assert.Equal(UseCaseHttpStatus.Ok,noop.Status);Assert.False(Assert.IsType<AccountModelSaveResponse>(noop.Value).Changed);
        Assert.Single(await db.NotificationOccurrences.ToArrayAsync());var retained=await db.UserNotifications.AsNoTracking().SingleAsync(x=>x.Id==copyId);Assert.True(retained.IsRead);Assert.True(retained.IsArchived);
    }

    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task AccountConnectorWithoutExpectedAccessEvent194IsRejectedWithoutWorkOrNotices(bool governed)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext(); var data = await SeedAsync(setup, false);
        setup.LaborRoleTechnicalRoleRequirements.RemoveRange(await setup.LaborRoleTechnicalRoleRequirements.ToArrayAsync());
        data.Account.Status = "Active";
        foreach (var p in await setup.ActionGovernancePolicies.Where(x => x.EntityType == nameof(Account)).ToArrayAsync())
            p.ExecutionMode = governed ? ActionExecutionModes.Governed : ActionExecutionModes.Immediate;
        await setup.SaveChangesAsync(); var originalVersion = data.Account.RowVersion.ToArray();
        await using var db = new SataxisDbContext(fixture.Options, new Actor(data.Requester));
        var result = await Model(db, data.Requester).SaveModelAsync(data.Person.PublicId, data.Account.PublicId, new()
        {
            RowVersion = originalVersion, Username = data.Account.Username, Domain = data.Account.Domain, Notes = data.Account.Notes,
            Status = "Active", IsPrivileged = data.Account.IsPrivileged, AddedConnectorIds = [data.NewConnector.PublicId], OperationReason = "Conector sin destino esperado"
        });
        Assert.Equal(UseCaseHttpStatus.Conflict, result.Status); Assert.Contains("no tiene Aplicaciones pendientes", JsonSerializer.Serialize(result.Value));
        await using var verify = fixture.CreateContext();
        Assert.Equal(originalVersion, (await verify.Accounts.SingleAsync(x => x.Id == data.Account.Id)).RowVersion);
        Assert.Empty(await verify.ExecutionQueueItems.ToArrayAsync()); Assert.Empty(await verify.AccessChangeEntitySnapshots.ToArrayAsync());
        Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync()); Assert.Empty(await verify.NotificationOccurrences.ToArrayAsync()); Assert.Empty(await verify.UserNotifications.ToArrayAsync());
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false,false), InlineData(false,true), InlineData(true,false), InlineData(true,true)]
    public async Task StandaloneAccountConnectorEvent194WaitsForItsAccessAndKeepsOneFinalAcrossItsOutcome(bool governed, bool failed)
        => await VerifyStandaloneConnectorEvent194Async(governed, failed);

    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task StandaloneAccountConnectorSimulationEvent194DoesNotClaimPhysicalSuccess(bool governed)
        => await VerifyStandaloneConnectorEvent194Async(governed, false, simulated: true);

    private async Task VerifyStandaloneConnectorEvent194Async(bool governed, bool failed, bool simulated = false)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext(); var data = await SeedAsync(setup, false);
        data.Account.Status = "Active"; data.OldRecipient.Status = "Active";
        setup.Add(new SysUser { Username = "titular-conector194", PersonId = data.Person.Id, IsActive = true });
        foreach (var policy in await setup.ActionGovernancePolicies.Where(x => x.EntityType == nameof(Account)).ToArrayAsync())
            policy.ExecutionMode = governed ? ActionExecutionModes.Governed : ActionExecutionModes.Immediate;
        await setup.SaveChangesAsync();
        var actor = new Actor(data.Requester); await using var db = new SataxisDbContext(fixture.Options, actor);
        var queue = new ExecutionQueueService(db, actor); var model = Model(db, data.Requester);
        var account = await db.Accounts.SingleAsync(x => x.Id == data.Account.Id);
        var result = await model.SaveModelAsync(data.Person.PublicId, account.PublicId, new()
        {
            RowVersion = account.RowVersion, Username = account.Username, Domain = account.Domain, Notes = account.Notes,
            Status = account.Status, IsPrivileged = account.IsPrivileged, AddedConnectorIds = [data.NewConnector.PublicId], OperationReason = "Agregar sólo un Conector esperado"
        });
        Assert.True(result.Status == UseCaseHttpStatus.Ok, JsonSerializer.Serialize(result));
        var root = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(Account) && x.EntityId == account.Id);
        if (governed)
        {
            var actions = new SATAxis.Infrastructure.Operations.AccessChangeTaskApplicationService(db, actor);
            if ((await actions.GetByIdAsync(root.PublicId))?.WorkerDispatch?.Status == WorkerDispatchStatuses.WaitingManual)
                Assert.Equal(UseCaseHttpStatus.Ok, (await actions.ApplyNowAsync(new([root.PublicId]))).Status);
            var work = Assert.IsType<ExecutionQueueItemDto>(await queue.ClaimNextAsync("cuenta-individual194", TimeSpan.FromMinutes(5)));
            var handler = new AccessImpactQueueJobHandler(null!, null!, null!, null!, null!, null!, null!, executionQueue: queue, accountModels: model);
            var context = new ExecutionQueueJobContext(work, QueuePayload.Parse(work.PayloadJson), new StandaloneAccountRuntime194(fixture, work.Id));
            var applied = await handler.HandleAsync(context, default); await handler.HandleAsync(context, default);
            db.ChangeTracker.Clear(); Assert.NotNull(await queue.CompleteOwnedByInternalIdAsync(work.Id, "cuenta-individual194", new(true, JsonSerializer.Serialize(applied))));
        }
        var start = Assert.Single(await db.NotificationOccurrences.ToArrayAsync()); Assert.Equal("ProcessStarted", start.Kind);
        var personal = Assert.Single(await db.UserNotifications.ToArrayAsync()); personal.IsRead = true; personal.IsArchived = true; await db.SaveChangesAsync(); var personalId = personal.Id;
        var tasks = await db.AccessRemediationTasks.ToArrayAsync(); Assert.NotEmpty(tasks);
        foreach (var task in tasks)
        {
            Assert.True(await db.AccessRemediationTaskOrigins.AnyAsync(x => x.AccessRemediationTaskId == task.Id && x.ExecutionQueueItemId == root.Id));
            // Resultado técnico controlado para probar el cierre del aviso. No
            // constituye una lectura, escritura ni verificación de Conector.
            task.Status = failed ? AccessRemediationStatuses.Failed : AccessRemediationStatuses.Verified;
            task.ErrorMessage = failed ? "Fallo técnico controlado de la prueba de avisos" : "";
            if (!failed) { task.VerifiedAt = DateTimeOffset.UtcNow; task.IsDryRunOnly = simulated; }
            await db.SaveChangesAsync();
            foreach (var child in await db.ExecutionQueueItems.Where(x => x.EntityType == nameof(AccessRemediationTask) && x.EntityId == task.Id && x.FinishedAt == null).ToArrayAsync())
            {
                child.Status = failed ? ExecutionQueueStatuses.Failed : ExecutionQueueStatuses.Completed; child.FinishedAt = DateTimeOffset.UtcNow;
                child.ErrorMessage = task.ErrorMessage; await db.SaveChangesAsync();
            }
        }
        var facts = await db.NotificationOccurrences.ToArrayAsync(); Assert.Equal(2, facts.Length);
        var final = Assert.Single(facts, x => x.Kind == "ProcessResult");
        standaloneEvents194Output.WriteLine(JsonSerializer.Serialize(new { governed, failed, simulated,
            root = await db.ExecutionQueueItems.Where(x => x.Id == root.Id).Select(x => new { x.PublicId, x.Status, x.ResultJson }).SingleAsync(),
            tasks = tasks.Select(x => new { x.PublicId, x.RemediationType, x.Status, x.IsDryRunOnly, x.ResultSummary }),
            facts = facts.Select(x => new { x.SourceId, x.Kind, x.Title, x.Severity, x.Summary }),
            jobs = await db.ExecutionQueueItems.Select(x => new { x.PublicId, x.ParentExecutionQueueItemId, x.Status, x.ResultJson, x.ErrorMessage }).ToArrayAsync() }));
        Assert.Equal(failed ? "Error" : simulated ? "Warning" : "Success", final.Severity); Assert.Equal(start.SourceId, final.SourceId);
        Assert.All(facts, x => { Assert.Equal("Catalog", x.SourceType); Assert.Equal(account.PublicId, x.ResourceId); });
        Assert.All(await db.UserNotifications.ToArrayAsync(), x => Assert.Equal(data.Requester.Id, x.RecipientSysUserId));
        var retained = await db.UserNotifications.AsNoTracking().SingleAsync(x => x.Id == personalId); Assert.True(retained.IsRead); Assert.True(retained.IsArchived);
        account = await db.Accounts.SingleAsync(x => x.Id == account.Id); Assert.Equal("Active", account.Status); Assert.False(account.IsMainAccount); Assert.False(account.IsPrivileged); Assert.Equal("Original", account.Notes);
        Assert.True((await db.Accounts.SingleAsync(x => x.Id == data.Previous.Id)).IsMainAccount);
        Assert.True(await db.ApplicationConnectorAccountRecipients.AnyAsync(x => x.Id == data.OldRecipient.Id));
        Assert.True(await db.ApplicationConnectorAccountRecipients.AnyAsync(x => x.PersonId == data.Person.Id && x.BusinessApplicationConnectorId == data.NewRelation.Id));
    }

    private sealed class StandaloneAccountRuntime194(PartialUpdateSqlFixture fixture,long id):IExecutionQueueJobRuntime
    {
        public CancellationToken Token=>default;
        public Task EnsureCanContinueAsync(CancellationToken ct){ct.ThrowIfCancellationRequested();return Task.CompletedTask;}
        public async Task UpdateProgressAsync(int? percent,long? current,long? total,string message,CancellationToken ct,string? checkpointToken=null)
        {
            await using var db=fixture.CreateContext();Assert.NotNull(await new ExecutionQueueService(db).UpdateOwnedProgressByInternalIdAsync(id,"cuenta-individual194",TimeSpan.FromMinutes(5),new(percent,current,total,message,checkpointToken),ct));
        }
    }
}
