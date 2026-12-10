using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Configuration;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class AgileExpirationPublicIdentifierTests
{
    [Fact]
    public async Task AcknowledgingCompletedExpirationDoesNotRequireGeneralReason()
    {
        await using var db = CreateDb();
        db.SystemParameters.Add(new SystemParameter { Key = GovernanceParameterKeys.OperationReasonMode, Value = "Required" });
        var task = new ExecutionQueueItem
        {
            EntityType = "AgileExpiration:AgileTribe:1", JobType = ExecutionQueueTypes.AccessModelReconciliation,
            Status = ExecutionQueueStatuses.Completed, PayloadJson = "{\"requiresAcknowledgement\":true}",
            ResultJson = "{\"acknowledged\":false}"
        };
        db.ExecutionQueueItems.Add(task);
        await db.SaveChangesAsync();
        var service = new AgileExpirationService(db, PartialUpdateSqlFixture.Audit(db));

        Assert.Equal(UseCaseHttpStatus.Ok, (await service.AcknowledgeAsync(task.PublicId)).Status);
        Assert.Equal(string.Empty, (await db.AuditLogs.SingleAsync()).Justification);
        Assert.Contains("\"acknowledged\":true", (await db.ExecutionQueueItems.SingleAsync()).ResultJson);
    }

    [Fact]
    public async Task EndDateSchedulesTheExactSelectedInstant()
    {
        var now = new DateTimeOffset(2026, 9, 7, 12, 0, 0, TimeSpan.Zero);
        await using var db = CreateDb();
        db.AgileTribes.Add(new AgileTribe
        {
            Id = 11,
            PublicId = Guid.NewGuid(),
            Code = "TR-EXACT",
            Name = "Tribu con cierre exacto",
            Status = "Activo",
            EndDate = now.AddHours(2).AddSeconds(17).ToOffset(TimeSpan.FromHours(-3))
        });
        await db.SaveChangesAsync();

        var service = new AgileExpirationService(db);
        Assert.Equal(1, await service.DiscoverDueAsync(now));

        var task = await db.ExecutionQueueItems.AsNoTracking().SingleAsync();
        Assert.Equal(now.AddHours(2).AddSeconds(17), task.AvailableAt);
        Assert.Equal(ExecutionQueueStatuses.Scheduled, task.Status);
        Assert.Equal(ExecutionOperationTypes.Expire, task.OperationType);
        using var payload = System.Text.Json.JsonDocument.Parse(task.PayloadJson);
        Assert.Equal(0, payload.RootElement.GetProperty("requiredApprovalCount").GetInt32());
    }

    [Fact]
    public async Task ReachingAStartDateQueuesOneIdempotentReconciliationPerSource()
    {
        var now = DateTimeOffset.UtcNow.AddDays(2);
        var start = now.AddDays(-1);
        await using var db = CreateDb();
        var person = new Person { Id = 21, PublicId = Guid.NewGuid(), EmployeeNumber = "P-21", FirstName = "Ana", LastName = "Inicio", EmploymentStatus = "Active" };
        var tribe = new AgileTribe { Id = 22, PublicId = Guid.NewGuid(), Code = "TR-START", Name = "Tribu programada", Status = "Activo", StartDate = start };
        var role = new AgileRole { Id = 23, PublicId = Guid.NewGuid(), Code = "ROLE-START", Name = "Rol programado", Status = "Activo" };
        db.AddRange(person, tribe, role);
        db.Add(new AgileStructureRoleConfiguration
        {
            StructureType = "Tribe", TribeId = tribe.Id, AgileRoleId = role.Id,
            Status = "Activo", CreatedAt = now.AddDays(-1)
        });
        db.PersonAgileRoleAssignments.Add(new PersonAgileRoleAssignment
        {
            Id = 24,
            PublicId = Guid.NewGuid(),
            PersonId = person.Id,
            EmployeeNumber = person.EmployeeNumber,
            PersonDisplayName = person.FullName,
            TribeId = tribe.Id,
            TribeCode = tribe.Code,
            TribeName = tribe.Name,
            AgileRoleId = role.Id,
            AgileRoleCode = role.Code,
            AgileRoleName = role.Name,
            StructureType = "Tribe",
            AssignmentMode = "Temporal",
            StartDate = start,
            CreatedAt = now.AddDays(-1),
            Status = "Activo"
        });
        await db.SaveChangesAsync();

        var service = new AgileExpirationService(db);
        Assert.Equal(2, await service.DiscoverDueAsync(now));
        Assert.Equal(0, await service.DiscoverDueAsync(now));

        var tasks = await db.ExecutionQueueItems.AsNoTracking().OrderBy(x => x.EntityType).ToListAsync();
        Assert.Equal(2, tasks.Count);
        Assert.All(tasks, task =>
        {
            Assert.StartsWith("AgileActivation:", task.EntityType, StringComparison.Ordinal);
            Assert.Equal(ExecutionQueueTypes.AccessModelReconciliation, task.JobType);
            Assert.Equal(ExecutionOperationTypes.Activate, task.OperationType);
            Assert.Equal(ExecutionQueueStatuses.Queued, task.Status);
            Assert.Contains("\"personIds\":[21]", task.PayloadJson, StringComparison.Ordinal);
        });
        Assert.Contains(tasks, task => task.EntityType.Contains("AgileTribe", StringComparison.Ordinal));
        Assert.Contains(tasks, task => task.EntityType.Contains("PersonAgileRoleAssignment", StringComparison.Ordinal));
    }

    [Fact]
    public async Task StartDateUsesItsExactOffsetRegardlessOfTheConfiguredTimeZone()
    {
        await using var db = CreateDb();
        var timeZone = FindTimeZone("Argentina Standard Time", "America/Argentina/Buenos_Aires");
        db.SystemParameters.Add(new SystemParameter
        {
            Key = SystemTimeZoneParameter.Key,
            Value = timeZone.Id,
            ValueType = "String",
            Group = "General"
        });
        db.AgileTribes.Add(new AgileTribe
        {
            Id = 31,
            PublicId = Guid.NewGuid(),
            Code = "TR-LOCAL-START",
            Name = "Tribu con inicio local",
            Status = "Activo",
            StartDate = new DateTimeOffset(2026, 9, 17, 9, 17, 43, TimeSpan.FromHours(-3))
        });
        await db.SaveChangesAsync();
        // El calendario representa una fuente que existía antes de septiembre.
        (await db.AgileTribes.SingleAsync()).CreatedAt = new DateTimeOffset(2026, 9, 16, 0, 0, 0, TimeSpan.Zero);
        await db.SaveChangesAsync();
        var service = new AgileExpirationService(db);

        Assert.Equal(1, await service.DiscoverDueAsync(
            new DateTimeOffset(2026, 9, 17, 0, 30, 0, TimeSpan.Zero)));
        Assert.All(await db.ExecutionQueueItems.ToArrayAsync(), x => Assert.Equal(ExecutionQueueStatuses.Completed, x.Status));

        var start = new DateTimeOffset(2026, 9, 17, 12, 17, 43, TimeSpan.Zero);
        Assert.Equal(0, await service.DiscoverDueAsync(start.AddTicks(-1)));
        Assert.Equal(1, await service.DiscoverDueAsync(start));
        var task = await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.RequestSource == "SATAxis.AgileValidity");
        Assert.Equal(start, task.AvailableAt);
        Assert.Equal(ExecutionOperationTypes.Activate, task.OperationType);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PublicSourceIdIsTranslatedToInternalPolicyKeyAndReturnedToTheClient()
    {
        var publicId = Guid.NewGuid();
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var tribe = new AgileTribe
        {
            PublicId = publicId,
            Code = "TR-41",
            Name = "Tribu Pública",
            Status = "Activo"
        };
        db.AgileTribes.Add(tribe);
        await db.SaveChangesAsync();
        var service = new AgileExpirationService(db, PartialUpdateSqlFixture.Audit(db));

        var response = await service.UpdatePolicyAsync(
            "AgileTribe",
            publicId,
            NewPolicy(AgileExpirationPolicies.Automatic, 12, 2));

        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        var parameter = await db.SystemParameters.IgnoreQueryFilters().SingleAsync();
        Assert.Equal($"AgileExpirationPolicy:AgileTribe:{tribe.Id}", parameter.Key);
        Assert.DoesNotContain(publicId.ToString(), parameter.Key, StringComparison.OrdinalIgnoreCase);
        var policy = Assert.Single((await service.GetPoliciesAsync()).Where(item => item.IsOverride));
        Assert.Equal(publicId, policy.SourceId);
        Assert.Equal("Tribu Pública", policy.SourceName);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DeletedSourceStillUsesItsPublicIdToRemoveAStaleOverride()
    {
        var publicId = Guid.NewGuid();
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var tribe = new AgileTribe
        {
            PublicId = publicId,
            Code = "TR-73",
            Name = "Tribu Eliminada",
            Status = "Activo"
        };
        db.AgileTribes.Add(tribe);
        await db.SaveChangesAsync();
        var service = new AgileExpirationService(db, PartialUpdateSqlFixture.Audit(db));
        await service.UpdatePolicyAsync(
            "AgileTribe",
            publicId,
            NewPolicy(AgileExpirationPolicies.ReviewBeforeExpiration));
        tribe.IsDeleted = true;
        await db.SaveChangesAsync();

        var policies = await service.GetPoliciesAsync();
        var policy = Assert.Single(policies.Where(item => item.IsOverride));
        Assert.Equal(publicId, policy.SourceId);
        Assert.Null(policy.SourceName);

        var response = await service.RemoveOverrideAsync("AgileTribe", publicId);

        Assert.Equal(UseCaseHttpStatus.NoContent, response.Status);
        Assert.True((await db.SystemParameters.IgnoreQueryFilters().SingleAsync()).IsDeleted);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SavingAPolicyAfterItsRemovalCreatesANewParameterRow()
    {
        var publicId = Guid.NewGuid();
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        db.AgileTribes.Add(new AgileTribe
        {
            PublicId = publicId,
            Code = "TR-74",
            Name = "Tribu con política renovada",
            Status = "Activo"
        });
        await db.SaveChangesAsync();
        var service = new AgileExpirationService(db, PartialUpdateSqlFixture.Audit(db));

        await service.UpdatePolicyAsync(
            "AgileTribe",
            publicId,
            NewPolicy(AgileExpirationPolicies.ReviewBeforeExpiration));
        var original = await db.SystemParameters.SingleAsync();
        original.IsDeleted = true;
        original.DeletedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();

        var response = await service.UpdatePolicyAsync(
            "AgileTribe",
            publicId,
            NewPolicy(AgileExpirationPolicies.AutomaticWithAcknowledgement));

        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        var rows = await db.SystemParameters.IgnoreQueryFilters().OrderBy(x => x.Id).ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.True(rows[0].IsDeleted);
        Assert.False(rows[1].IsDeleted);
        Assert.Equal(rows[0].Key, rows[1].Key);
    }

    [Fact]
    public async Task AuthorizedExpirationDoesNotRequestAnotherApprovalEvenIfAnExpirePolicyExists()
    {
        var now = new DateTimeOffset(2026, 9, 7, 12, 0, 0, TimeSpan.Zero);
        await using var db = CreateDb();
        var tribe = new AgileTribe
        {
            Id = 81,
            PublicId = Guid.NewGuid(),
            Code = "TR-GOVERNED-EXPIRATION",
            Name = "Tribu con vencimiento gobernado",
            Status = "Activo",
            EndDate = now.UtcDateTime.Date.AddDays(-1)
        };
        var approverRole = new SysRole
        {
            Code = SysRoleCodes.SuperAdministrator,
            Name = "Administrador aprobador",
            IsActive = true
        };
        var approver = new SysUser
        {
            Username = "aprobador-vencimiento-agile",
            DisplayName = "Aprobador vencimiento Agile",
            IsActive = true
        };
        var policy = new ActionGovernancePolicy
        {
            Code = "AGILE_TRIBE_EXPIRE",
            Name = "Vencimiento de Tribe",
            EntityType = ModelActionExecutionPolicies.AgileTribeEntityType,
            OperationType = ExecutionOperationTypes.Expire,
            ExecutionMode = ActionExecutionModes.Governed,
            RequiredApprovalCount = 1,
            Status = GovernancePolicyStatuses.Active
        };
        db.AddRange(tribe, approverRole, approver);
        await db.SaveChangesAsync();
        db.SysUserRoles.Add(new SysUserRole { SysUserId = approver.Id, SysRoleId = approverRole.Id });
        await db.SaveChangesAsync();
        policy.ApprovalLevels = [new() { UserId = approver.PublicId }];
        db.ActionGovernancePolicies.Add(policy); await db.SaveChangesAsync();

        Assert.Equal(1, await new AgileExpirationService(db).DiscoverDueAsync(now));

        var task = await db.ExecutionQueueItems.AsNoTracking().SingleAsync();
        Assert.Equal(ExecutionOperationTypes.Expire, task.OperationType);
        Assert.Equal(ExecutionQueueStatuses.Queued, task.Status);
        using var payload = System.Text.Json.JsonDocument.Parse(task.PayloadJson);
        Assert.Equal(0, payload.RootElement.GetProperty("requiredApprovalCount").GetInt32());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, payload.RootElement.GetProperty("actionGovernancePolicyId").ValueKind);
        Assert.False(await new SATAxis.Infrastructure.Operations.ApprovalWorkflowService(db).CanDecideAsync("Model", task.PublicId, approver.Id, default));

        policy.RequiredApprovalCount = 0;
        policy.ApprovalLevels = [];
        await db.SaveChangesAsync();
        Assert.Equal(0, await new AgileExpirationService(db).DiscoverDueAsync(now));
        db.ChangeTracker.Clear();
        var preserved = await db.ExecutionQueueItems.AsNoTracking().SingleAsync();
        using var preservedPayload = System.Text.Json.JsonDocument.Parse(preserved.PayloadJson);
        Assert.Equal(0, preservedPayload.RootElement.GetProperty("requiredApprovalCount").GetInt32());
    }

    private static PutAgileExpirationPolicyRequest NewPolicy(string policy, int noticeDays = 15, int graceDays = 3)
        => new() { RowVersion = SATAxis.Application.Common.LogicalResourceVersion.Encode(0),
            Policy = policy, NoticeDays = noticeDays, GraceDays = graceDays };

    private static SataxisDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"agile-expiration-public-id-{Guid.NewGuid():N}")
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new SataxisDbContext(options);
    }

    private static TimeZoneInfo FindTimeZone(params string[] ids)
    {
        foreach (var id in ids)
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (TimeZoneNotFoundException)
            {
            }
        }
        throw new InvalidOperationException($"No se encontró ninguna zona horaria de prueba: {string.Join(", ", ids)}.");
    }
}
