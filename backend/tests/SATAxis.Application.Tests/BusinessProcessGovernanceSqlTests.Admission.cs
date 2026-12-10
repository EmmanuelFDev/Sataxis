using Microsoft.EntityFrameworkCore;
using System.Text.Json.Nodes;
using System.Data.Common;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Infrastructure.Data;
using Xunit.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class BusinessProcessGovernanceSqlTests
{
    private readonly ITestOutputHelper _admissionOutput;
    public BusinessProcessGovernanceSqlTests(ITestOutputHelper output) => _admissionOutput = output;

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)] [InlineData(true)]
    public async Task AdmissionDoesNotQueryEachPendingDefinitionAndLeavesNoOpsSilent(bool legacy)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db, approvals: false);
        db.ActionGovernancePolicies.Add(CompanyPolicy(ActionExecutionModes.Immediate)); await db.SaveChangesAsync();
        await Service(db, data).SaveAsync(data.Type.PublicId, Request(data, "companyId"));
        if (legacy) { ModelAdmissionSqlTestEvidence.RemoveAdmission(await db.ExecutionQueueItems.SingleAsync()); await db.SaveChangesAsync(); }
        var small = await Probe();
        for (var i = 0; i < 8; i++)
        {
            var process = new BusinessProcess { Code = "LECTOR-" + i, Name = "Proceso independiente " + i, Status = "Active" };
            db.Add(process); await db.SaveChangesAsync();
            await Service(db, data).SaveAsync(process.PublicId, new PutBusinessProcessRequest { RowVersion = process.RowVersion,
                Code = process.Code, Name = process.Name, Description = process.Description, Status = process.Status,
                CompanyId = data.Company.PublicId, OperationReason = "Seleccionar Empresa." });
            if (legacy)
            {
                ModelAdmissionSqlTestEvidence.RemoveAdmission(await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(BusinessProcess) && x.EntityId == process.Id));
                await db.SaveChangesAsync();
            }
        }
        var large = await Probe();
        _admissionOutput.WriteLine($"Admisión con 1/9 propuestas, contrato anterior={legacy}: {small.Queries}/{large.Queries} consultas de lectura; {small.Ms}/{large.Ms} ms.");
        Assert.True(large.Queries <= small.Queries + 1, $"Las consultas crecieron por propuesta: {small.Queries}/{large.Queries}.");
        var original = await db.Companies.AsNoTracking().SingleAsync(x => x.Id == data.Company.Id);
        var notices = await db.NotificationOccurrences.CountAsync();
        var unchanged = new CompanyModelService(db, new CrudService<Company>(db, PartialUpdateSqlFixture.Audit(db)),
            new AccessChangeTaskApplicationService(db, new Actor(data.Requester)), PartialUpdateSqlFixture.Audit(db));
        Assert.Equal(UseCaseHttpStatus.Ok, (await unchanged.SaveAsync(original.PublicId, new PutCompanyRequest
            { RowVersion = original.RowVersion, Code = original.Code, Name = original.Name, Description = original.Description,
                LegalName = original.LegalName, TaxId = original.TaxId })).Status);
        Assert.Equal(notices, await db.NotificationOccurrences.CountAsync());

        async Task<(int Queries, long Ms)> Probe()
        {
            var other = new Company { Code = "INDEPENDIENTE-" + await db.Companies.CountAsync(), Name = "Empresa independiente" };
            db.Add(other); await db.SaveChangesAsync();
            var counter = new AdmissionQueryCounter();
            await using var context = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(counter).Options);
            var service = new CompanyModelService(context, new CrudService<Company>(context, PartialUpdateSqlFixture.Audit(context)),
                new AccessChangeTaskApplicationService(context, new Actor(data.Requester)), PartialUpdateSqlFixture.Audit(context));
            var time = Stopwatch.StartNew();
            Assert.Equal(UseCaseHttpStatus.Ok, (await service.SaveAsync(other.PublicId, CompanyEdit(other))).Status);
            return (counter.Readers, time.ElapsedMilliseconds);
        }
    }

    private sealed class AdmissionQueryCounter : DbCommandInterceptor
    {
        internal int Readers { get; private set; }
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        { Readers++; return ValueTask.FromResult(result); }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task LegacyPendingDefinitionStillProtectsItsFrozenCompany()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db, approvals: false);
        db.ActionGovernancePolicies.Add(CompanyPolicy(ActionExecutionModes.Immediate)); await db.SaveChangesAsync();
        await Service(db, data).SaveAsync(data.Type.PublicId, Request(data, "companyId"));
        var task = await db.ExecutionQueueItems.SingleAsync();
        var legacy = JsonNode.Parse(task.PayloadJson)!.AsObject(); legacy.Remove("modelAdmission");
        task.PayloadJson = legacy.ToJsonString(); await db.SaveChangesAsync();
        var company = new CompanyModelService(db, new CrudService<Company>(db, PartialUpdateSqlFixture.Audit(db)),
            new AccessChangeTaskApplicationService(db, new Actor(data.Requester)), PartialUpdateSqlFixture.Audit(db));
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => company.SaveAsync(data.Company.PublicId, CompanyEdit(data.Company)));
        Assert.Single(await db.ExecutionQueueItems.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DamagedUnrelatedProposalDoesNotBlockEveryEntity()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db, approvals: false);
        db.ActionGovernancePolicies.Add(CompanyPolicy(ActionExecutionModes.Immediate));
        var damaged = new ExecutionQueueItem { EntityType = nameof(Connector), EntityId = 99,
            JobType = ExecutionQueueTypes.AccessModelReconciliation, Status = ExecutionQueueStatuses.Failed, PayloadJson = "ilegible" };
        db.Add(damaged); await db.SaveChangesAsync();
        var company = new CompanyModelService(db, new CrudService<Company>(db, PartialUpdateSqlFixture.Audit(db)),
            new AccessChangeTaskApplicationService(db, new Actor(data.Requester)), PartialUpdateSqlFixture.Audit(db));
        Assert.Equal(UseCaseHttpStatus.Ok, (await company.SaveLocalAsync(data.Company.PublicId, CompanyEdit(data.Company), Guid.NewGuid(), default)).Status);
        damaged.EntityType = nameof(BusinessProcess); damaged.EntityId = data.Type.Id; await db.SaveChangesAsync();
        var current = await db.Companies.AsNoTracking().SingleAsync(x => x.Id == data.Company.Id);
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => company.SaveLocalAsync(current.PublicId,
            new PutCompanyRequest { RowVersion = current.RowVersion, Code = current.Code, Name = "Otro cambio",
                Description = current.Description, LegalName = current.LegalName, TaxId = current.TaxId, OperationReason = "Modificar Empresa." }, Guid.NewGuid(), default));
        Assert.Single(await db.ExecutionQueueItems.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConcurrentCompanyAndProcessAdmissionsAcceptOnlyOneFrozenVersion()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var seed = fixture.CreateContext(); var data = await SeedAsync(seed, approvals: false);
        seed.ActionGovernancePolicies.Add(CompanyPolicy(ActionExecutionModes.Governed)); await seed.SaveChangesAsync();
        await using var first = fixture.CreateContext(); await using var second = fixture.CreateContext();
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<bool> Attempt(Func<Task> save)
        {
            await start.Task;
            try { await save(); return true; }
            catch (ResourceVersionConflictException) { return false; }
        }
        var company = new CompanyModelService(first, new CrudService<Company>(first, PartialUpdateSqlFixture.Audit(first)),
            new AccessChangeTaskApplicationService(first, new Actor(data.Requester)), PartialUpdateSqlFixture.Audit(first));
        var write = Attempt(async () => await company.SaveAsync(data.Company.PublicId, CompanyEdit(data.Company)));
        var read = Attempt(async () => await Service(second, data).SaveAsync(data.Type.PublicId, Request(data, "companyId")));
        start.SetResult();
        var results = await Task.WhenAll(write, read).WaitAsync(TimeSpan.FromSeconds(25));
        Assert.Single(results.Where(x => x));
        await using var verify = fixture.CreateContext();
        Assert.Single(await verify.ExecutionQueueItems.ToArrayAsync());
        Assert.Single(await verify.AccessChangeEntitySnapshots.ToArrayAsync());
        Assert.Equal(data.Company.RowVersion, (await verify.Companies.SingleAsync(x => x.Id == data.Company.Id)).RowVersion);
        Assert.Null((await verify.BusinessProcesses.SingleAsync()).CompanyId);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PendingProcessProtectsItsCompanyFromAnImmediateEdit()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db, approvals: false);
        db.ActionGovernancePolicies.Add(CompanyPolicy(ActionExecutionModes.Immediate)); await db.SaveChangesAsync();
        var version = data.Company.RowVersion.ToArray();
        await Service(db, data).SaveAsync(data.Type.PublicId, Request(data, "companyId"));
        var task = await db.ExecutionQueueItems.AsNoTracking().SingleAsync();
        var notices = await db.Notifications.CountAsync();
        var company = new CompanyModelService(db, new CrudService<Company>(db, PartialUpdateSqlFixture.Audit(db)),
            new AccessChangeTaskApplicationService(db, new Actor(data.Requester)), PartialUpdateSqlFixture.Audit(db));
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => company.SaveAsync(data.Company.PublicId, CompanyEdit(data.Company)));
        Assert.Equal(version, (await db.Companies.AsNoTracking().SingleAsync(x => x.Id == data.Company.Id)).RowVersion);
        Assert.Equal(task.PublicId, (await db.ExecutionQueueItems.AsNoTracking().SingleAsync()).PublicId);
        Assert.Equal(notices, await db.Notifications.CountAsync());
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PendingLocalAndQueuedProposalsProtectTheSameReference(bool localFirst)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var data = await SeedAsync(db, approvals: false);
        var policy = CompanyPolicy(ActionExecutionModes.Governed);
        policy.RequiredApprovalCount = 1;
        policy.ApprovalLevels = [new() { UserId = data.Approver.PublicId }];
        db.ActionGovernancePolicies.Add(policy);
        await db.SaveChangesAsync();
        await using var localDb = fixture.CreateContext();
        await using var workerDb = fixture.CreateContext();
        var audit = PartialUpdateSqlFixture.Audit(localDb);
        var company = new CompanyModelService(localDb, new CrudService<Company>(localDb, audit),
            new AccessChangeTaskApplicationService(localDb, new Actor(data.Requester), audit: audit), audit);
        var process = Service(workerDb, data);

        if (localFirst)
        {
            Assert.Equal(UseCaseHttpStatus.Ok, (await SaveCompanyAsync()).Status);
            Assert.Equal(ModelChangeRequestStatuses.PendingApproval, (await db.ModelChangeRequests.SingleAsync()).Status);
            await Assert.ThrowsAsync<ResourceVersionConflictException>(() => SaveProcessAsync());
        }
        else
        {
            Assert.Equal(UseCaseHttpStatus.Ok, (await SaveProcessAsync()).Status);
            Assert.Single(await db.ExecutionQueueItems.Where(x => x.JobType != ExecutionQueueTypes.Notification).ToArrayAsync());
            await Assert.ThrowsAsync<ResourceVersionConflictException>(() => SaveCompanyAsync());
        }

        Assert.Equal(localFirst ? 1 : 0, await db.ModelChangeRequests.CountAsync());
        Assert.Equal(localFirst ? 0 : 1, await db.ExecutionQueueItems.CountAsync(x => x.JobType != ExecutionQueueTypes.Notification));
        Assert.Equal(data.Company.RowVersion, await db.Companies.Where(x => x.Id == data.Company.Id).Select(x => x.RowVersion).SingleAsync());
        Assert.Null(await db.BusinessProcesses.Where(x => x.Id == data.Type.Id).Select(x => x.CompanyId).SingleAsync());

        Task<UseCaseResponse> SaveCompanyAsync() => company.SaveLocalAsync(data.Company.PublicId, CompanyEdit(data.Company), Guid.NewGuid(), default);
        Task<UseCaseResponse> SaveProcessAsync() => process.SaveAsync(data.Type.PublicId, Request(data, "companyId"));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PendingCompanyPreventsFreezingANewProcessAgainstItsOldVersion()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db, approvals: false);
        db.ActionGovernancePolicies.Add(CompanyPolicy(ActionExecutionModes.Governed)); await db.SaveChangesAsync();
        var company = new CompanyModelService(db, new CrudService<Company>(db, PartialUpdateSqlFixture.Audit(db)),
            new AccessChangeTaskApplicationService(db, new Actor(data.Requester)), PartialUpdateSqlFixture.Audit(db));
        await company.SaveAsync(data.Company.PublicId, CompanyEdit(data.Company));
        var task = await db.ExecutionQueueItems.AsNoTracking().SingleAsync();
        var notices = await db.Notifications.CountAsync();
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => Service(db, data).SaveAsync(data.Type.PublicId, Request(data, "companyId")));
        Assert.Null((await db.BusinessProcesses.AsNoTracking().SingleAsync(x => x.Id == data.Type.Id)).CompanyId);
        Assert.Equal(task.PublicId, (await db.ExecutionQueueItems.AsNoTracking().SingleAsync()).PublicId);
        Assert.Equal(notices, await db.Notifications.CountAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task IndependentPendingProcessesCanReadTheSameCompany()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db, approvals: false);
        var other = new BusinessProcess { Code = "OTRO", Name = "Otro proceso", Status = "Active" };
        db.BusinessProcesses.Add(other); await db.SaveChangesAsync();
        await Service(db, data).SaveAsync(data.Type.PublicId, Request(data, "companyId"));
        var request = new PutBusinessProcessRequest { RowVersion = other.RowVersion, CompanyId = data.Company.PublicId,
            Code = other.Code, Name = other.Name, Description = other.Description, Status = other.Status,
            OperationReason = "Seleccionar la misma Empresa desde otro Proceso independiente." };
        var response = await Service(db, data).SaveAsync(other.PublicId, request);
        Assert.NotNull(Assert.IsType<BusinessProcessResponse>(response.Value).GovernedTask);
        Assert.Equal(2, await db.ExecutionQueueItems.CountAsync());
        Assert.All(await db.BusinessProcesses.AsNoTracking().ToArrayAsync(), x => Assert.Null(x.CompanyId));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CompletedRootRetainsItsCompanyScopeUntilItsOperationalChildFinishes()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db, approvals: false);
        db.ActionGovernancePolicies.Add(CompanyPolicy(ActionExecutionModes.Immediate)); await db.SaveChangesAsync();
        var service = Service(db, data);
        await service.SaveAsync(data.Type.PublicId, Request(data, "companyId"));
        var root = await db.ExecutionQueueItems.SingleAsync();
        await RunningAsync(db, root); await service.ApplyByInternalTaskIdAsync(root.Id);
        root = await db.ExecutionQueueItems.SingleAsync(); root.Status = ExecutionQueueStatuses.Completed;
        var child = new ExecutionQueueItem { ParentExecutionQueueItemId = root.Id,
            JobType = ExecutionQueueTypes.ResolveLogicalAccountRequirement, Status = ExecutionQueueStatuses.Queued, PayloadJson = "{}" };
        db.ExecutionQueueItems.Add(child); await db.SaveChangesAsync();
        var company = new CompanyModelService(db, new CrudService<Company>(db, PartialUpdateSqlFixture.Audit(db)),
            new AccessChangeTaskApplicationService(db, new Actor(data.Requester)), PartialUpdateSqlFixture.Audit(db));
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => company.SaveAsync(data.Company.PublicId, CompanyEdit(data.Company)));
        child = await db.ExecutionQueueItems.SingleAsync(x => x.Id == child.Id); child.Status = ExecutionQueueStatuses.Completed;
        await db.SaveChangesAsync();
        var saved = await company.SaveAsync(data.Company.PublicId, CompanyEdit(data.Company));
        Assert.Equal(UseCaseHttpStatus.Ok, saved.Status);
    }

    private static ActionGovernancePolicy CompanyPolicy(string mode) => new()
    {
        Code = "COMPANY-ADMISSION", Name = "Edición de Empresa", EntityType = nameof(Company),
        OperationType = ExecutionOperationTypes.UpdateAttributes, ExecutionMode = mode, RequiredApprovalCount = 0, Status = "Active"
    };
    private static PutCompanyRequest CompanyEdit(Company company) => new()
    {
        RowVersion = company.RowVersion.ToArray(), Code = company.Code, Name = company.Name,
        LegalName = company.LegalName, TaxId = company.TaxId, Description = "Cambio posterior a otra propuesta",
        OperationReason = "Editar los atributos de la Empresa."
    };
}
