using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Access;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Application.Tests;

public sealed class CertificationConcurrencySqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TwoConnectorsCanChangeDifferentIdentitiesOfTheSameAccount()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        long accountId;
        long connectionId;
        long[] connectorIds;
        Guid originalRevision;
        await using (var seed = fixture.CreateContext())
        {
            var platform = new TechnicalPlatform { Code = "SHARED-PLATFORM", Name = "Plataforma compartida" };
            seed.Add(platform);
            await seed.SaveChangesAsync();
            var connection = new TechnicalConnection { Code = "SHARED-CONNECTION", Name = "Conexión", TechnicalPlatformId = platform.Id };
            var account = new Account { TechnicalPlatformId = platform.Id, Username = "shared-account" };
            seed.AddRange(connection, account);
            await seed.SaveChangesAsync();
            var connectors = new[]
            {
                new Connector { Code = "SHARED-A", Name = "Conector A", TechnicalConnectionId = connection.Id },
                new Connector { Code = "SHARED-B", Name = "Conector B", TechnicalConnectionId = connection.Id }
            };
            seed.AddRange(connectors);
            await seed.SaveChangesAsync();
            accountId = account.Id;
            connectionId = connection.Id;
            connectorIds = connectors.Select(x => x.Id).ToArray();
            originalRevision = account.IdentityRevision;
        }

        await Task.WhenAll(AddIdentityAsync(0, "external-a"), AddIdentityAsync(1, "external-b"));

        async Task AddIdentityAsync(int index, string externalId)
        {
            for (var attempt = 0; ; attempt++)
            {
                await using var db = fixture.CreateContext();
                try
                {
                    // Cada intento reconstruye toda la unidad; una transacción ajena impide el rebase parcial.
                    await SataxisEfTransaction.ExecuteAsync(db, async ct =>
                    {
                        _ = await db.Accounts.SingleAsync(x => x.Id == accountId, ct);
                        db.AccountTechnicalConnections.Add(new AccountTechnicalConnection
                        {
                            AccountId = accountId, TechnicalConnectionId = connectionId,
                            ConnectorId = connectorIds[index], ExternalAccountId = externalId, ExternalAccountIdType = "ID"
                        });
                        await db.SaveChangesAsync(ct);
                    });
                    return;
                }
                catch (DbUpdateConcurrencyException error) when (attempt < 2
                    && error.Entries.Count > 0 && error.Entries.All(entry => entry.Entity is Account))
                {
                    // El otro Conector sólo cambió la revisión de identidad de la Cuenta compartida.
                }
            }
        }

        await using var verify = fixture.CreateContext();
        Assert.Equal(2, await verify.AccountTechnicalConnections.AsNoTracking().CountAsync(x => x.AccountId == accountId));
        Assert.NotEqual(originalRevision, (await verify.Accounts.AsNoTracking().SingleAsync(x => x.Id == accountId)).IdentityRevision);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CaptureAndVerifiedOperationConvergeOnOneAssignmentWithoutReusingOldObservation()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var (accountId, platformId, roleId, permissionId) = await SeedAccessAsync(fixture);
        var readStartedAt = DateTimeOffset.UtcNow.AddSeconds(-1);
        var currentKeys = new HashSet<string>
        {
            $"R|{accountId}|{roleId}", $"P|{accountId}|{permissionId}"
        };
        async Task Capture()
        {
            await using var source = fixture.CreateContext();
            await new ConnectorObservationProjectionWriter(source, fixture.Options).ApplyAsync(
                platformId, "Connector:TEST", Guid.NewGuid(), currentKeys, readStartedAt, null, CancellationToken.None);
        }
        async Task VerifyAbsence()
        {
            await using var db = fixture.CreateContext();
            await using var accountLock = await AccountAccessProjectionLock.AcquireAsync(db, accountId, CancellationToken.None);
            var state = new TechnicalAccessAssignmentStateService(db);
            await state.RecordVerifiedRoleStateAsync(accountId, null, roleId, false, null, "verification-role");
            await state.RecordVerifiedPermissionStateAsync(accountId, null, permissionId, false, null, "verification-permission");
            await db.SaveChangesAsync();
        }

        await Task.WhenAll(Capture(), VerifyAbsence());
        await using var verify = fixture.CreateContext();
        var role = await verify.AccountTechnicalRoleAssignments.AsNoTracking().SingleAsync(x => x.AccountId == accountId && x.TechnicalRoleId == roleId);
        var permission = await verify.AccountTechnicalPermissionAssignments.AsNoTracking().SingleAsync(x => x.AccountId == accountId && x.TechnicalPermissionId == permissionId);
        Assert.Equal(TechnicalAccessAssignmentStates.Absent, role.ObservedState);
        Assert.Equal(TechnicalAccessAssignmentStates.Absent, permission.ObservedState);
        Assert.True(role.LastVerifiedAt > readStartedAt);
        Assert.True(permission.LastVerifiedAt > readStartedAt);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task OldMissingInventoryCannotRetireARecentlyVerifiedGrant()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var (accountId, platformId, _, permissionId) = await SeedAccessAsync(fixture);
        var key = $"P|{accountId}|{permissionId}";
        await using (var source = fixture.CreateContext())
            await new ConnectorObservationProjectionWriter(source, fixture.Options).ApplyAsync(
                platformId, "Connector:TEST", Guid.NewGuid(), new HashSet<string> { key }, DateTimeOffset.UtcNow,
                null, CancellationToken.None);

        var oldReadStartedAt = DateTimeOffset.UtcNow;
        await using (var worker = fixture.CreateContext())
        {
            await using var accountLock = await AccountAccessProjectionLock.AcquireAsync(worker, accountId, CancellationToken.None);
            await new TechnicalAccessAssignmentStateService(worker).RecordVerifiedPermissionStateAsync(
                accountId, null, permissionId, true, null, "grant-confirmed");
            await worker.SaveChangesAsync();
        }
        await using (var source = fixture.CreateContext())
            await new ConnectorObservationProjectionWriter(source, fixture.Options).ApplyAsync(
                platformId, "Connector:TEST", Guid.NewGuid(), new HashSet<string>(), oldReadStartedAt,
                Array.Empty<long>(), CancellationToken.None);

        await using var verify = fixture.CreateContext();
        var assignment = await verify.AccountTechnicalPermissionAssignments.AsNoTracking()
            .SingleAsync(x => x.AccountId == accountId && x.TechnicalPermissionId == permissionId);
        Assert.Equal(TechnicalAccessAssignmentStates.Present, assignment.ObservedState);
        Assert.Equal("grant-confirmed", assignment.EvidenceReference);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task FreshMissingInventoryUpdatesVerifiedAccessAfterObservationWasClosed()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var (accountId, platformId, roleId, permissionId) = await SeedAccessAsync(fixture);
        long otherAccountId;
        await using (var db = fixture.CreateContext())
        {
            var account = new Account { TechnicalPlatformId = platformId, Username = "outside-scope" };
            db.Add(account);
            await db.SaveChangesAsync();
            otherAccountId = account.Id;
        }
        var accountIds = new[] { accountId, otherAccountId };
        var keys = accountIds.SelectMany(id => new[] { $"R|{id}|{roleId}", $"P|{id}|{permissionId}" }).ToHashSet();
        async Task Capture(IReadOnlySet<string> currentKeys, IReadOnlyCollection<long>? scope)
        {
            await using var source = fixture.CreateContext();
            await new ConnectorObservationProjectionWriter(source, fixture.Options).ApplyAsync(
                platformId, "Connector:TEST", Guid.NewGuid(), currentKeys, DateTimeOffset.UtcNow,
                scope, CancellationToken.None);
        }
        await Capture(keys, null);
        await Capture(new HashSet<string>(), accountIds);
        await Capture(keys, null);
        await Capture(new HashSet<string>(), accountIds);
        DateTimeOffset?[] roleClosures;
        DateTimeOffset?[] permissionClosures;
        await using (var db = fixture.CreateContext())
        {
            roleClosures = await db.AccountTechnicalRoleAssignmentSources.OrderBy(x => x.Id).Select(x => x.ClosedAt).ToArrayAsync();
            permissionClosures = await db.AccountTechnicalPermissionAssignmentSources.OrderBy(x => x.Id).Select(x => x.ClosedAt).ToArrayAsync();
        }
        Assert.All(roleClosures, value => Assert.NotNull(value));
        Assert.All(permissionClosures, value => Assert.NotNull(value));
        var justification = TechnicalAccessAssignmentSourceContext.Justification(
            TechnicalAccessAssignmentSourceTypes.PersonOrganizationalAssignment, "modelo", "Modelo esperado");
        foreach (var id in accountIds)
        {
            await using var worker = fixture.CreateContext();
            await using var accountLock = await AccountAccessProjectionLock.AcquireAsync(worker, id, CancellationToken.None);
            var state = new TechnicalAccessAssignmentStateService(worker);
            await state.RecordVerifiedRoleStateAsync(id, null, roleId, true, [justification], "grant-role");
            await state.RecordVerifiedPermissionStateAsync(id, null, permissionId, true, [justification], "grant-permission");
            await worker.SaveChangesAsync();
        }

        // Una captura incompleta no prueba ausencia, aunque exista una observación histórica.
        await Capture(new HashSet<string>(), null);
        await using (var db = fixture.CreateContext())
        {
            Assert.All(await db.AccountTechnicalRoleAssignments.ToArrayAsync(), x => Assert.Equal(TechnicalAccessAssignmentStates.Present, x.ObservedState));
            Assert.All(await db.AccountTechnicalPermissionAssignments.ToArrayAsync(), x => Assert.Equal(TechnicalAccessAssignmentStates.Present, x.ObservedState));
        }
        await Capture(new HashSet<string>(), [accountId]);
        await using var verify = fixture.CreateContext();
        var roles = await verify.AccountTechnicalRoleAssignments.AsNoTracking().ToArrayAsync();
        var permissions = await verify.AccountTechnicalPermissionAssignments.AsNoTracking().ToArrayAsync();
        Assert.Equal(TechnicalAccessAssignmentStates.Absent, roles.Single(x => x.AccountId == accountId).ObservedState);
        Assert.Equal(TechnicalAccessAssignmentStates.Absent, permissions.Single(x => x.AccountId == accountId).ObservedState);
        Assert.All(roles, x => Assert.Equal(TechnicalAccessAssignmentStates.Present, x.DesiredState));
        Assert.All(permissions, x => Assert.Equal(TechnicalAccessAssignmentStates.Present, x.DesiredState));
        Assert.Equal(TechnicalAccessAssignmentStates.Present, roles.Single(x => x.AccountId == otherAccountId).ObservedState);
        Assert.Equal(TechnicalAccessAssignmentStates.Present, permissions.Single(x => x.AccountId == otherAccountId).ObservedState);
        Assert.Equal(roleClosures, await verify.AccountTechnicalRoleAssignmentSources
            .Where(x => x.SourceCategory == TechnicalAccessAssignmentSourceCategories.Observation)
            .OrderBy(x => x.Id).Select(x => x.ClosedAt).ToArrayAsync());
        Assert.Equal(permissionClosures, await verify.AccountTechnicalPermissionAssignmentSources
            .Where(x => x.SourceCategory == TechnicalAccessAssignmentSourceCategories.Observation)
            .OrderBy(x => x.Id).Select(x => x.ClosedAt).ToArrayAsync());

        // Otra observación real vigente sigue acreditando presencia para el mismo destino.
        var otherObservation = TechnicalAccessAssignmentSourceContext.Observation(
            TechnicalAccessAssignmentSourceTypes.Connector, "Connector:OTHER", "Otro Conector");
        await using (var db = fixture.CreateContext())
        {
            await using var accountLock = await AccountAccessProjectionLock.AcquireAsync(db, accountId, CancellationToken.None);
            var state = new TechnicalAccessAssignmentStateService(db);
            await state.RecordObservedRoleAsync(accountId, roleId, otherObservation);
            await state.RecordObservedPermissionAsync(accountId, permissionId, otherObservation);
            await db.SaveChangesAsync();
        }
        await Capture(new HashSet<string>(), [accountId]);
        await using var final = fixture.CreateContext();
        Assert.Equal(TechnicalAccessAssignmentStates.Present,
            (await final.AccountTechnicalRoleAssignments.SingleAsync(x => x.AccountId == accountId)).ObservedState);
        Assert.Equal(TechnicalAccessAssignmentStates.Present,
            (await final.AccountTechnicalPermissionAssignments.SingleAsync(x => x.AccountId == accountId)).ObservedState);
        Assert.Null((await final.AccountTechnicalRoleAssignmentSources.SingleAsync(x => x.SourceReference == "Connector:OTHER")).ClosedAt);
        Assert.Null((await final.AccountTechnicalPermissionAssignmentSources.SingleAsync(x => x.SourceReference == "Connector:OTHER")).ClosedAt);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task MissingInventoryWaitingForAccountLockPreservesNewerVerifiedGrantAfterClosedObservation()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var (accountId, platformId, roleId, permissionId) = await SeedAccessAsync(fixture);
        var keys = new HashSet<string> { $"R|{accountId}|{roleId}", $"P|{accountId}|{permissionId}" };
        await using (var source = fixture.CreateContext())
        {
            var writer = new ConnectorObservationProjectionWriter(source, fixture.Options);
            await writer.ApplyAsync(platformId, "Connector:TEST", Guid.NewGuid(), keys, DateTimeOffset.UtcNow, null, CancellationToken.None);
            await writer.ApplyAsync(platformId, "Connector:TEST", Guid.NewGuid(), new HashSet<string>(), DateTimeOffset.UtcNow, [accountId], CancellationToken.None);
        }

        Task? capture = null;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            await using var worker = fixture.CreateContext();
            await using var accountLock = await AccountAccessProjectionLock.AcquireAsync(worker, accountId, timeout.Token);
            var readStartedAt = DateTimeOffset.UtcNow;
            capture = CaptureMissing();
            async Task CaptureMissing()
            {
                await using var source = fixture.CreateContext();
                await new ConnectorObservationProjectionWriter(source, fixture.Options).ApplyAsync(
                    platformId, "Connector:TEST", Guid.NewGuid(), new HashSet<string>(), readStartedAt, [accountId], timeout.Token);
            }
            // SQL debe confirmar que la captura ya está esperando el bloqueo del Worker.
            await using var monitor = fixture.CreateContext();
            await monitor.Database.OpenConnectionAsync(timeout.Token);
            await using var command = monitor.Database.GetDbConnection().CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM sys.dm_tran_locks WHERE resource_database_id = DB_ID() AND resource_type = 'APPLICATION' AND request_status = 'WAIT'";
            while (Convert.ToInt32(await command.ExecuteScalarAsync(timeout.Token)) == 0)
            {
                Assert.False(capture.IsCompleted, "La captura debe esperar el bloqueo de la Cuenta.");
                await Task.Delay(20, timeout.Token);
            }
            var state = new TechnicalAccessAssignmentStateService(worker);
            await state.RecordVerifiedRoleStateAsync(accountId, null, roleId, true, null, "newer-grant-role");
            await state.RecordVerifiedPermissionStateAsync(accountId, null, permissionId, true, null, "newer-grant-permission");
            await worker.SaveChangesAsync(timeout.Token);
        }
        finally
        {
            if (capture is not null) await capture;
        }
        await using var verify = fixture.CreateContext();
        var role = await verify.AccountTechnicalRoleAssignments.AsNoTracking().SingleAsync();
        var permission = await verify.AccountTechnicalPermissionAssignments.AsNoTracking().SingleAsync();
        Assert.Equal(TechnicalAccessAssignmentStates.Present, role.ObservedState);
        Assert.Equal(TechnicalAccessAssignmentStates.Present, permission.ObservedState);
        Assert.Equal("newer-grant-role", role.EvidenceReference);
        Assert.Equal("newer-grant-permission", permission.EvidenceReference);
        Assert.NotNull((await verify.AccountTechnicalRoleAssignmentSources.SingleAsync()).ClosedAt);
        Assert.NotNull((await verify.AccountTechnicalPermissionAssignmentSources.SingleAsync()).ClosedAt);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ParallelManualEvidencePackagesHaveDistinctNumbersAndAreSealed()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        Guid campaignPublicId;
        await using (var seed = fixture.CreateContext())
        {
            var campaign = new CertificationCampaign { Code = "EVD-PARALLEL", Name = "Evidencia paralela" };
            seed.Add(campaign);
            await seed.SaveChangesAsync();
            seed.Add(new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "RUN-EVD-PARALLEL" });
            await seed.SaveChangesAsync();
            campaignPublicId = campaign.PublicId;
        }
        async Task Generate()
        {
            await using var db = fixture.CreateContext();
            var service = new CertificationEvidencePackageService(db, PartialUpdateSqlFixture.Audit(db));
            await service.GenerateAsync(new CertificationEvidencePackageRequest(campaignPublicId));
        }
        await Task.WhenAll(Generate(), Generate());

        await using var verify = fixture.CreateContext();
        var packages = await verify.CertificationEvidencePackages.AsNoTracking().ToArrayAsync();
        Assert.Equal(2, packages.Length);
        Assert.Equal(2, packages.Select(x => x.PackageNumber).Distinct().Count());
        Assert.All(packages, x => Assert.Equal("Sealed", x.Status));
    }

    private static async Task<(long AccountId, long PlatformId, long RoleId, long PermissionId)> SeedAccessAsync(
        PartialUpdateSqlFixture fixture)
    {
        await using var db = fixture.CreateContext();
        var platform = new TechnicalPlatform { Code = "PROJECTION-PLATFORM", Name = "Plataforma" };
        var application = new BusinessApplication { Code = "PROJECTION-APP", Name = "Aplicación" };
        db.AddRange(platform, application);
        await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "PROJECTION-CONNECTION", Name = "Conexión", TechnicalPlatformId = platform.Id };
        var account = new Account { TechnicalPlatformId = platform.Id, Username = "projection-account" };
        db.AddRange(connection, account);
        await db.SaveChangesAsync();
        var connector = new Connector { Code = "PROJECTION-CONNECTOR", Name = "Conector", TechnicalConnectionId = connection.Id };
        var resource = new TechnicalAccessResource
        {
            Code = "PROJECTION-RESOURCE", BusinessApplicationId = application.Id,
            TechnicalConnectionId = connection.Id
        };
        db.AddRange(connector, resource);
        await db.SaveChangesAsync();
        var role = new TechnicalRole
        {
            Code = "PROJECTION-ROLE", Name = "Rol", BusinessApplicationId = application.Id,
            MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
            ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id
        };
        var permission = new TechnicalPermission
        {
            Code = "PROJECTION-PERMISSION", Name = "Permiso", BusinessApplicationId = application.Id,
            ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id
        };
        db.AddRange(role, permission);
        await db.SaveChangesAsync();
        return (account.Id, platform.Id, role.Id, permission.Id);
    }
}
