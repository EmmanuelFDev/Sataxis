using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Api.Security;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class BusinessProcessGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task DirectModelChangeHttpValidatesAndAppliesTwoHundredDistinctFailedRequests()
    {
        const string reason = "Prueba funcional del límite de reintento";
        const string validate = "/api/accesschangetasks/retryapplication/validate";
        ICurrentSysUserService? operatorActor = null;
        await using var fixture = new PartialUpdateSqlFixture
        {
            ConfigureServices = services =>
            {
                services.AddScoped(_ => operatorActor ?? throw new InvalidOperationException("Falta el operador de prueba."));
                services.AddScoped<IChangeTaskAuthorization, ChangeTaskAuthorization>();
            }
        };
        await fixture.InitializeAsync();
        await using var seed = fixture.CreateContext();
        var data = await SeedAsync(seed, approvals: false);
        operatorActor = await ChangeTaskTestActor.CreateAsync(seed);
        await seed.Database.ExecuteSqlRawAsync("""
            ALTER TABLE [sataxis].[BusinessProcess] ADD CONSTRAINT [CK_P200_HTTP_BATCH]
            CHECK ([Code] NOT LIKE 'P200B-%' OR [Status] <> 'Active')
            """);
        try
        {
            for (var number = 1; number <= 201; number++)
            {
                await using var context = fixture.CreateContext();
                var result = await Service(context, data).CreateLocalAsync(
                    new(null, $"P200B-{number:D3}", $"Proceso de prueba {number}", "", "Active", reason), Guid.NewGuid(), default);
                var task = Assert.IsType<BusinessProcessResponse>(result.Value).GovernedTask!;
                Assert.Equal(ModelChangeRequestStatuses.Failed, task.ApplicationStatus);
            }
        }
        finally
        {
            await seed.Database.ExecuteSqlRawAsync("ALTER TABLE [sataxis].[BusinessProcess] DROP CONSTRAINT [CK_P200_HTTP_BATCH]");
        }

        var failed = await seed.ModelChangeRequests.AsNoTracking().OrderBy(x => x.Id).ToArrayAsync();
        var selection = failed.Select(x => new RetryApplicationItem(x.PublicId, Convert.ToBase64String(x.RowVersion))).ToArray();
        Assert.Equal(201, selection.Length);
        await fixture.StartAsync(services =>
        {
            var db = services.GetRequiredService<SataxisDbContext>();
            return new AccessChangeTasksController(new AccessChangeTaskApplicationService(db,
                services.GetRequiredService<ICurrentSysUserService>(), audit: PartialUpdateSqlFixture.Audit(db)), null!);
        });
        fixture.SetRole(operatorActor.Roles.Single());

        using (var excess = await fixture.Client.PostAsJsonAsync(validate, new ValidateRetryApplicationsRequest(selection, reason)))
            Assert.Equal(HttpStatusCode.BadRequest, excess.StatusCode);
        var allowed = new ValidateRetryApplicationsRequest(selection[..200], reason);
        using (var admitted = await fixture.Client.PostAsJsonAsync(validate, allowed))
            Assert.True(admitted.StatusCode == HttpStatusCode.OK, await admitted.Content.ReadAsStringAsync());
        Assert.Equal(201, await seed.ModelChangeAttempts.CountAsync());

        foreach (var item in allowed.Items)
        {
            using var response = await fixture.Client.PostAsJsonAsync($"/api/accesschangetasks/{item.Id:D}/retryapplication",
                new RetryModelApplicationRequest(item.RowVersion, reason));
            Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
            var result = (await response.Content.ReadFromJsonAsync<AccessChangeTaskDto>())!;
            Assert.Equal(item.Id, result.Id);
            Assert.Equal(ModelChangeRequestStatuses.Applied, result.ApplicationStatus);
        }

        var first = selection[0];
        using (var replay = await fixture.Client.PostAsJsonAsync($"/api/accesschangetasks/{first.Id:D}/retryapplication",
            new RetryModelApplicationRequest(first.RowVersion, reason)))
            Assert.Equal(HttpStatusCode.Conflict, replay.StatusCode);

        await using var verify = fixture.CreateContext();
        Assert.Equal(200, await verify.ModelChangeRequests.CountAsync(x => x.Status == ModelChangeRequestStatuses.Applied));
        var remaining = await verify.ModelChangeRequests.SingleAsync(x => x.Status == ModelChangeRequestStatuses.Failed);
        Assert.Equal(selection[^1].Id, remaining.PublicId);
        Assert.Equal(selection[^1].RowVersion, Convert.ToBase64String(remaining.RowVersion));
        Assert.Equal(201, await verify.ModelChangeAttempts.CountAsync(x => x.Result == "Failed"));
        Assert.Equal(200, await verify.ModelChangeAttempts.CountAsync(x => x.Result == "Applied"));
        Assert.Equal(200, await verify.ModelChangeSnapshots.CountAsync(x => x.EffectiveJson != null));
        Assert.Equal(200, await verify.BusinessProcesses.CountAsync(x => x.Code.StartsWith("P200B-") && !x.CreationPending && x.Status == "Active"));
        Assert.False(await verify.ExecutionQueueItems.AnyAsync(x => x.JobType != ExecutionQueueTypes.Notification));
    }
}
