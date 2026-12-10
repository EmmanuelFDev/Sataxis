using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Notifications;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class BusinessEmailApprovalTests
{
    [Theory, InlineData(ApprovalDecisionModes.Any, false), InlineData(ApprovalDecisionModes.All, false), InlineData(ApprovalDecisionModes.Any, true)]
    public async Task CompletedLevelNotifiesAllDesignatedActorsAndLinksTheirOriginalPendingEvent(string mode, bool group)
    {
        await using var db = BusinessEmailDeliveryTests.CreateDb();
        await BusinessEmailDeliveryTests.ConfigureAsync(db, 1);
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true };
        db.AddInitialRoleGrants(role);
        var users = Enumerable.Range(1, 3).Select(x => new SysUser { Username = "approver" + x, Email = $"approver{x}@example.test", IsActive = true }).ToArray();
        db.SysRoles.Add(role); db.SysUsers.AddRange(users); await db.SaveChangesAsync();
        db.SysUserRoles.AddRange(users.Select(x => new SysUserRole { SysRoleId = role.Id, SysUserId = x.Id })); await db.SaveChangesAsync();
        var approvalGroup = new SysGroup { Name = "Aprobadores del nivel", IsActive = true };
        if (group)
        {
            db.SysGroups.Add(approvalGroup); await db.SaveChangesAsync();
            db.SysUserGroups.AddRange(users.Take(2).Select(x => new SysUserGroup { SysGroupId = approvalGroup.Id, SysUserId = x.Id })); await db.SaveChangesAsync();
        }
        var person = new Person { FirstName = "Ana", LastName = "Referencia de aprobación", EmployeeNumber = "MAIL-REFERENCE" };
        db.Persons.Add(person); await db.SaveChangesAsync();
        var item = new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.FormalOrganizationLifecycle, EntityType = nameof(Person), EntityId = person.Id, OperationType = "Delete",
            ProgressMessage = "Pendiente de aprobación · Alcance inicial: 0 Identidades",
            Status = ExecutionQueueStatuses.Paused, RequestedBySysUserId = users[2].Id, CreatedBySysUserId = users[2].Id,
            PayloadJson = JsonSerializer.Serialize(new { requiredApprovalCount = 2, allowRequesterSelfApproval = true,
                approvalLevels = new[] { new ApprovalLevelDefinition { Approvers = group ? [new() { GroupId = approvalGroup.PublicId }]
                        : [new() { UserId = users[0].PublicId }, new() { UserId = users[1].PublicId }], DecisionMode = mode },
                    new ApprovalLevelDefinition { UserId = users[2].PublicId } } })
        };
        db.ExecutionQueueItems.Add(item); await db.SaveChangesAsync();
        var workflow = Assert.Single(await db.ApprovalWorkflows.ToListAsync());
        var pending = Assert.Single(await db.NotificationOccurrences.Where(x => x.Kind == "ApprovalPending").ToListAsync());
        Assert.Equal(2, db.Notifications.Count(x => x.EmailType == EmailNotificationTypes.ApprovalRequested));
        Assert.All(db.Notifications.Where(x => x.EmailType == EmailNotificationTypes.ApprovalRequested), x => {
            Assert.Contains(person.FullName, x.Subject); Assert.DoesNotContain("Alcance inicial", x.Subject);
        });
        async Task VoteAsync(SysUser user)
        {
            var service = new ApprovalWorkflowService(db);
            var state = await service.DecisionStateAsync(workflow, user.Id, default);
            Assert.True(state.CanDecide, state.BlockReason);
            await service.DecideAsync("Model", item.PublicId, new Actor(user), true, "Revisado", default, workflow.PublicId,
                workflow.CurrentLevel, state.ObligationIds.FirstOrDefault() is var obligation && obligation != Guid.Empty ? obligation : null,
                workflow.ReportCycleId, Convert.ToBase64String(workflow.RowVersion));
            await db.SaveChangesAsync();
        }
        await VoteAsync(users[0]);
        if (mode == ApprovalDecisionModes.All)
        {
            Assert.Empty(db.Notifications.Where(x => x.EmailType == EmailNotificationTypes.ApprovalLevelCompleted));
            await VoteAsync(users[1]);
        }
        var levelOne = await db.Notifications.Where(x => x.EmailType == EmailNotificationTypes.ApprovalLevelCompleted).ToListAsync();
        Assert.Equal(2, levelOne.Count);
        Assert.All(levelOne, x => Assert.Contains("occurrenceId=" + pending.PublicId.ToString("D"), x.Body));
        Assert.All(levelOne, x => { Assert.Contains(person.FullName, x.Subject); Assert.Contains("Referencia de aprobaci", x.Body); Assert.DoesNotContain("Alcance inicial", x.Subject); });
        Assert.Equal(3, db.Notifications.Count(x => x.EmailType == EmailNotificationTypes.ApprovalRequested));
        Assert.Empty(db.Notifications.Where(x => x.EmailType == EmailNotificationTypes.RequestApproved));
        await VoteAsync(users[2]);
        // Simula el segundo guardado autoritativo del gate; el voto por sí solo no anuncia aprobación global.
        Assert.Empty(db.Notifications.Where(x => x.EmailType == EmailNotificationTypes.RequestApproved));
        item.ResultJson = "{\"approved\":true}"; await db.SaveChangesAsync();
        var final = Assert.Single(await db.Notifications.Where(x => x.RecipientSysUserId == users[2].Id && x.EmailType == EmailNotificationTypes.ApprovalLevelCompleted).ToListAsync());
        Assert.True(NotificationEmailPreparation.ReadContext(final).IncludesRequestApproval);
        Assert.Contains("Solicitante", NotificationEmailPreparation.ReadContext(final).ReceiptReason);
        Assert.Contains(person.FullName, final.Subject);
        Assert.Empty(db.Notifications.Where(x => x.EmailType == EmailNotificationTypes.RequestApproved));
        await db.SaveChangesAsync(); Assert.Equal(3, db.Notifications.Count(x => x.EmailType == EmailNotificationTypes.ApprovalLevelCompleted));
    }

    private sealed class Actor(SysUser user) : ICurrentSysUserService
    {
        public long? SysUserId => user.Id; public Guid? SysUserPublicId => user.PublicId; public string Username => user.Username;
        public IReadOnlyList<string> Roles => [SysRoleCodes.SuperAdministrator]; public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba de correos"; public string CorrelationId => "email-test"; public string RequestPath => "/api/accesschangetasks"; public string HttpMethod => "POST";
    }
}
