using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

public sealed partial class SysSecurityModelGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false), InlineData(true)]
    public async Task GroupUserAliasEvents194KeepTheCanonicalAssignmentAndNotifyOnlyTheRequester(bool queued)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext(); var data = await SeedAsync(setup);
        await using var db = new SataxisDbContext(fixture.Options, new Actor(data.Requester));
        await SecurityNoticeMode194Async(db, data.Approver, queued);
        var service = Service(db, data.Requester);
        foreach (var selection in new[] { new[] { data.Approver.PublicId }, Array.Empty<Guid>() })
        {
            var current = (await service.GetGroupAsync(data.Group.PublicId))!;
            var writer = queued ? service : Service(db, data.Requester, local: true);
            var response = await writer.UpdateGroupAsync(current.Id, new PutSysGroupRequest
            {
                Code = current.Code, Name = current.Name, Description = current.Description,
                GroupSource = current.GroupSource, ExternalAccountName = current.ExternalAccountName, IsActive = current.IsActive,
                RowVersion = current.RowVersion, OperationReason = TestOperationReason,
                SysRoleIds = current.SysRoleIds, SysRoleCollectionVersion = current.SysRoleCollectionVersion,
                SysUserIds = selection, SysUserCollectionVersion = current.SysUserCollectionVersion
            });
            Assert.True(response.Status == OperationStatus.Success, response.Error);
            await FinishSecurityNotice194Async(db, service, data.Approver, response.Value!.GovernedTask?.Id, queued);
            Assert.Equal(selection, (await service.GetGroupAsync(current.Id))!.SysUserIds);
        }
        var facts = await CatalogFacts194Async(db, data.Group.PublicId);
        Assert.Equal(2, facts.Length);
        foreach (var fact in facts)
        {
            Assert.Equal("ProcessResult", fact.Kind);
            Assert.Equal(data.Requester.Id, Assert.Single(await db.UserNotifications.Where(x => x.NotificationOccurrenceId == fact.Id).ToArrayAsync()).RecipientSysUserId);
        }
        Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceType == "Model" && x.Kind == "ProcessResult").ToArrayAsync());
    }
}
