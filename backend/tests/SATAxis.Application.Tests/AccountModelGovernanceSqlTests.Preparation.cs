using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class AccountModelGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task LogicalAccountPreparationHttpRequiresAnAdministratorAndAnAvailableTarget()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var creation = await CreationSeedAsync(db, approvals: false);
        await fixture.StartAsync<PersonApplicationConnectorAccountRecipientsController>(services =>
            new(Model(services.GetRequiredService<SataxisDbContext>(), creation.Data.Requester)));
        var route = $"/api/persons/{creation.Person.PublicId}/applicationconnectoraccountrecipients/accounts";
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var request = creation.Request with
        {
            PreparationApplicationIds = [creation.Data.NewRelation.BusinessApplication.PublicId]
        };

        Assert.Equal(HttpStatusCode.Unauthorized, await fixture.SendAsync(HttpMethod.Post, route, JsonSerializer.Serialize(request, json)));
        fixture.SetRole("Consulta");
        Assert.Equal(HttpStatusCode.Forbidden, await fixture.SendAsync(HttpMethod.Post, route, JsonSerializer.Serialize(request, json)));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Post, route, JsonSerializer.Serialize(
            request with { PreparationApplicationIds = [creation.Data.OldApplication.PublicId] }, json)));
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Post, route, JsonSerializer.Serialize(request, json)));
        Assert.Single(await db.ExecutionQueueItems.AsNoTracking().ToArrayAsync());
        Assert.False(await db.Accounts.AnyAsync(x => x.PersonId == creation.Person.Id));
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LogicalAccountPreparationBindsOnlySelectedApplicationsWithoutCreatingGrants(bool hasExpectedAccess)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var creation = await CreationSeedAsync(db, approvals: false);
        if (!hasExpectedAccess)
        {
            var assignment = await db.PersonAdditionalLaborRoleAssignments.SingleAsync(x => x.PersonId == creation.Person.Id);
            db.Remove(assignment);
        }
        db.BusinessApplicationConnectors.Add(new()
        {
            BusinessApplicationId = creation.Data.OldApplication.Id,
            ConnectorId = creation.Data.NewConnector.Id
        });
        await db.SaveChangesAsync();

        var model = Model(db, creation.Data.Requester);
        var workspace = Assert.IsType<ApplicationConnectorAccountRecipientAccessWorkspace>(
            (await model.GetAsync(creation.Person.PublicId)).Value);
        Assert.Equal(hasExpectedAccess, workspace.ExpectedAccess.Count != 0);
        Assert.Equal(2, workspace.PreparationTargets!.Count(x => x.ConnectorId == creation.Data.NewConnector.PublicId));
        var response = await model.CreateAccountsByConnectorAsync(creation.Person.PublicId, creation.Request with
        {
            PreparationApplicationIds = [creation.Data.NewRelation.BusinessApplication.PublicId]
        });
        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        var task = await db.ExecutionQueueItems.SingleAsync();
        Assert.Empty(await db.Accounts.Where(x => x.PersonId == creation.Person.Id).ToArrayAsync());
        task.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        await model.ApplyCreationPlanByInternalIdAsync(task.Id);

        await using var verification = fixture.CreateContext();
        var account = await verification.Accounts.SingleAsync(x => x.PersonId == creation.Person.Id);
        var recipient = await verification.ApplicationConnectorAccountRecipients.SingleAsync(x => x.PersonId == creation.Person.Id);
        Assert.Equal(creation.Data.NewRelation.Id, recipient.BusinessApplicationConnectorId);
        var identityTask = await verification.AccessRemediationTasks.SingleAsync(x => x.AccountId == account.Id);
        Assert.Equal("GovernedAccountResolveOrLink", identityTask.RemediationType);
        Assert.Null(identityTask.TechnicalRoleId);
        Assert.Null(identityTask.TechnicalPermissionId);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PreparingExistingAccountRequiresItsApprovalAndKeepsUnrelatedRecipients()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var data = await SeedAsync(db, approvals: true);
        data.Account.Status = "Active";
        var assignment = await db.PersonAdditionalLaborRoleAssignments.SingleAsync(x => x.PersonId == data.Person.Id);
        db.Remove(assignment);
        var applicationId = await db.BusinessApplications.Where(x => x.Id == data.NewRelation.BusinessApplicationId)
            .Select(x => x.PublicId).SingleAsync();
        await db.SaveChangesAsync();

        var model = Model(db, data.Requester);
        var request = new SaveAccountModelRequest
        {
            RowVersion = data.Account.RowVersion,
            Username = data.Account.Username,
            Status = "Active",
            Notes = data.Account.Notes,
            Preparation = new(data.NewConnector.PublicId, [applicationId]),
            OperationReason = "Preparar el receptor antes de asignar el acceso"
        };
        var response = await model.SaveModelAsync(data.Person.PublicId, data.Account.PublicId, request);
        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        var task = await db.ExecutionQueueItems.SingleAsync();
        var approval = await db.ApprovalWorkflows.SingleAsync();
        Assert.False(await db.ApplicationConnectorAccountRecipients.AnyAsync(x => x.BusinessApplicationConnectorId == data.NewRelation.Id));
        var decision = await new AccessChangeTaskApplicationService(db, new Actor(data.Approver)).ApproveAsync(
            task.PublicId, new("Aprobar preparación", approval.PublicId));
        Assert.Equal(UseCaseHttpStatus.Ok, decision.Status);
        task.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        await model.ApplyModelByInternalIdAsync(task.Id);

        await using var verification = fixture.CreateContext();
        var recipients = await verification.ApplicationConnectorAccountRecipients.Where(x => x.PersonId == data.Person.Id).ToArrayAsync();
        Assert.Equal(2, recipients.Length);
        Assert.Contains(recipients, x => x.Id == data.OldRecipient.Id && x.Status == "Inactive");
        Assert.Contains(recipients, x => x.BusinessApplicationConnectorId == data.NewRelation.Id && x.Status == "Active");
        var identityTask = await verification.AccessRemediationTasks.SingleAsync(x => x.AccountId == data.Account.Id);
        Assert.Equal("GovernedAccountResolveOrLink", identityTask.RemediationType);
    }
}
