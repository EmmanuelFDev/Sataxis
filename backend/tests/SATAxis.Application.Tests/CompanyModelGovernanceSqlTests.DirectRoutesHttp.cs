using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Api.Security;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class CompanyModelGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task DirectModelChangeCompanyHttpAliasesPreserveGovernmentAndEffectiveDefinition()
    {
        await using var fixture = new PartialUpdateSqlFixture
        {
            ConfigureServices = services => services.AddHttpContextAccessor()
        };
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, company) = await SeedAsync(db);
        var audit = PartialUpdateSqlFixture.Audit(db);
        await fixture.StartAsync(provider =>
        {
            var context = provider.GetRequiredService<SataxisDbContext>();
            var current = new CurrentSysUserService(provider.GetRequiredService<IHttpContextAccessor>());
            var user = new LocalModelChangeTestActor(requester) { ModelSubmissionKey = current.ModelSubmissionKey };
            var writer = PartialUpdateSqlFixture.Audit(context);
            var crud = new CrudService<Company>(context, writer);
            var model = new CompanyModelService(context, crud, new AccessChangeTaskApplicationService(context, user, audit: writer), writer);
            return new CompaniesController(crud, null!, model);
        });
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var collection = "/api/companies";
        var route = $"{collection}/{company.PublicId:D}";

        using (var create = await fixture.Client.PostAsJsonAsync(collection, new CreateCompanyRequest
        {
            Code = "NO-HABILITADA", Name = "Alta inhabilitada", LegalName = "Alta inhabilitada"
        }))
        {
            Assert.Equal(HttpStatusCode.NotImplemented, create.StatusCode);
            Assert.Contains("COMPANY_CREATION_NOT_IMPLEMENTED", await create.Content.ReadAsStringAsync());
        }
        using (var delete = await fixture.Client.DeleteAsync(route))
            Assert.Equal(HttpStatusCode.MethodNotAllowed, delete.StatusCode);
        Assert.Empty(await db.ModelChangeRequests.AsNoTracking().ToListAsync());

        var decisions = new AccessChangeTaskApplicationService(db, new Actor(approver), audit: audit);
        var currentCompany = company;
        foreach (var (method, target, field) in new[]
        {
            (HttpMethod.Post, route + "/update", 1),
            (HttpMethod.Put, route, 2),
            (HttpMethod.Patch, route, 4)
        })
        {
            object body = field == 4
                ? new { rowVersion = currentCompany.RowVersion, operationReason = "Cambio de descripción", changes = new { description = "Descripción nueva" } }
                : Request(currentCompany, field);
            using var response = await fixture.Client.SendAsync(new HttpRequestMessage(method, target) { Content = JsonContent.Create(body) });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var receipt = (await response.Content.ReadFromJsonAsync<CompanyModelSaveResponse>())!.GovernedTask!;
            Assert.Equal("PendingApproval", receipt.ApplicationStatus);
            Assert.Null(receipt.WorkerJobId);
            Assert.Equal(currentCompany.RowVersion, (await ReadCompanyAsync()).RowVersion);
            var vote = await db.ApprovalWorkflows.AsNoTracking().SingleAsync(x => x.SourceId == receipt.Id);
            var approved = Assert.IsType<AccessChangeTaskDto>((await decisions.ApproveAsync(receipt.Id, new("Revisado", vote.PublicId))).Value);
            Assert.Equal("Applied", approved.ApplicationStatus);
            Assert.Equal("Api", approved.Executor);
            Assert.NotNull(approved.Snapshot!.EffectiveJson);
            currentCompany = await ReadCompanyAsync();
        }

        Assert.Equal("Nombre nuevo", currentCompany.Name);
        Assert.Equal("Razón social nueva", currentCompany.LegalName);
        Assert.Equal("Descripción nueva", currentCompany.Description);
        Assert.Equal("123", currentCompany.TaxId);
        Assert.Equal(3, await db.ModelChangeRequests.CountAsync(x => x.Status == ModelChangeRequestStatuses.Applied && x.ExecutionQueueItemId == null));
        Assert.False(await db.ExecutionQueueItems.AnyAsync(x => x.JobType != ExecutionQueueTypes.Notification));

        Task<Company> ReadCompanyAsync() => db.Companies.AsNoTracking().SingleAsync(x => x.Id == company.Id);
    }
}
