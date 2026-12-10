using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class OrganizationUnitModelGovernanceSqlTests
{
    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task DescriptionPatchRetainsInactiveTypeButCannotSelectAnotherInactiveType(bool governed)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var data = await SeedAsync(db, approvals: governed);
        data.Type.Status = "Inactive";
        data.OtherType.Status = "Inactive";
        await db.SaveChangesAsync();

        var audit = PartialUpdateSqlFixture.Audit(db);
        var model = governed ? Service(db, data) : new OrganizationTreeAdministrationService(db, Lifecycle(db, data),
            new AccessChangeTaskApplicationService(db, new LocalModelChangeTestActor(data.Requester).ForSubmission(), audit: audit), audit);
        var selectedType = await model.GetOptionsAsync("types",1,20,null,null,data.Type.PublicId);
        Assert.Equal("Inactive",Assert.Single(selectedType.Items).Status);
        Assert.Empty((await model.GetOptionsAsync("types",1,20,null,null,null)).Items);

        var current = (await model.GetUpdateAsync(data.Unit.PublicId))!;
        var patchJson = JsonSerializer.SerializeToElement(new {
            rowVersion = Convert.ToBase64String(current.RowVersion),
            operationReason = "Corregir descripción de la Unidad",
            changes = new { description = "Descripción corregida" }
        });
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var patch = PartialUpdateContract<PutOrganizationUnitRequest>.Read(patchJson, json);
        var update = PartialUpdateContract<PutOrganizationUnitRequest>.Apply(current, patch, json);
        Assert.DoesNotContain("organizationUnitTypeId", update.RequestedProperties ?? [], StringComparer.OrdinalIgnoreCase);
        var result = await model.UpdateAsync("unit", data.Unit.PublicId, update.ToCommand());
        Assert.True((int)result.Status < 400);
        var receipt = Assert.IsType<OrganizationUnitSaveResponse>(result.Value);
        if (governed)
        {
            Assert.False(receipt.Saved);
            var task = await db.ExecutionQueueItems.SingleAsync();
            await ApproveAllAsync(db, data, task);
            await RunningAsync(db, task);
            await model.ApplyModelByInternalTaskIdAsync(task.Id);
            task.Status = ExecutionQueueStatuses.Completed;
            await db.SaveChangesAsync();
        }
        else
        {
            Assert.True(receipt.Saved);
            Assert.Equal(ModelChangeRequestStatuses.Applied, receipt.GovernedTask?.ApplicationStatus);
            Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        }

        await using var verify = fixture.CreateContext();
        var saved = await verify.OrganizationUnits.AsNoTracking().SingleAsync(x => x.Id == data.Unit.Id);
        Assert.Equal("Descripción corregida", saved.Description);
        Assert.Equal(data.Type.Id, saved.OrganizationUnitTypeId);

        var rejected = await model.UpdateAsync("unit", data.Unit.PublicId,
            Request(data, "name") with { OrganizationUnitTypeId = data.OtherType.PublicId, RowVersion = saved.RowVersion });
        Assert.Equal(UseCaseHttpStatus.BadRequest, rejected.Status);
        Assert.Equal(data.Type.Id, (await verify.OrganizationUnits.AsNoTracking().SingleAsync(x => x.Id == data.Unit.Id)).OrganizationUnitTypeId);
    }
}
