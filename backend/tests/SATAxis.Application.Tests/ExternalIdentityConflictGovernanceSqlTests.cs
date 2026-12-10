using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ExternalIdentityConflictGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RealSqlCollisionCreatesAnOperationalReviewWithoutApprovalOrRelinkingAccounts()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        var requester = new SysUser { Username = "solicita", Email = "solicita@example.invalid", DisplayName = "Solicitante", IsActive = true };
        var approver = new SysUser { Username = "aprueba", Email = "aprueba@example.invalid", DisplayName = "Aprobador", IsActive = true };
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true };
        var platform = new TechnicalPlatform { Code = "PLATAFORMA", Name = "Plataforma SQL aislada", Status = "Active" };
        var firstPerson = new Person { EmployeeNumber = "PRIMERA", FirstName = "Primera", LastName = "Persona" };
        var secondPerson = new Person { EmployeeNumber = "SEGUNDA", FirstName = "Segunda", LastName = "Persona" };
        db.AddRange(requester, approver, role, platform, firstPerson, secondPerson, new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" });
        await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "SQL", Name = "SQL temporal", TechnicalPlatformId = platform.Id,
            Type = TechnicalConnectionTypes.SqlServer, Status = "Active",
            ConfigurationJson = JsonSerializer.Serialize(new { connectionString = db.Database.GetDbConnection().ConnectionString, sqlEncrypt = false }) };
        var application = new BusinessApplication { Code = "APLICACION", Name = "Aplicación de prueba", Status = "Active" };
        var first = new Account { PersonId = firstPerson.Id, TechnicalPlatformId = platform.Id, Username = "primera", NormalizedUsername = "PRIMERA", Status = "Active" };
        var second = new Account { PersonId = secondPerson.Id, TechnicalPlatformId = platform.Id, Username = "segunda", NormalizedUsername = "SEGUNDA", Status = "Active" };
        db.AddRange(connection, application, first, second,
            new SysUserRole { SysUserId = requester.Id, SysRoleId = role.Id }, new SysUserRole { SysUserId = approver.Id, SysRoleId = role.Id });
        await db.SaveChangesAsync();
        var connector = new Connector { Code = "CONSULTA", Name = "Consulta SQL de identidad", TechnicalConnectionId = connection.Id,
            Status = "Active", ReadOnlyMode = true,
            OperationalConfigurationJson = JsonSerializer.Serialize(new { accountSource = "SqlQuery",
                lookupByNameCommandTemplate = "SELECT N'OBJETO-COMPARTIDO' AS ExternalAccountId, @UserName AS ResolvedAccountName;",
                lookupByExternalIdCommandTemplate = "SELECT @ExternalAccountId AS ExternalAccountId, @UserName AS ResolvedAccountName;" }) };
        var policy = new ActionGovernancePolicy { Code = "INVESTIGAR", Name = "Revisar colisión de identidad",
            EntityType = nameof(AccountTechnicalConnection), OperationType = ExecutionOperationTypes.Reconcile,
            ExecutionMode = ActionExecutionModes.Governed, Status = GovernancePolicyStatuses.Active,
            RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = approver.PublicId }] };
        db.AddRange(connector, policy); await db.SaveChangesAsync();
        await db.Entry(connector).Reference(x => x.TechnicalConnection).LoadAsync();
        db.Add(new BusinessApplicationConnector { BusinessApplicationId = application.Id, ConnectorId = connector.Id });
        var identification = ConnectorAccountIdentification.From(connector, application.Id);
        var firstIdentity = new AccountTechnicalConnection { AccountId = first.Id, ConnectorId = connector.Id, TechnicalConnectionId = connection.Id,
            ExternalAccountId = "OBJETO-COMPARTIDO", ExternalAccountIdType = identification.ExternalAccountIdType,
            ExternalScope = identification.ExternalAccountScope, ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified };
        var secondIdentity = new AccountTechnicalConnection { AccountId = second.Id, ConnectorId = connector.Id, TechnicalConnectionId = connection.Id,
            ExternalAccountIdType = identification.ExternalAccountIdType, ExternalScope = identification.ExternalAccountScope,
            ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.PendingResolution };
        db.AddRange(firstIdentity, secondIdentity); await db.SaveChangesAsync();
        var impact = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, null!);
        var resolution = await impact.ResolveSqlAccountForCaptureAsync(second, connector, application.Id, default);
        Assert.Null(resolution.ExternalAccountId);
        var task = await db.AccessRemediationTasks.SingleAsync();
        Assert.Equal("ExternalIdentityConflict", task.RemediationType); Assert.Equal(AccessRemediationStatuses.Created, task.Status);
        Assert.Empty(task.GovernancePolicyIds); Assert.Equal(0, task.RequiredApprovalCount);
        Assert.Equal(secondIdentity.Id, task.AccountTechnicalConnectionId); Assert.True(task.IsDryRunOnly); Assert.False(task.IsAutomatic);
        Assert.Empty(await db.ApprovalWorkflows.Where(x => x.SourceId == task.PublicId).ToArrayAsync());
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        await using var verify = fixture.CreateContext();
        var saved = await verify.AccessRemediationTasks.SingleAsync(); Assert.Equal(AccessRemediationStatuses.Created, saved.Status);
        var identities = await verify.AccountTechnicalConnections.OrderBy(x => x.Id).ToArrayAsync();
        Assert.Equal("OBJETO-COMPARTIDO", identities[0].ExternalAccountId); Assert.True(string.IsNullOrEmpty(identities[1].ExternalAccountId));
        Assert.All(identities, x => Assert.Equal(AccountTechnicalConnectionResolutionStatuses.Conflict, x.ResolutionStatus));
        Assert.Empty(await verify.ExecutionQueueItems.ToArrayAsync());
        Assert.Null((await impact.ResolveSqlAccountForCaptureAsync(second, connector, application.Id, default)).ExternalAccountId);
        await using var repeated = fixture.CreateContext(); Assert.Single(await repeated.AccessRemediationTasks.ToArrayAsync());
        Assert.Empty(await repeated.ApprovalWorkflows.ToArrayAsync()); Assert.Empty(await repeated.ExecutionQueueItems.ToArrayAsync());
    }

    private sealed class Actor(SysUser user) : ICurrentSysUserService
    {
        public long? SysUserId => user.Id; public Guid? SysUserPublicId => user.PublicId; public string Username => user.Username;
        public IReadOnlyList<string> Roles => [SysRoleCodes.SuperAdministrator]; public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba SQL de colisión"; public string CorrelationId => "colision-gobierno";
        public string RequestPath => "/api/accessremediationtasks"; public string HttpMethod => "POST";
    }
}
