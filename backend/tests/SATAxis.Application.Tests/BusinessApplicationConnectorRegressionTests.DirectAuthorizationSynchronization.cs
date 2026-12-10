using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Access;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class BusinessApplicationConnectorRegressionTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, true, "Active")]
    [InlineData(false, false, "Active")]
    [InlineData(true, true, "Active")]
    [InlineData(true, false, "Active")]
    [InlineData(false, true, "Expired")]
    [InlineData(true, true, "Expired")]
    [InlineData(false, true, "Future")]
    [InlineData(true, true, "Future")]
    [InlineData(false, true, "Closed")]
    [InlineData(true, true, "Closed")]
    [InlineData(false, true, "OtherAccount")]
    [InlineData(true, true, "OtherAccount")]
    [InlineData(false, true, "SharedIdentity")]
    [InlineData(true, true, "SharedIdentity")]
    [InlineData(false, true, "ActiveAndModel")]
    [InlineData(false, false, "ActiveAndModel")]
    [InlineData(true, true, "ActiveAndModel")]
    [InlineData(true, false, "ActiveAndModel")]
    public async Task SynchronizationRespectsOriginalDirectAuthorizationAcrossContextsSql(
        bool roleTarget, bool present, string sourceState)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var connectionContext = fixture.CreateContext();
        var executable = ResolveExternalProcessAdapterPath();
        var command = JsonSerializer.Serialize(new { executable, arguments = new[] { "success" },
            workingDirectory = Path.GetDirectoryName(executable), successExitCodes = new[] { 0 } });
        var (seed, definition) = await CreateExternalResolutionTestContextAsync("CommandLine", "CommandLine",
            command, connectionContext.Database.GetConnectionString());
        long personId, accountId, recipientId, sourceId;
        byte[] sourceVersion;
        var validFrom = DateTimeOffset.UtcNow.AddDays(sourceState == "Future" ? 2 : -2);
        var validUntil = DateTimeOffset.UtcNow.AddDays(sourceState == "Expired" ? -1 : 10);
        await using (seed)
        {
            var connector = await seed.Connectors.Include(x => x.TechnicalConnection).SingleAsync();
            connector.ReadOnlyMode = false;
            connector.SupportsRemediation = true;
            var person = new Person { EmployeeNumber = "DIRECT", FirstName = "Ana", LastName = "Autorizada" };
            var approver = new SysUser { Username = "aprueba-directo", Email = "directo@example.invalid", IsActive = true };
            var systemRole = new SysRole { Code = SysRoleCodes.IamAdministrator, Name = "Administrador", IsActive = true };
            seed.AddRange(person, approver, systemRole);
            await seed.SaveChangesAsync();
            seed.Add(new SysUserRole { SysUserId = approver.Id, SysRoleId = systemRole.Id });
            var account = new Account { PersonId = person.Id, Username = "directa",
                TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId };
            var other = new Account { PersonId = person.Id, Username = "otra",
                TechnicalPlatformId = account.TechnicalPlatformId };
            seed.AddRange(account, other);
            await seed.SaveChangesAsync();
            var identity = new AccountTechnicalConnection { AccountId = account.Id, ConnectorId = connector.Id,
                TechnicalConnectionId = connector.TechnicalConnectionId,
                ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified,
                ExternalAccountId = "EXT-directa", ExternalAccountIdType = "TestId" };
            seed.Add(identity);
            await seed.SaveChangesAsync();
            var recipient = new ApplicationConnectorAccountRecipient { PersonId = person.Id,
                AccountTechnicalConnectionId = identity.Id, BusinessApplicationConnectorId = definition.Id };
            var resource = new TechnicalAccessResource { Code = "DIRECT", TechnicalConnectionId = connector.TechnicalConnectionId,
                BusinessApplicationId = definition.BusinessApplicationId, ExternalReference = "grupo-directo" };
            seed.AddRange(recipient, resource);
            await seed.SaveChangesAsync();
            TechnicalRole? role = roleTarget ? new TechnicalRole { Code = "DIRECT", Name = "Rol directo",
                BusinessApplicationId = definition.BusinessApplicationId, ConnectorId = connector.Id,
                TechnicalAccessResourceId = resource.Id, MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
                DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly } : null;
            TechnicalPermission? permission = roleTarget ? null : new TechnicalPermission { Code = "DIRECT", Name = "Permiso directo",
                BusinessApplicationId = definition.BusinessApplicationId, ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id };
            if (role is not null) seed.Add(role); else seed.Add(permission!);
            await seed.SaveChangesAsync();
            foreach (var operation in new[] { "Query", "Grant", "Revoke", "Verify" })
            {
                seed.Add(new ConnectorOperationConfiguration { ConnectorId = connector.Id, OperationType = operation,
                    ExecutionMode = "Automatic", CommandTemplate = command, IdempotencyMode = TechnicalPermissionIdempotencyModes.Executor });
                if (role is not null) seed.Add(new TechnicalRoleOperation { TechnicalRoleId = role.Id,
                    OperationType = operation, ConfigurationSource = TechnicalRoleOperationConfigurationSources.Inherited });
                else seed.Add(new TechnicalPermissionOperation { TechnicalPermissionId = permission!.Id,
                    OperationType = operation, ExecutionMode = "InheritConnector" });
            }
            seed.Add(new AccessGovernancePolicy { Code = "DIRECT", Name = "Refuerzo directo", Status = "Active",
                BusinessApplicationId = definition.BusinessApplicationId, RequiredApprovalCount = 1,
                ApprovalLevels = [new() { UserId = approver.PublicId }] });
            var sourceAccount = sourceState is "OtherAccount" or "SharedIdentity" ? other : account;
            var sourceRole = role;
            var sourcePermission = permission;
            if (sourceState == "SharedIdentity")
            {
                var otherConnector = new Connector { Code = "SHARED", Name = "Otra representación",
                    TechnicalConnectionId = connector.TechnicalConnectionId };
                seed.Add(otherConnector);
                await seed.SaveChangesAsync();
                seed.Add(new AccountTechnicalConnection { AccountId = other.Id, ConnectorId = otherConnector.Id,
                    TechnicalConnectionId = connector.TechnicalConnectionId, ExternalAccountId = identity.ExternalAccountId,
                    ExternalAccountIdType = identity.ExternalAccountIdType, ExternalScope = identity.ExternalScope,
                    ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified });
                if (role is not null)
                {
                    sourceRole = new TechnicalRole { Code = "SHARED", Name = "Otro Rol del mismo destino",
                        BusinessApplicationId = definition.BusinessApplicationId, ConnectorId = otherConnector.Id,
                        TechnicalAccessResourceId = resource.Id, MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
                        Action = role.Action, AccessRight = role.AccessRight };
                    seed.Add(sourceRole);
                }
                else
                {
                    sourcePermission = new TechnicalPermission { Code = "SHARED", Name = "Otro Permiso del mismo destino",
                        BusinessApplicationId = definition.BusinessApplicationId, ConnectorId = otherConnector.Id,
                        TechnicalAccessResourceId = resource.Id, Action = permission!.Action, AccessRight = permission.AccessRight };
                    seed.Add(sourcePermission);
                }
                await seed.SaveChangesAsync();
            }
            var state = new TechnicalAccessAssignmentStateService(seed);
            var authorization = TechnicalAccessAssignmentSourceContext.Justification(TechnicalAccessAssignmentSourceTypes.Manual,
                "autorizacion-original", "Autorización directa original", "Motivo original", DateTimeOffset.UtcNow.AddDays(10),
                sourceRouteKey: "ruta-original");
            if (role is not null)
                await state.RecordVerifiedRoleStateAsync(sourceAccount.Id,
                    sourceAccount == account ? recipient.Id : null, sourceRole!.Id, true, [authorization], "ORIGINAL");
            else
                await state.RecordVerifiedPermissionStateAsync(sourceAccount.Id,
                    sourceAccount == account ? recipient.Id : null, sourcePermission!.Id, true, [authorization], "ORIGINAL");
            await seed.SaveChangesAsync();
            if (role is not null)
            {
                var source = await seed.AccountTechnicalRoleAssignmentSources.SingleAsync();
                source.ValidFrom = validFrom;
                source.ValidUntil = validUntil;
                if (sourceState == "Closed") { source.ClosedAt = DateTimeOffset.UtcNow.AddDays(-1); source.Status = "Closed"; }
                sourceId = source.Id;
                var observed = sourceAccount == account ? await seed.AccountTechnicalRoleAssignments.SingleAsync()
                    : new AccountTechnicalRoleAssignment { AccountId = account.Id, TechnicalRoleId = role.Id,
                        ApplicationConnectorAccountRecipientId = recipient.Id };
                if (sourceAccount != account) seed.Add(observed);
                observed.ObservedState = present ? "Present" : "Absent";
            }
            else
            {
                var source = await seed.AccountTechnicalPermissionAssignmentSources.SingleAsync();
                source.ValidFrom = validFrom;
                source.ValidUntil = validUntil;
                if (sourceState == "Closed") { source.ClosedAt = DateTimeOffset.UtcNow.AddDays(-1); source.Status = "Closed"; }
                sourceId = source.Id;
                var observed = sourceAccount == account ? await seed.AccountTechnicalPermissionAssignments.SingleAsync()
                    : new AccountTechnicalPermissionAssignment { AccountId = account.Id, TechnicalPermissionId = permission!.Id,
                        ApplicationConnectorAccountRecipientId = recipient.Id };
                if (sourceAccount != account) seed.Add(observed);
                observed.ObservedState = present ? "Present" : "Absent";
            }
            await seed.SaveChangesAsync();
            if (sourceState == "ActiveAndModel")
            {
                var laborRole = new LaborRole { Code = "DIRECT", Name = "Otro origen del mismo acceso" };
                seed.Add(laborRole);
                await seed.SaveChangesAsync();
                seed.Add(new PersonAdditionalLaborRoleAssignment { PersonId = person.Id, LaborRoleId = laborRole.Id,
                    ValidFrom = DateTimeOffset.UtcNow.AddDays(-1) });
                if (role is not null) seed.Add(new LaborRoleTechnicalRoleRequirement { LaborRoleId = laborRole.Id, TechnicalRoleId = role.Id });
                else seed.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = laborRole.Id, TechnicalPermissionId = permission!.Id });
                await seed.SaveChangesAsync();
            }
            personId = person.Id; accountId = account.Id; recipientId = recipient.Id;
            sourceVersion = roleTarget
                ? (await seed.AccountTechnicalRoleAssignmentSources.SingleAsync()).RowVersion.ToArray()
                : (await seed.AccountTechnicalPermissionAssignmentSources.SingleAsync()).RowVersion.ToArray();
        }

        // El Worker usa otro contexto: no puede depender del estado seguido durante la preparación.
        await using var db = fixture.CreateContext();
        var audit = new IdentityTestAuditWriter();
        var recipients = new ApplicationConnectorAccountRecipientAccessService(db,
            new EffectiveAccessCalculationService(db), new AccessGovernancePolicyService(db), audit, new ExecutionQueueService(db));
        var result = await recipients.CompletePlatformSynchronizationByInternalIdsAsync(personId, recipientId,
            "Sincronización de la Cuenta autorizada", roleTarget ? 1 : 0, roleTarget && present ? 1 : 0,
            roleTarget && !present ? 1 : 0, roleTarget ? 0 : 1, !roleTarget && present ? 1 : 0, !roleTarget && !present ? 1 : 0);
        Assert.NotNull(result);
        var tasks = await db.AccessRemediationTasks.Where(x => x.TechnicalRoleId != null || x.TechnicalPermissionId != null).ToArrayAsync();
        var active = sourceState is "Active" or "ActiveAndModel";
        Assert.Equal(active ? !present : present && sourceState != "SharedIdentity", tasks.Length == 1);
        Assert.Equal(tasks.Length, result.GeneratedTaskCount);
        if (tasks.Length > 0)
        {
            var task = Assert.Single(tasks);
            Assert.Equal(accountId, task.AccountId);
            Assert.Equal($"Governed{(roleTarget ? "Role" : "Permission")}{(active ? "Grant" : "Revoke")}", task.RemediationType);
            Assert.Equal(AccessRemediationStatuses.PendingApproval, task.Status);
            Assert.Equal(1, task.RequiredApprovalCount); Assert.Equal(0, task.ApprovalCount);
            if (active)
            {
                var snapshots = JsonSerializer.Deserialize<TechnicalAccessAssignmentSourceContext[]>(task.AssignmentSourcesSnapshotJson)!;
                Assert.Equal(sourceState == "ActiveAndModel" ? 2 : 1, snapshots.Length);
                var original = Assert.Single(snapshots.Where(x => x.SourceType == TechnicalAccessAssignmentSourceTypes.Manual));
                Assert.Equal("Manual", original.SourceType); Assert.Equal("autorizacion-original", original.SourceReference);
                Assert.Equal("ruta-original", original.SourceRouteKey); Assert.Equal(validUntil, original.ValidUntil);
                Assert.Equal("Motivo original", original.Reason);
            }
        }
        if (roleTarget)
        {
            var source = Assert.Single(await db.AccountTechnicalRoleAssignmentSources.Where(x => x.SourceType == "Manual").ToArrayAsync());
            Assert.Equal(sourceId, source.Id); Assert.Equal(validFrom, source.ValidFrom); Assert.Equal(validUntil, source.ValidUntil);
            Assert.Equal(sourceVersion, source.RowVersion);
        }
        else
        {
            var source = Assert.Single(await db.AccountTechnicalPermissionAssignmentSources.Where(x => x.SourceType == "Manual").ToArrayAsync());
            Assert.Equal(sourceId, source.Id); Assert.Equal(validFrom, source.ValidFrom); Assert.Equal(validUntil, source.ValidUntil);
            Assert.Equal(sourceVersion, source.RowVersion);
        }
    }
}
