using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Api.Security;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class ConnectorPartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DirectModelChangeConnectorOperationsRetainReasonAndVersion()
    {
        await using var fixture = new PartialUpdateSqlFixture
        {
            ConfigureServices = services => services.AddHttpContextAccessor()
        };
        await fixture.InitializeAsync();
        var seed = await SeedSqlMaintenanceAsync(fixture);
        var approver = await ConfigureTechnicalGovernanceAsync(fixture, nameof(Connector), 0);
        await using var db = fixture.CreateContext();
        await fixture.StartAsync(provider =>
        {
            var context = provider.GetRequiredService<SataxisDbContext>();
            var requestUser = new CurrentSysUserService(provider.GetRequiredService<IHttpContextAccessor>());
            var actor = new TechnicalApprover(approver.SysUserPublicId!.Value) { ModelSubmissionKey = requestUser.ModelSubmissionKey };
            var audit = PartialUpdateSqlFixture.Audit(context);
            var tasks = new AccessChangeTaskApplicationService(context, actor, audit: audit);
            var operations = new ConnectorOperationConfigurationService(context, audit, tasks);
            var lifecycle = new TechnicalCatalogLifecycleService(context, audit, tasks, new AccessImpactPopulationQuery(context));
            return new ConnectorsController(null!, new ExecutionQueueService(context), operations, lifecycle, new CrudService<Connector>(context, audit), null!);
        });
        fixture.SetRole(SysRoleCodes.ConnectorOperator);
        var input = await OperationsPutAsync(db, seed.Connector);
        var version = (await db.Connectors.AsNoTracking().SingleAsync()).RowVersion;
        const string reason = "Corregir el tiempo de espera de la operación";
        input["reason"] = reason;
        input["operations"]![0]!["timeoutSeconds"] = 137;
        var status = await fixture.SendAsync(HttpMethod.Put, $"/api/connectors/{seed.Connector:D}/operationconfigurations", input.ToJsonString(Json));
        Assert.True(status == HttpStatusCode.OK, fixture.LastResponseBody);
        await using var check = fixture.CreateContext();
        var proposal = await check.ModelChangeRequests.Include(x => x.Snapshot).SingleAsync();
        Assert.Equal(ModelChangeRequestStatuses.Applied, proposal.Status);
        Assert.Null(proposal.ExecutionQueueItemId);
        Assert.Contains("137", proposal.Snapshot.EffectiveJson);
        Assert.NotEqual(version, (await check.Connectors.SingleAsync()).RowVersion);
        Assert.Contains(await check.ConnectorOperationConfigurations.ToArrayAsync(), x => x.TimeoutSeconds == 137);
        Assert.False(await check.ExecutionQueueItems.AnyAsync(x => x.JobType != ExecutionQueueTypes.Notification));
        var entry = await check.AuditLogs.SingleAsync(x => x.Action == "UpdateConnectorOperationConfiguration");
        Assert.Equal(reason, entry.Justification);
        using var context = JsonDocument.Parse(entry.OperationReasonContextJson);
        Assert.Equal(proposal.PublicId, context.RootElement.GetProperty("originTaskId").GetGuid());
    }
}
