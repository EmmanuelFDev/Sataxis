using Microsoft.Data.SqlClient;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Certification;
using SATAxis.Application.Configuration;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Domain.Common;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class OperationalListSortingSqlTests
{
    private const string Prefix = "SATAxisListSortTest_";

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task TechnicalPlatformRedesignSortsBeforePagingAndProjectsEveryOwner()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await VerifyTechnicalCatalogIdentityAndStateSortingAsync(fixture.Options);
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task OperationalListsOrderAllFilteredRowsBeforePagingWithNullsLastAndStableTies()
    {
        var databaseName = Prefix + Guid.NewGuid().ToString("N");
        var connectionString = ConnectionString(databaseName);
        var created = false;
        try
        {
            await ExecuteMasterAsync(databaseName, $"CREATE DATABASE [{databaseName}]");
            created = true;
            var options = new DbContextOptionsBuilder<SataxisDbContext>()
                .UseSqlServer(connectionString, sql => sql.CommandTimeout(120)
                    .MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema)).Options;
            var instant = DateTimeOffset.Parse("2026-09-13T06:00:37Z");
            var rows = new[]
            {
                new ExecutionQueueItem { JobType = "Orden de prueba", Status = "Completed", StartedAt = instant.AddSeconds(1), FinishedAt = instant.AddMinutes(2), LockedByWorkerName = "Beta" },
                new ExecutionQueueItem { JobType = "Orden de prueba", Status = "Completed" },
                new ExecutionQueueItem { JobType = "Orden de prueba", Status = "Completed", StartedAt = instant.ToOffset(TimeSpan.FromHours(-3)), FinishedAt = instant.AddMinutes(1), LockedByWorkerName = "Alfa" },
                new ExecutionQueueItem { JobType = "Orden de prueba", Status = "Completed", StartedAt = instant, FinishedAt = instant.AddMinutes(1), LockedByWorkerName = "Alfa" },
            };
            await using (var setup = new SataxisDbContext(options))
            {
                var lifecycle = new DatabaseLifecycleService(setup, null!, new ConfigurationBuilder().Build(),
                    NullLogger<DatabaseLifecycleService>.Instance);
                await lifecycle.EnsureSchemaAsync();
                setup.ExecutionQueueItems.AddRange(rows);
                setup.ExecutionQueueItems.Add(new ExecutionQueueItem { JobType = "Orden de prueba", Status = "Cancelled", StartedAt = instant.AddDays(-1) });
                await setup.SaveChangesAsync();
            }
            await using var db = new SataxisDbContext(options);
            var service = new ExecutionQueueService(db);
            foreach (var field in new[] { "startedAt", "finishedAt", "lockedByWorkerName" })
            foreach (var direction in new[] { "asc", "desc" })
            {
                var first = await service.ListAsync(new(1, 2, SortBy: field, SortDir: direction), status: "Completed");
                var second = await service.ListAsync(new(2, 2, SortBy: field, SortDir: direction), status: "Completed");
                Assert.Equal(4, first.Total);
                Assert.Equal(4, second.Total);
                var expected = direction == "asc" ? new[] { rows[2], rows[3], rows[0], rows[1] }
                    : new[] { rows[0], rows[2], rows[3], rows[1] };
                Assert.Equal(expected.Select(x => x.Id), first.Items.Concat(second.Items).Select(x => x.Id));
            }
            var defaultPage = await service.ListAsync(new(1, 10), status: "Completed");
            var unknownSort = await service.ListAsync(new(1, 10, SortBy: "campoInexistente"), status: "Completed");
            Assert.Equal(rows.Reverse().Select(x => x.Id), defaultPage.Items.Select(x => x.Id));
            Assert.Equal(defaultPage.Items.Select(x => x.Id), unknownSort.Items.Select(x => x.Id));
            var failures = new List<string>();
            async Task VerifyAsync(string name, Func<Task> verification)
            {
                var error = await Record.ExceptionAsync(verification);
                if (error is not null) failures.Add(name + Environment.NewLine + error);
            }
            await VerifyAsync(nameof(VerifyRemediationSortingAsync), () => VerifyRemediationSortingAsync(options));
            await VerifyAsync(nameof(VerifyModelSortingAsync), () => VerifyModelSortingAsync(options));
            await VerifyAsync(nameof(VerifyModelVisibleSortingAsync), () => VerifyModelVisibleSortingAsync(options));
            await VerifyAsync(nameof(VerifyPersonAccountSortingAsync), () => VerifyPersonAccountSortingAsync(options));
            await VerifyAsync(nameof(VerifyAuditSortingAsync), () => VerifyAuditSortingAsync(options));
            await VerifyAsync(nameof(VerifyAuditLabelSortingAsync), () => VerifyAuditLabelSortingAsync(options));
            await VerifyAsync(nameof(VerifyAuditSeveritySortingAsync), () => VerifyAuditSeveritySortingAsync(options));
            await VerifyAsync(nameof(VerifyAgileValiditySortingAsync), () => VerifyAgileValiditySortingAsync(options));
            await VerifyAsync(nameof(VerifyAgileConfigurationTaskSortingAsync), () => VerifyAgileConfigurationTaskSortingAsync(options));
            await VerifyAsync(nameof(VerifyAgileIdentitySortingAsync), () => VerifyAgileIdentitySortingAsync(options));
            await VerifyAsync(nameof(VerifyConnectorSortingAsync), () => VerifyConnectorSortingAsync(options));
            await VerifyAsync(nameof(VerifyReportSortingAsync), () => VerifyReportSortingAsync(options));
            await VerifyAsync(nameof(VerifyReportFormatSortingAsync), () => VerifyReportFormatSortingAsync(options));
            await VerifyAsync(nameof(VerifyReportDisplaySortingAsync), () => VerifyReportDisplaySortingAsync(options));
            await VerifyAsync(nameof(VerifyAccountSortingAsync), () => VerifyAccountSortingAsync(options));
            await VerifyAsync(nameof(VerifySoDRuleDateSortingAsync), () => VerifySoDRuleDateSortingAsync(options));
            await VerifyAsync(nameof(VerifyAccountIdentitySortingAsync), () => VerifyAccountIdentitySortingAsync(options));
            await VerifyAsync(nameof(VerifyAccountLabelSortingAsync), () => VerifyAccountLabelSortingAsync(options));
            await VerifyAsync(nameof(VerifyCatalogLevelAlphabeticalSortingAsync), () => VerifyCatalogLevelAlphabeticalSortingAsync(options));
            await VerifyAsync(nameof(VerifyPositionAndLaborRoleSortingAsync), () => VerifyPositionAndLaborRoleSortingAsync(options));
            await VerifyAsync(nameof(VerifyTechnicalCatalogIdentityAndStateSortingAsync), () => VerifyTechnicalCatalogIdentityAndStateSortingAsync(options));
            await VerifyAsync(nameof(VerifyCompanyOrganizationCatalogSortingAsync), () => VerifyCompanyOrganizationCatalogSortingAsync(options));
            await VerifyAsync(nameof(VerifyOrganizationCatalogReferenceCoverageAsync), () => VerifyOrganizationCatalogReferenceCoverageAsync(options));
            await VerifyAsync(nameof(VerifyPersonEmailSortingAsync), () => VerifyPersonEmailSortingAsync(options));
            await VerifyAsync(nameof(VerifyPersonStateAndDatesSortingAsync), () => VerifyPersonStateAndDatesSortingAsync(options));
            await VerifyAsync(nameof(VerifySysUserSortingAsync), () => VerifySysUserSortingAsync(options));
            await VerifyAsync(nameof(VerifySysUserVisibleSortingAsync), () => VerifySysUserVisibleSortingAsync());
            await VerifyAsync(nameof(VerifySysRoleSortingAsync), () => VerifySysRoleSortingAsync(options));
            await VerifyAsync(nameof(VerifySysGroupDateProjectionAsync), () => VerifySysGroupDateProjectionAsync(options));
            await VerifyAsync(nameof(VerifyReportEndOfDayAsync), () => VerifyReportEndOfDayAsync(options));
            await VerifyAsync(nameof(VerifyGeneratedReportDatesAsync), () => VerifyGeneratedReportDatesAsync(options));
            await VerifyAsync(nameof(VerifyGeneratedReportOrderingAsync), () => VerifyGeneratedReportOrderingAsync(options));
            await VerifyAsync(nameof(VerifyAgileExpirationPolicyDatesAsync), () => VerifyAgileExpirationPolicyDatesAsync(options));
            await VerifyAsync(nameof(VerifyAccessGovernancePolicySortingAsync), () => VerifyAccessGovernancePolicySortingAsync(options));
            await VerifyAsync(nameof(VerifyAttemptSortingAsync), () => VerifyAttemptSortingAsync(options));
            await VerifyAsync(nameof(VerifyProgressSortingAsync), () => VerifyProgressSortingAsync(options));
            await VerifyAsync(nameof(VerifyExceptionStatusSortingAsync), () => VerifyExceptionStatusSortingAsync(options));
            await VerifyAsync(nameof(VerifyCompleteWorkerListAsync), () => VerifyCompleteWorkerListAsync(options));
            await VerifyAsync(nameof(VerifyQueueLabelSortingAsync), () => VerifyQueueLabelSortingAsync(options));
            await VerifyAsync(nameof(VerifyQueueListTechnicalJsonProjectionAsync), () => VerifyQueueListTechnicalJsonProjectionAsync(options));
            await VerifyAsync(nameof(VerifyQueueJobTypeSortingAsync), () => VerifyQueueJobTypeSortingAsync(options));
            await VerifyAsync(nameof(VerifyQueuePublicIdSortingAsync), () => VerifyQueuePublicIdSortingAsync(options));
            await VerifyAsync(nameof(VerifyTraceSortingAsync), () => VerifyTraceSortingAsync(options));
            await VerifyAsync(nameof(VerifyWorkerCommandsSortingAsync), () => VerifyWorkerCommandsSortingAsync(options));
            await VerifyAsync(nameof(VerifyWorkerCommandLabelsSortingAsync), () => VerifyWorkerCommandLabelsSortingAsync(options));
            await VerifyAsync(nameof(VerifyScheduledRunSortingAsync), () => VerifyScheduledRunSortingAsync(options));
            await VerifyAsync(nameof(VerifyScheduledQueueCoverageAsync), () => VerifyScheduledQueueCoverageAsync(options));
            await VerifyAsync(nameof(VerifyScheduledDisplaySortingAsync), () => VerifyScheduledDisplaySortingAsync(options));
            await VerifyAsync(nameof(VerifyCampaignExecutionSortingAsync), () => VerifyCampaignExecutionSortingAsync(options));
            await VerifyAsync(nameof(VerifyCertificationPersonSortingAsync), () => VerifyCertificationPersonSortingAsync(options));
            await VerifyAsync(nameof(VerifyConfiguredCampaignCoverageAsync), () => VerifyConfiguredCampaignCoverageAsync(options));
            await VerifyAsync(nameof(VerifyPersonIdentitySortingAsync), () => VerifyPersonIdentitySortingAsync(options));
            await VerifyAsync(nameof(VerifyApplicationIdentitySortingAsync), () => VerifyApplicationIdentitySortingAsync(options));
            await VerifyAsync(nameof(VerifyApplicationVisibleStatusSortingAsync), () => VerifyApplicationVisibleStatusSortingAsync(options));
            await VerifyAsync(nameof(VerifyApplicationAccessSortingAsync), () => VerifyApplicationAccessSortingAsync(options));
            await VerifyAsync(nameof(VerifyQueueStatusSortingAsync), () => VerifyQueueStatusSortingAsync(options));
            await VerifyAsync(nameof(VerifyRemediationLabelsSortingAsync), () => VerifyRemediationLabelsSortingAsync(options));
            await VerifyAsync(nameof(VerifyCompletePersonAccessSummaryAsync), () => VerifyCompletePersonAccessSummaryAsync(options));
            Assert.True(failures.Count == 0, string.Join(Environment.NewLine + Environment.NewLine, failures));
        }
        finally
        {
            if (created)
            {
                using var pool = new SqlConnection(connectionString);
                SqlConnection.ClearPool(pool);
                await ExecuteMasterAsync(databaseName,
                    $"ALTER DATABASE [{databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{databaseName}]");
            }
        }
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveSqlServer")]
    public async Task PersonListSearchesCompleteNameOnSqlServer()
    {
        var databaseName = Prefix + Guid.NewGuid().ToString("N");
        var connectionString = ConnectionString(databaseName);
        var created = false;
        try
        {
            await ExecuteMasterAsync(databaseName, $"CREATE DATABASE [{databaseName}]");
            created = true;
            var options = new DbContextOptionsBuilder<SataxisDbContext>()
                .UseSqlServer(connectionString, sql => sql.CommandTimeout(120)
                    .MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema)).Options;
            await using (var setup = new SataxisDbContext(options))
            {
                var lifecycle = new DatabaseLifecycleService(setup, null!, new ConfigurationBuilder().Build(),
                    NullLogger<DatabaseLifecycleService>.Instance);
                await lifecycle.EnsureSchemaAsync();
            }

            await VerifyPersonIdentitySortingAsync(options);
            await VerifyPersonPrimaryPositionSortingAndFilteringAsync(options);
        }
        finally
        {
            if (created)
            {
                if (!databaseName.StartsWith(Prefix, StringComparison.Ordinal))
                    throw new InvalidOperationException("El nombre de la base temporal no corresponde a la prueba.");
                using var pool = new SqlConnection(connectionString);
                SqlConnection.ClearPool(pool);
                await ExecuteMasterAsync(databaseName,
                    $"ALTER DATABASE [{databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{databaseName}]");
            }
        }
    }

    private static async Task VerifyCompletePersonAccessSummaryAsync(DbContextOptions<SataxisDbContext> options)
    {
        var instant = DateTimeOffset.Parse("2026-09-13T06:00:37Z");
        var person = new Person { FirstName = "Persona", LastName = "Accesos completos", EmployeeNumber = "LISTA-ACCESOS-COMPLETA" };
        var platform = new TechnicalPlatform { Code = "LISTA-ACCESOS", Name = "Plataforma de prueba" };
        var application = new BusinessApplication { Code = "LISTA-ACCESOS", Name = "Aplicación de prueba" };
        AccountTechnicalRoleAssignment[] roleAssignments;
        AccountTechnicalPermissionAssignment[] permissionAssignments;
        TechnicalPermission[] permissions;
        Guid inactiveRolePublicId;
        Guid inactivePermissionPublicId;
        Guid certifiedAccountPublicId;
        await using (var setup = new SataxisDbContext(options))
        {
            setup.AddRange(person, platform, application);
            await setup.SaveChangesAsync();
            var connection = new TechnicalConnection { Code = "LISTA-ACCESOS", Name = "Conexión de prueba", TechnicalPlatformId = platform.Id };
            setup.Add(connection);
            await setup.SaveChangesAsync();
            var resource = new TechnicalAccessResource { Code = "LISTA-ACCESOS", TechnicalConnectionId = connection.Id };
            var accounts = new[] { "a", "b" }.Select(name => new Account { Username = "lista-accesos-" + name, PersonId = person.Id, TechnicalPlatformId = platform.Id }).ToArray();
            certifiedAccountPublicId = accounts[0].PublicId;
            setup.Add(resource);
            setup.Accounts.AddRange(accounts);
            await setup.SaveChangesAsync();
            var connector = new Connector { Code = "LISTA-ACCESOS", Name = "Conector de prueba", TechnicalConnectionId = connection.Id };
            setup.Add(connector);
            await setup.SaveChangesAsync();
            var roles = Enumerable.Range(0, 206).Select(i => new TechnicalRole { MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement, Code = $"LISTA-ROL-{i:D3}", Name = $"Rol {i:D3}", BusinessApplicationId = application.Id, ConnectorId = connector.Id }).ToArray();
            permissions = Enumerable.Range(0, 305).Select(i => new TechnicalPermission { Code = $"LISTA-PERMISO-{i:D3}", Name = $"Permiso {i:D3}", Action = $"acción-{i}", BusinessApplicationId = application.Id, ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id }).ToArray();
            roles[0].Status = "Inactive";
            permissions[0].Status = "Inactive";
            inactiveRolePublicId = roles[0].PublicId;
            inactivePermissionPublicId = permissions[0].PublicId;
            setup.TechnicalRoles.AddRange(roles);
            setup.TechnicalPermissions.AddRange(permissions);
            await setup.SaveChangesAsync();
            roleAssignments = roles.Take(205).Select(role => new AccountTechnicalRoleAssignment { AccountId = accounts[0].Id, TechnicalRoleId = role.Id, ObservedState = TechnicalAccessAssignmentStates.Present, AssignedAt = instant, LastObservedAt = instant.AddSeconds(1), LastVerifiedAt = instant.AddSeconds(2) })
                .Append(new AccountTechnicalRoleAssignment { AccountId = accounts[1].Id, TechnicalRoleId = roles[0].Id, ObservedState = TechnicalAccessAssignmentStates.Present }).ToArray();
            permissionAssignments = permissions.Take(205).Select(permission => new AccountTechnicalPermissionAssignment { AccountId = accounts[0].Id, TechnicalPermissionId = permission.Id, ObservedState = TechnicalAccessAssignmentStates.Present, GrantedAt = instant, LastObservedAt = instant.AddSeconds(1) })
                .Append(new AccountTechnicalPermissionAssignment { AccountId = accounts[1].Id, TechnicalPermissionId = permissions[0].Id, ObservedState = TechnicalAccessAssignmentStates.Present }).ToArray();
            setup.AccountTechnicalRoleAssignments.AddRange(roleAssignments);
            setup.AccountTechnicalPermissionAssignments.AddRange(permissionAssignments);
            setup.AddRange(new AccountTechnicalRoleAssignment { AccountId = accounts[0].Id, TechnicalRoleId = roles[205].Id },
                new AccountTechnicalPermissionAssignment { AccountId = accounts[0].Id, TechnicalPermissionId = permissions[205].Id });
            setup.TechnicalRolePermissions.AddRange(permissions.Select(permission => new TechnicalRolePermission { TechnicalRoleId = roles[204].Id, TechnicalPermissionId = permission.Id }));
            await setup.SaveChangesAsync();

            var campaign = new CertificationCampaign { Code = "CERT-ACCESS-SUMMARY", Name = "Certificación de prueba" };
            setup.CertificationCampaigns.Add(campaign);
            await setup.SaveChangesAsync();
            var previousRun = new CertificationCampaignRun
            {
                CertificationCampaignId = campaign.Id,
                RunNumber = "CERT-ACCESS-0",
                Status = CertificationCampaignRunStatuses.Verified,
                StartedAt = instant.AddDays(-1).AddMinutes(-1),
                FinishedAt = instant.AddDays(-1)
            };
            var run = new CertificationCampaignRun
            {
                CertificationCampaignId = campaign.Id,
                RunNumber = "CERT-ACCESS-1",
                Status = CertificationCampaignRunStatuses.PendingVerification,
                StartedAt = instant.AddMinutes(-1),
                FinishedAt = instant
            };
            setup.CertificationCampaignRuns.AddRange(previousRun, run);
            await setup.SaveChangesAsync();
            setup.CertificationItems.Add(new CertificationItem
            {
                CertificationCampaignId = campaign.Id,
                CertificationCampaignRunId = previousRun.Id,
                PersonId = person.Id,
                AccountId = roleAssignments[0].AccountId,
                TechnicalRoleId = roleAssignments[0].TechnicalRoleId,
                AccessKind = "TechnicalRole",
                AccessCode = roles[0].Code,
                AccessDisplayName = roles[0].Name,
                AccessComparisonResult = CertificationAccessComparisonResults.Compliant,
                EvaluatedAt = instant.AddDays(-1)
            });
            setup.CertificationItems.Add(new CertificationItem
            {
                CertificationCampaignId = campaign.Id,
                CertificationCampaignRunId = run.Id,
                PersonId = person.Id,
                AccountId = roleAssignments[0].AccountId,
                TechnicalRoleId = roleAssignments[0].TechnicalRoleId,
                AccessKind = "TechnicalRole",
                AccessCode = roles[0].Code,
                AccessDisplayName = roles[0].Name,
                AccessComparisonResult = CertificationAccessComparisonResults.Excess,
                EvaluatedAt = instant
            });
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var response = await new PersonWorkspaceQueryService(db, new AccessSummaryCalculationStub()).GetAccessSummaryAsync(person.PublicId);
        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        var payload = System.Text.Json.JsonSerializer.SerializeToElement(response.Value, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        var rolesDto = payload.GetProperty("roles").EnumerateArray().ToArray();
        var directDto = payload.GetProperty("directPermissions").EnumerateArray().ToArray();
        var inheritedDto = payload.GetProperty("inheritedPermissions").EnumerateArray().ToArray();
        Assert.Equal(roleAssignments.Select(x => x.PublicId).Order(), rolesDto.Select(x => x.GetProperty("id").GetGuid()).Order());
        Assert.Equal(permissionAssignments.Select(x => x.PublicId).Order(), directDto.Select(x => x.GetProperty("id").GetGuid()).Order());
        Assert.Equal(permissions.Select(x => x.PublicId).Order(), inheritedDto.Select(x => x.GetProperty("technicalPermissionId").GetGuid()).Order());
        Assert.Equal(instant, rolesDto[0].GetProperty("assignedAt").GetDateTimeOffset());
        Assert.Equal(instant.AddSeconds(2), rolesDto[0].GetProperty("lastVerifiedAt").GetDateTimeOffset());
        Assert.Equal(instant, directDto[0].GetProperty("grantedAt").GetDateTimeOffset());
        Assert.Equal(instant.AddSeconds(1), directDto[0].GetProperty("lastObservedAt").GetDateTimeOffset());
        Assert.All(rolesDto.Where(x => x.GetProperty("technicalRoleId").GetGuid() == inactiveRolePublicId),
            x => Assert.Equal("Inactive", x.GetProperty("configuredStatus").GetString()));
        Assert.All(directDto.Where(x => x.GetProperty("technicalPermissionId").GetGuid() == inactivePermissionPublicId),
            x => Assert.Equal("Inactive", x.GetProperty("configuredStatus").GetString()));
        Assert.Equal("Inactive", inheritedDto.Single(x => x.GetProperty("technicalPermissionId").GetGuid() == inactivePermissionPublicId)
            .GetProperty("configuredStatus").GetString());
        var certified = Assert.Single(payload.GetProperty("latestCertifiedAccess").EnumerateArray());
        Assert.Equal(inactiveRolePublicId, certified.GetProperty("technicalRoleId").GetGuid());
        Assert.Equal(certifiedAccountPublicId, certified.GetProperty("accountId").GetGuid());
        Assert.Equal("lista-accesos-a", certified.GetProperty("accountName").GetString());
        Assert.Equal("TechnicalRole", certified.GetProperty("accessKind").GetString());
        Assert.Equal("Excess", certified.GetProperty("comparisonResult").GetString());
        Assert.Equal(CertificationCampaignRunStatuses.PendingVerification, certified.GetProperty("runStatus").GetString());
        Assert.Equal(206, payload.GetProperty("totals").GetProperty("roles").GetInt32());
        Assert.Equal(305, payload.GetProperty("totals").GetProperty("inheritedPermissions").GetInt32());
    }

    // El caso comprueba la consulta SQL y su proyección; el cálculo de accesos no forma parte de esta prueba.
    private sealed class AccessSummaryCalculationStub : IEffectiveAccessCalculationService
    {
        public Task<EffectiveAccessCalculation?> CalculateAsync(long personId, DateTimeOffset effectiveAt, CancellationToken cancellationToken = default)
            => Task.FromResult<EffectiveAccessCalculation?>(null);
    }

    private static async Task VerifyRemediationLabelsSortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        var types = new[] { "RevokeTechnicalPermission", "GrantTechnicalRole", "GovernedAccountResolveOrLink", "GrantTechnicalPermission", "", "GovernedAccountCreate", "DisableAccount", "GovernedApplicationConnectorAccountRecipientSynchronization" };
        var statuses = new[] { "Created", "Approved", "Executed", "Approved", "", "Running", "Failed", "PendingApproval" };
        var rows = types.Select((type, i) => new AccessRemediationTask
        {
            TaskNumber = $"TIPO-ESTADO-{types.Length - i}", RemediationType = type, Status = statuses[i],
            IsAutomatic = i % 2 == 0, IsDryRunOnly = i % 3 == 0, RequiredApprovalCount = 2, ApprovalCount = i % 3,
        }).ToArray();
        await using (var setup = new SataxisDbContext(options))
        {
            var people = Enumerable.Range(0, 2).Select(i => new Person
            {
                EmployeeNumber = $"TIPO-ESTADO-APROBADOR-{i}", FirstName = "Aprobador", LastName = i.ToString()
            }).ToArray();
            setup.Persons.AddRange(people);
            await setup.SaveChangesAsync();
            var users = people.Select((person, i) => new SysUser
            {
                Username = $"TIPO-ESTADO-APROBADOR-{i}", Email = $"tipo-estado-aprobador-{i}@example.test", PersonId = person.Id, IsActive = true
            }).ToArray();
            setup.SysUsers.AddRange(users);
            await setup.SaveChangesAsync();
            var role = await setup.SysRoles.SingleOrDefaultAsync(row => row.Code == SysRoleCodes.Remediator);
            if (role is null)
            {
                role = new SysRole { Code = SysRoleCodes.Remediator, Name = "Aprobador de solicitudes", IsActive = true };
                setup.SysRoles.Add(role);
                await setup.SaveChangesAsync();
            }
            setup.SysUserRoles.AddRange(users.Select(user => new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id }));
            var policy = new AccessGovernancePolicy
            {
                Code = "TIPO-ESTADO-POLITICA", Name = "Aprobación para ordenar solicitudes", Status = "Active",
                RequiredApprovalCount = 2,
                ApprovalLevels = users.Select(user => new ApprovalLevelDefinition { UserId = user.PublicId }).ToList()
            };
            setup.AccessGovernancePolicies.Add(policy);
            await setup.SaveChangesAsync();
            foreach (var row in rows)
            {
                row.GovernancePolicyIds = policy.PublicId.ToString();
                row.Justification = "Comprobar el orden de solicitudes con una definición válida.";
            }
            setup.AccessRemediationTasks.AddRange(rows);
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var service = new AccessRemediationTaskService(db, null!, null!, null!);
        foreach (var field in new[] { "remediationType", "status" })
        foreach (var direction in new[] { "asc", "desc" })
        {
            var actual = new List<Guid>();
            for (var page = 1; page <= 4; page++)
            {
                var result = await service.ListOperationalPageAsync(new(Search: "TIPO-ESTADO-", SortBy: field, SortDir: direction), page, 2);
                Assert.Equal(8, result.Total);
                actual.AddRange(result.Items.Select(x => x.Id));
            }
            var expected = field == "remediationType"
                ? direction == "asc" ? new[] { 5, 6, 3, 1, 0, 7, 2, 4 } : new[] { 2, 7, 0, 1, 3, 6, 5, 4 }
                : direction == "asc" ? new[] { 1, 3, 2, 5, 6, 7, 0, 4 } : new[] { 0, 7, 6, 5, 2, 1, 3, 4 };
            Assert.Equal(expected, actual.Select(id => Array.FindIndex(rows, row => row.PublicId == id)));
        }
    }

    private static async Task VerifyPersonIdentitySortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        var rows = new[]
        {
            new Person { LastName = "López", FirstName = "Ana", EmployeeNumber = "ORDEN-IDENTIDAD-2" },
            new Person { LastName = "Díaz", FirstName = "Beatriz", EmployeeNumber = "ORDEN-IDENTIDAD-B" },
            new Person { LastName = "López", FirstName = "Ana", EmployeeNumber = "ORDEN-IDENTIDAD-10" },
            new Person { LastName = "López", FirstName = "", EmployeeNumber = "ORDEN-IDENTIDAD-Z" },
            new Person { LastName = "", FirstName = "Zeta", EmployeeNumber = "ORDEN-IDENTIDAD-C" },
        };
        var fullNameRow = new Person
        {
            FirstName = "NombreBusquedaUnico",
            LastName = "ApellidoBusquedaUnico",
            EmployeeNumber = "BUSQUEDA-NOMBRE-COMPLETO"
        };
        var accentInsensitiveRow = new Person
        {
            FirstName = "Ana",
            LastName = "Benítez",
            EmployeeNumber = "BUSQUEDA-SIN-ACENTO"
        };
        await using (var setup = new SataxisDbContext(options))
        {
            setup.Persons.AddRange(rows);
            setup.Persons.AddRange(fullNameRow, accentInsensitiveRow);
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var service = new CrudService<Person>(db, null!);
        foreach (var direction in new[] { "asc", "desc" })
        {
            var actual = new List<Guid>();
            for (var page = 1; page <= 3; page++)
            {
                var result = await service.ListAsync(new(page, 2, "ORDEN-IDENTIDAD", "identity", direction));
                Assert.Equal(5, result.Total);
                actual.AddRange(result.Items.Select(x => x.PublicId));
            }
            var expected = direction == "asc" ? new[] { 1, 2, 0, 3, 4 } : new[] { 0, 2, 3, 1, 4 };
            Assert.Equal(expected.Select(i => rows[i].PublicId), actual);
        }

        foreach (var search in new[]
        {
            "NombreBusquedaUnico ApellidoBusquedaUnico",
            "ApellidoBusquedaUnico NombreBusquedaUnico"
        })
        {
            var result = await service.ListAsync(new(1, 1, search, "employeeNumber", "asc"));
            Assert.Equal(1, result.Total);
            Assert.Equal(fullNameRow.PublicId, Assert.Single(result.Items).PublicId);
        }

        var accentInsensitiveResult = await service.ListAsync(
            new(1, 10, "ana benitez", "visibleName", "asc"));
        Assert.Equal(1, accentInsensitiveResult.Total);
        Assert.Equal(accentInsensitiveRow.PublicId, Assert.Single(accentInsensitiveResult.Items).PublicId);

        var lookup = new EnterpriseLookupService(db);
        var accentInsensitiveLookup = await lookup.SearchByInternalIdsAsync(
            "persons",
            "ana benitez",
            1,
            10);
        Assert.Equal(1, accentInsensitiveLookup.Total);
        Assert.Equal(accentInsensitiveRow.PublicId, Assert.Single(accentInsensitiveLookup.Items).Id);
    }

    private static async Task VerifyPersonPrimaryPositionSortingAndFilteringAsync(
        DbContextOptions<SataxisDbContext> options)
    {
        var people = new[]
        {
            new Person { FirstName = "Ana", LastName = "Contabilidad", EmployeeNumber = "PRIMARY-POS-1" },
            new Person { FirstName = "Bruno", LastName = "Soporte", EmployeeNumber = "PRIMARY-POS-2" },
            new Person { FirstName = "Carla", LastName = "Sin puesto", EmployeeNumber = "PRIMARY-POS-3" },
        };
        var unitType = new OrganizationUnitType
        {
            Code = "PRIMARY-POS-TYPE",
            Name = "Tipo para posiciones principales"
        };
        var accounting = new Position
        {
            Code = "PRIMARY-POS-ACCOUNTING",
            Name = "Analista contable"
        };
        var support = new Position
        {
            Code = "PRIMARY-POS-SUPPORT",
            Name = "Soporte técnico"
        };
        await using (var setup = new SataxisDbContext(options))
        {
            setup.AddRange(people);
            setup.Add(unitType);
            setup.AddRange(accounting, support);
            await setup.SaveChangesAsync();

            var unit = new OrganizationUnit
            {
                Code = "PRIMARY-POS-UNIT",
                Name = "Unidad para posiciones principales",
                OrganizationUnitTypeId = unitType.Id
            };
            setup.Add(unit);
            await setup.SaveChangesAsync();

            var accountingPair = new OrganizationUnitPosition
            {
                OrganizationUnitId = unit.Id,
                PositionId = accounting.Id
            };
            var supportPair = new OrganizationUnitPosition
            {
                OrganizationUnitId = unit.Id,
                PositionId = support.Id
            };
            setup.AddRange(accountingPair, supportPair);
            await setup.SaveChangesAsync();

            var yesterday = DateTimeOffset.UtcNow.AddDays(-1);
            setup.AddRange(
                new PersonOrganizationalAssignment
                {
                    PersonId = people[0].Id,
                    OrganizationUnitPositionId = accountingPair.Id,
                    IsPrimary = true,
                    ValidFrom = yesterday
                },
                new PersonOrganizationalAssignment
                {
                    PersonId = people[0].Id,
                    OrganizationUnitPositionId = supportPair.Id,
                    IsPrimary = false,
                    ValidFrom = yesterday
                },
                new PersonOrganizationalAssignment
                {
                    PersonId = people[1].Id,
                    OrganizationUnitPositionId = supportPair.Id,
                    IsPrimary = true,
                    ValidFrom = yesterday
                },
                new PersonOrganizationalAssignment
                {
                    PersonId = people[2].Id,
                    OrganizationUnitPositionId = supportPair.Id,
                    IsPrimary = true,
                    ValidFrom = DateTimeOffset.UtcNow.AddDays(1)
                });
            await setup.SaveChangesAsync();
        }

        await using var db = new SataxisDbContext(options);
        var service = new CrudService<Person>(db, null!);
        foreach (var direction in new[] { "asc", "desc" })
        {
            var first = await service.ListAsync(new(1, 2, "PRIMARY-POS", "primaryPosition", direction));
            var second = await service.ListAsync(new(2, 2, "PRIMARY-POS", "primaryPosition", direction));
            var expected = direction == "asc" ? new[] { people[0], people[1], people[2] }
                : new[] { people[1], people[0], people[2] };
            Assert.Equal(expected.Select(person => person.PublicId),
                first.Items.Concat(second.Items).Select(person => person.PublicId));
        }

        var filtered = await service.ListAsync(new(1, 10, "PRIMARY-POS", Filters:
            new Dictionary<string, string> { ["primaryPositionId"] = support.PublicId.ToString() }));
        Assert.Equal(people[1].PublicId, Assert.Single(filtered.Items).PublicId);
        var response = Assert.Single(await new PersonPublicBoundaryService(db).ToResponsesAsync(filtered.Items));
        Assert.NotNull(response.PrimaryPosition);
        Assert.Equal(support.PublicId, response.PrimaryPosition!.Id);
        Assert.Equal(support.Name, response.PrimaryPosition.Name);
    }

    private static async Task VerifyApplicationIdentitySortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        var rows = new[]
        {
            new BusinessApplication { Name = "Ventas", Code = "ORDEN-APP-02", Status = "Active" },
            new BusinessApplication { Name = "", Code = "ORDEN-APP-03", Status = "Active" },
            new BusinessApplication { Name = "Finanzas", Code = "ORDEN-APP-09", Status = "Active" },
            new BusinessApplication { Name = "Ventas", Code = "ORDEN-APP-01", Status = "Active" },
            new BusinessApplication { Name = "Ventas", Code = "ORDEN-APP-10", Status = "Active" },
        };
        await using (var setup = new SataxisDbContext(options))
        {
            setup.BusinessApplications.AddRange(rows);
            setup.BusinessApplications.Add(new BusinessApplication { Name = "Antes", Code = "ORDEN-APP-00", Status = "Inactive" });
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var service = new BusinessApplicationManagementService(db, null!);
        var filters = new Dictionary<string, string> { ["status"] = "Active" };
        foreach (var direction in new[] { "asc", "desc" })
        {
            var actual = new List<Guid>();
            for (var page = 1; page <= 3; page++)
            {
                var result = await service.ListAsync(new(page, 2, "ORDEN-APP", "name", direction, filters));
                Assert.Equal(5, result.Total);
                actual.AddRange(result.Items.Select(x => x.PublicId));
            }
            var expected = direction == "asc" ? new[] { 2, 3, 0, 4, 1 } : new[] { 4, 0, 3, 2, 1 };
            Assert.Equal(expected.Select(i => rows[i].PublicId), actual);
            var clamped = await service.ListAsync(new(99, 2, "ORDEN-APP", "name", direction, filters));
            Assert.Equal(3, clamped.Page);
            Assert.Equal(rows[1].PublicId, Assert.Single(clamped.Items).PublicId);
        }
    }

    private static async Task VerifyApplicationVisibleStatusSortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        var statuses = new[] { "Inactive", "Active", "Inactive", "Active", "Inactive", "Active", "Inactive", "Inactive", "Inactive", "Active", "Active", "Active", "Active" };
        var rows = statuses.Select((status, i) => new BusinessApplication { Name = $"Aplicación {i}", Code = $"ORDEN-ESTADO-APP-{i}", Status = status }).ToArray();
        await using (var setup = new SataxisDbContext(options))
        {
            setup.AddRange(rows);
            await setup.SaveChangesAsync();
            var pendingStatuses = new[] { "Paused", "Scheduled", "Queued", "Retry", "Running" };
            for (var i = 0; i < pendingStatuses.Length; i++)
                setup.ExecutionQueueItems.Add(new ExecutionQueueItem { EntityType = ModelActionExecutionPolicies.BusinessApplicationEntityType,
                    EntityId = rows[i + 2].Id, OperationType = ExecutionOperationTypes.Delete, Status = pendingStatuses[i] });
            setup.ExecutionQueueItems.AddRange(
                new ExecutionQueueItem { EntityType = ModelActionExecutionPolicies.BusinessApplicationEntityType, EntityId = rows[9].Id, OperationType = ExecutionOperationTypes.Delete, Status = "Completed" },
                new ExecutionQueueItem { EntityType = "Otra entidad", EntityId = rows[10].Id, OperationType = ExecutionOperationTypes.Delete, Status = "Queued" },
                new ExecutionQueueItem { EntityType = ModelActionExecutionPolicies.BusinessApplicationEntityType, EntityId = rows[11].Id, OperationType = "Update", Status = "Queued" },
                new ExecutionQueueItem { EntityType = ModelActionExecutionPolicies.BusinessApplicationEntityType, EntityId = rows[12].Id, OperationType = ExecutionOperationTypes.Delete, Status = "Queued", IsDeleted = true });
            setup.BusinessApplications.Add(new BusinessApplication { Code = "ORDEN-ESTADO-APP-ELIMINADA", Name = "Eliminada", Status = "Active", IsDeleted = true });
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var service = new BusinessApplicationManagementService(db, null!);
        foreach (var direction in new[] { "asc", "desc" })
        {
            var actual = new List<Guid>();
            for (var page = 1; page <= 5; page++)
            {
                var result = await service.ListAsync(new(page, 3, "ORDEN-ESTADO-APP", "status", direction));
                Assert.Equal(13, result.Total);
                foreach (var item in result.Items)
                {
                    var index = Array.FindIndex(rows, x => x.PublicId == item.PublicId);
                    Assert.Equal(index is >= 2 and <= 6, item.DeletionPending);
                    Assert.Equal(item.DeletionPending, item.DeletionTaskId.HasValue);
                }
                actual.AddRange(result.Items.Select(x => x.PublicId));
            }
            var expected = direction == "asc" ? new[] { 1, 3, 5, 9, 10, 11, 12, 0, 2, 4, 6, 7, 8 }
                : new[] { 0, 2, 4, 6, 7, 8, 1, 3, 5, 9, 10, 11, 12 };
            Assert.Equal(expected.Select(i => rows[i].PublicId), actual);
        }
    }

    private static async Task VerifyApplicationAccessSortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        AccessRemediationTask[] rows;
        await using (var setup = new SataxisDbContext(options))
        {
            var platform = new TechnicalPlatform { Code = "ORDEN-ACCESO", Name = "Plataforma de orden" };
            var crm = new BusinessApplication { Code = "ORDEN-ACCESO-CRM", Name = "CRM" };
            var erp = new BusinessApplication { Code = "ORDEN-ACCESO-ERP", Name = "ERP" };
            var campaign = new CertificationCampaign { Code = "ORDEN-ACCESO", Name = "Certificación de orden" };
            setup.AddRange(platform, crm, erp, campaign);
            await setup.SaveChangesAsync();
            var connection = new TechnicalConnection { Code = "ORDEN-ACCESO", Name = "Conexión de orden", TechnicalPlatformId = platform.Id };
            var run = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "ORDEN-ACCESO-1" };
            setup.AddRange(connection, run);
            await setup.SaveChangesAsync();
            var resource = new TechnicalAccessResource { Code = "ORDEN-ACCESO", TechnicalConnectionId = connection.Id };
            setup.Add(resource);
            await setup.SaveChangesAsync();
            var connector = new Connector { Code = "ORDEN-ACCESO", Name = "Conector de orden", TechnicalConnectionId = connection.Id };
            setup.Add(connector);
            await setup.SaveChangesAsync();
            var crmRole = new TechnicalRole { MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement, Code = "ORDEN-ACCESO-CRM", Name = "Administración", BusinessApplicationId = crm.Id, ConnectorId = connector.Id };
            var erpRole = new TechnicalRole { MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement, Code = "ORDEN-ACCESO-ERP", Name = "Consulta", BusinessApplicationId = erp.Id, ConnectorId = connector.Id };
            var permission = new TechnicalPermission { Code = "ORDEN-ACCESO", Name = "Consulta", BusinessApplicationId = crm.Id,
                ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id };
            setup.AddRange(crmRole, erpRole, permission);
            await setup.SaveChangesAsync();
            var item = new CertificationItem { CertificationCampaignId = campaign.Id, CertificationCampaignRunId = run.Id,
                SequenceNumber = 1, BusinessApplicationId = crm.Id, TechnicalRoleId = crmRole.Id };
            setup.Add(item);
            await setup.SaveChangesAsync();
            rows = new[]
            {
                new AccessRemediationTask { TaskNumber = "APP-ACCESO-1", Status = "Approved", BusinessApplicationId = erp.Id, TechnicalRoleId = erpRole.Id },
                new AccessRemediationTask { TaskNumber = "APP-ACCESO-2", Status = "Approved", BusinessApplicationId = crm.Id, TechnicalPermissionId = permission.Id },
                new AccessRemediationTask { TaskNumber = "APP-ACCESO-3", Status = "Approved", CertificationItemId = item.Id },
                new AccessRemediationTask { TaskNumber = "APP-ACCESO-4", Status = "Approved", BusinessApplicationId = crm.Id, TechnicalRoleId = crmRole.Id },
                new AccessRemediationTask { TaskNumber = "APP-ACCESO-5", Status = "Approved", BusinessApplicationId = crm.Id },
                new AccessRemediationTask { TaskNumber = "APP-ACCESO-6", Status = "Approved", TechnicalRoleId = crmRole.Id },
            };
            setup.AccessRemediationTasks.AddRange(rows);
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var service = new AccessRemediationTaskService(db, null!, null!, null!);
        foreach (var direction in new[] { "asc", "desc" })
        {
            var actual = new List<Guid>();
            for (var page = 1; page <= 3; page++)
            {
                var result = await service.ListOperationalPageAsync(new(Status: "Approved", Search: "APP-ACCESO-", SortBy: "applicationAccess", SortDir: direction), page, 2);
                Assert.Equal(6, result.Total);
                actual.AddRange(result.Items.Select(x => x.Id));
            }
            var expected = direction == "asc" ? new[] { 2, 3, 1, 4, 0, 5 } : new[] { 0, 1, 2, 3, 4, 5 };
            Assert.Equal(expected.Select(i => rows[i].PublicId), actual);
        }
    }

    private static async Task VerifyQueueStatusSortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        var rows = new[] { "Completed", "Failed", "Running", "Queued", "Created", "Requested", "X", "" }
            .Select(status => new ExecutionQueueItem { JobType = "OrdenEstadoVisible", Status = status }).ToArray();
        await using (var setup = new SataxisDbContext(options))
        {
            setup.ExecutionQueueItems.AddRange(rows);
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var service = new ExecutionQueueService(db);
        foreach (var direction in new[] { "asc", "desc" })
        {
            var actual = new List<long>();
            for (var page = 1; page <= 4; page++)
            {
                var result = await service.ListAsync(new(page, 2, SortBy: "status", SortDir: direction), jobType: "OrdenEstadoVisible");
                Assert.Equal(8, result.Total);
                actual.AddRange(result.Items.Select(x => x.Id));
            }
            var expected = direction == "asc" ? new[] { 2, 3, 1, 6, 0, 4, 5, 7 } : new[] { 4, 5, 0, 6, 1, 3, 2, 7 };
            Assert.Equal(expected.Select(i => rows[i].Id), actual);
        }
    }

    private static async Task VerifyCertificationPersonSortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        var instant = DateTimeOffset.Parse("2032-09-13T06:00:37Z");
        var people = Enumerable.Range(0, 16).Select(i => new Person { FirstName = "Persona actual", LastName = i.ToString(), EmployeeNumber = $"ORDEN-CERT-PERSON-{i}" }).ToArray();
        var campaign = new CertificationCampaign { Code = "ORDEN-CERT-PERSONAS", Name = "Orden nominal histórico" };
        var run = new CertificationCampaignRun { RunNumber = "ORDEN-CERT-PERSONAS-1", Status = "Completed", StartedAt = instant };
        await using (var setup = new SataxisDbContext(options))
        {
            setup.Persons.AddRange(people);
            setup.CertificationCampaigns.Add(campaign);
            await setup.SaveChangesAsync();
            var names = new[] { "Ana López", "Beatriz Díaz", "Ana López", "" };
            var employees = new[] { "3", "1", "20", "" };
            var contexts = people.Select((person, i) => new CertificationPersonContextSnapshot(person.Id, person.PublicId, null,
                names[i % 4], employees[i % 4], i % 4 < 2 ? instant.AddSeconds(2 + i % 4) : instant.ToOffset(TimeSpan.FromHours(i % 4 == 3 ? -5 : 0)),
                i % 4 == 3 ? [] : [new CertificationFormalAssignmentContext(i, true, 0, "CAJ", "Cajero",
                    [new CertificationOrganizationUnitSegment(0, "BANCO", "Banco"), new CertificationOrganizationUnitSegment(0, "SUC", i % 4 == 0 ? "Norte" : "Centro")])], [], [])).ToArray();
            run.CertificationCampaignId = campaign.Id;
            run.ScopeSnapshotJson = System.Text.Json.JsonSerializer.Serialize(new { personContexts = contexts });
            setup.CertificationCampaignRuns.Add(run);
            await setup.SaveChangesAsync();
            setup.CertificationCampaignEvents.AddRange(Enumerable.Range(0, 25).Reverse().Select(i => new CertificationCampaignEvent
            {
                CertificationCampaignId = campaign.Id, CertificationCampaignRunId = run.Id,
                Stage = "EvaluationStarted", Message = $"Evento de fecha {i}", OccurredAt = instant.AddSeconds(i).ToOffset(TimeSpan.FromHours(-5))
            }));
            var comparisons = new[] { "Compliant", "NotApplicable", "NotEvaluable", "Missing" };
            for (var i = 0; i < people.Length; i++) setup.CertificationItems.Add(new CertificationItem
            {
                CertificationCampaignId = campaign.Id, CertificationCampaignRunId = run.Id, PersonId = people[i].Id,
                CanonicalAccessKey = $"orden-persona-{i}", SequenceNumber = i + 1, AccessComparisonResult = comparisons[i / 4]
            });
            await setup.SaveChangesAsync();
            var item = await setup.CertificationItems.SingleAsync(x => x.CertificationCampaignRunId == run.Id && x.SequenceNumber == 13);
            setup.AccessDeviations.Add(new AccessDeviation { DeviationNumber = "ORDEN-CERT-FECHAS", CertificationCampaignId = campaign.Id, CertificationItemId = item.Id, DueDate = instant.AddDays(1) });
            await setup.SaveChangesAsync();
            await setup.AccessDeviations.Where(x => x.DeviationNumber == "ORDEN-CERT-FECHAS")
                .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.CreatedAt, instant).SetProperty(x => x.UpdatedAt, instant.AddSeconds(1)));
        }
        await using var db = new SataxisDbContext(options);
        var service = new CertificationCampaignApplicationService(db, null!, null!, null!, null!, new TestUser(true));
        foreach (var field in new[] { "person", "formal", "status", "capturedAt" })
        foreach (var direction in new[] { "asc", "desc" })
        {
            var actual = new List<Guid>();
            for (var page = 1; page <= 6; page++)
            {
                var result = await service.GetPersonResultsAsync(run.PublicId, new(Page: page, PageSize: 3, SortBy: field, SortDir: direction));
                Assert.NotNull(result);
                Assert.Equal(16, result.TotalCount);
                Assert.Equal(4, result.Counts.CertifiedWithoutFindings);
                Assert.Equal(4, result.Counts.NoApplicableAccess);
                Assert.Equal(4, result.Counts.CoverageIncomplete);
                Assert.Equal(4, result.Counts.WithFindings);
                Assert.All(result.Items, row => Assert.True(row.HistoricalContextAvailable));
                actual.AddRange(result.Items.Select(x => x.Person.PersonPublicId));
            }
            var within = field switch
            {
                "formal" => direction == "asc" ? new[] { 1, 2, 0, 3 } : new[] { 0, 1, 2, 3 },
                "capturedAt" => direction == "asc" ? new[] { 2, 3, 0, 1 } : new[] { 1, 0, 2, 3 },
                "status" => new[] { 0, 1, 2, 3 },
                _ => direction == "asc" ? new[] { 2, 0, 1, 3 } : new[] { 1, 0, 2, 3 }
            };
            var groups = field == "status" ? direction == "asc" ? new[] { 0, 2, 3, 1 } : new[] { 1, 3, 2, 0 } : new[] { 0, 1, 2, 3 };
            Assert.Equal(groups.SelectMany(group => within.Select(i => people[group * 4 + i].PublicId)), actual);
        }
        var filtered = await service.GetPersonResultsAsync(run.PublicId, new(Search: "Ana", Status: "WithFindings", SortBy: "person"));
        Assert.NotNull(filtered);
        Assert.Equal(2, filtered.TotalCount);
        Assert.Equal(8, filtered.Counts.Total);
        Assert.Equal(new[] { people[14].PublicId, people[12].PublicId }, filtered.Items.Select(x => x.Person.PersonPublicId));
        var runDetail = await service.GetRunAsync(run.PublicId);
        Assert.NotNull(runDetail);
        Assert.NotNull(runDetail.EventDetails);
        Assert.Equal(25, runDetail.EventDetails.Count);
        Assert.Equal(Enumerable.Range(0, 25).Select(i => instant.AddSeconds(i)), runDetail.EventDetails.Select(x => x.OccurredAt));
        Assert.Equal(runDetail.Events, runDetail.EventDetails.Select(x => x.Message));
        Assert.All(runDetail.EventDetails, x => Assert.Equal("EvaluationStarted", x.Stage));
        var deviation = Assert.Single(runDetail.AccessDeviations);
        Assert.Equal(instant, deviation.CreatedAt);
        Assert.Equal(instant.AddSeconds(1), deviation.UpdatedAt);
        Assert.Equal(instant.AddDays(1), deviation.DueDate);
        var unauthorized = new CertificationCampaignApplicationService(db, null!, null!, null!, null!, new TestUser());
        Assert.Null(await unauthorized.GetPersonResultsAsync(run.PublicId, new(SortBy: "formal")));
    }

    private static async Task VerifyCampaignExecutionSortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        var instant = DateTimeOffset.Parse("2032-09-13T06:00:37Z");
        var rows = new[]
        {
            new CertificationCampaignRun { RunNumber = "ORDEN-EJECUCION-1", StartedAt = instant.AddSeconds(1), FinishedAt = instant.AddSeconds(1) },
            new CertificationCampaignRun { RunNumber = "ORDEN-EJECUCION-2", StartedAt = instant.AddSeconds(2) },
            new CertificationCampaignRun { RunNumber = "ORDEN-EJECUCION-3", StartedAt = instant.ToOffset(TimeSpan.FromHours(-5)), FinishedAt = instant },
            new CertificationCampaignRun { RunNumber = "ORDEN-EJECUCION-4", StartedAt = instant, FinishedAt = instant },
        };
        await using (var setup = new SataxisDbContext(options))
        {
            var campaigns = new[] { "Zeta", "Ana", "Ana", "" }.Select((name, index) => new CertificationCampaign { Code = $"ORDEN-EJECUCIONES-{index}", Name = name }).ToArray();
            setup.CertificationCampaigns.AddRange(campaigns);
            await setup.SaveChangesAsync();
            var statuses = new[] { "Failed", "Running", "PendingVerification", "Verified" };
            var totals = new[] { 10, 2, 3, 3 };
            for (var index = 0; index < rows.Length; index++)
            {
                rows[index].CertificationCampaignId = campaigns[index].Id;
                rows[index].Status = statuses[index];
                rows[index].TotalItems = totals[index];
                rows[index].CompliantCount = Math.Min(index, 2);
            }
            rows[3].VerifiedAt = instant.AddMinutes(1);
            setup.CertificationCampaignRuns.AddRange(rows);
            setup.CertificationCampaignRuns.Add(new CertificationCampaignRun { RunNumber = "FUERA-DEL-RANGO", CertificationCampaignId = campaigns[0].Id, StartedAt = instant.AddDays(2) });
            await setup.SaveChangesAsync();
            var findings = new[] { 2, 0, 1, 1 };
            for (var index = 0; index < rows.Length; index++)
            {
                for (var number = 1; number <= totals[index]; number++)
                    setup.CertificationItems.Add(new CertificationItem
                    {
                        CertificationCampaignId = campaigns[index].Id, CertificationCampaignRunId = rows[index].Id,
                        CanonicalAccessKey = $"orden-ejecucion-{index}-{number}",
                        SequenceNumber = number, AccessComparisonResult = number <= findings[index]
                            ? index == 2 ? CertificationAccessComparisonResults.Unmapped : CertificationAccessComparisonResults.Missing
                            : number <= findings[index] + rows[index].CompliantCount
                                ? CertificationAccessComparisonResults.Compliant
                                : CertificationAccessComparisonResults.NotEvaluable
                    });
            }
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var service = new CertificationCampaignApplicationService(db, null!, null!, null!, null!, new TestUser(true));
        foreach (var field in new[] { "startedAt", "finishedAt", "verifiedAt", "campaignName", "status", "totalItems", "compliantCount", "deviationCount" })
        foreach (var direction in new[] { "asc", "desc" })
        {
            var first = await service.ListRunsAsync(instant.AddDays(-1), instant.AddDays(1), 1, 2, sortBy: field, sortDir: direction);
            var second = await service.ListRunsAsync(instant.AddDays(-1), instant.AddDays(1), 2, 2, sortBy: field, sortDir: direction);
            var expected = direction == "asc" ? new[] { rows[2], rows[3], rows[0], rows[1] }
                : field == "finishedAt" ? new[] { rows[0], rows[2], rows[3], rows[1] } : new[] { rows[1], rows[0], rows[2], rows[3] };
            var indices = field switch
            {
                "verifiedAt" => new[] { 3, 0, 1, 2 },
                "campaignName" => direction == "asc" ? new[] { 1, 2, 0, 3 } : new[] { 0, 1, 2, 3 },
                "status" => direction == "asc" ? new[] { 0, 1, 2, 3 } : new[] { 3, 2, 1, 0 },
                "totalItems" => direction == "asc" ? new[] { 1, 2, 3, 0 } : new[] { 0, 2, 3, 1 },
                "compliantCount" => direction == "asc" ? new[] { 0, 1, 2, 3 } : new[] { 2, 3, 1, 0 },
                "deviationCount" => direction == "asc" ? new[] { 1, 2, 3, 0 } : new[] { 0, 2, 3, 1 },
                _ => null
            };
            if (indices is not null) expected = indices.Select(index => rows[index]).ToArray();
            Assert.Equal(4, first.TotalCount);
            Assert.Equal(1, first.VerifiedCount);
            Assert.Equal(1, second.VerifiedCount);
            Assert.Equal(expected.Select(x => x.PublicId), first.Items.Concat(second.Items).Select(x => x.Id));
        }
        var searched = await service.ListRunsAsync(instant.AddDays(-1), instant.AddDays(1), 1, 1,
            sortBy: "startedAt", search: " Ana ");
        var searchedNext = await service.ListRunsAsync(instant.AddDays(-1), instant.AddDays(1), 2, 1,
            sortBy: "startedAt", search: "Ana");
        Assert.Equal(2, searched.TotalCount);
        Assert.Equal(0, searched.VerifiedCount);
        Assert.Equal(new[] { rows[2].PublicId, rows[1].PublicId }, searched.Items.Concat(searchedNext.Items).Select(x => x.Id));
        foreach (var (filter, index) in new[] { ("running", 1), ("pendingverification", 2), ("completed", 3), ("failed", 0) })
        {
            var filtered = await service.ListRunsAsync(instant.AddDays(-1), instant.AddDays(1), 1, 1,
                search: "ORDEN-EJECUCION", status: filter);
            Assert.Equal(1, filtered.TotalCount);
            Assert.Equal(index == 3 ? 1 : 0, filtered.VerifiedCount);
            Assert.Equal(rows[index].PublicId, Assert.Single(filtered.Items).Id);
        }
        Assert.Empty((await service.ListRunsAsync(instant.AddDays(-1), instant.AddDays(1), search: "FUERA-DEL-RANGO")).Items);
        Assert.Empty((await service.ListRunsAsync(instant.AddDays(-1), instant.AddDays(1), search: "Ana", status: "failed")).Items);
        var unauthorized = new CertificationCampaignApplicationService(db, null!, null!, null!, null!, new TestUser());
        Assert.Empty((await unauthorized.ListRunsAsync(instant.AddDays(-1), instant.AddDays(1), search: "Ana", status: "running")).Items);
        Assert.Empty((await unauthorized.ListRunsAsync(instant.AddDays(-1), instant.AddDays(1), sortBy: "finishedAt")).Items);
        Assert.Empty((await unauthorized.ListRunsAsync(instant.AddDays(-1), instant.AddDays(1), sortBy: "deviationCount")).Items);
    }

    private static async Task VerifyScheduledQueueCoverageAsync(DbContextOptions<SataxisDbContext> options)
    {
        var instant = DateTimeOffset.Parse("2026-09-13T06:00:37Z");
        var jobs = Enumerable.Range(0, 105).Select(i => new ScheduledJob
        { Code = $"ORDEN-CONFIG-{i:D3}", Name = $"Proceso {i:D3}", IsEnabled = true, NextRunAt = i == 104 ? null : instant.AddMinutes(i / 2), LastRunAt = i == 104 ? null : instant.AddMinutes(i / 2) }).ToArray();
        await using (var setup = new SataxisDbContext(options))
        {
            setup.ScheduledJobs.AddRange(jobs);
            await setup.SaveChangesAsync();
            setup.ScheduledJobRuns.AddRange(Enumerable.Range(0, 55).Select(i => new ScheduledJobRun
            { ScheduledJobId = jobs[0].Id, StartedAt = instant.AddSeconds(i), Status = ExecutionQueueStatuses.Running }));
            setup.ExecutionQueueItems.AddRange(Enumerable.Range(0, 105).Select(i => new ExecutionQueueItem
            { QueueName = "certification", JobType = ExecutionQueueTypes.CertificationCampaign, Status = ExecutionQueueStatuses.Queued, AvailableAt = instant.AddMinutes(i) }));
            setup.ExecutionQueueItems.Add(new() { JobType = ExecutionQueueTypes.OperationalCatalogLifecycle,
                EntityType = ModelActionExecutionPolicies.ScheduledJobEntityType, EntityId = jobs[104].Id,
                OperationType = ExecutionOperationTypes.Delete, Status = ExecutionQueueStatuses.Paused });
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var service = new ScheduledJobService(db, new ExecutionQueueService(db));
        var queue = await service.GetQueueOverviewAsync(false, new ScheduledQueueQueryRequest(PageSize: 100));
        var all = queue.Items.ToList();
        for (var page = 2; (page - 1) * queue.PageSize < queue.Total; page++)
            all.AddRange((await service.GetQueueOverviewAsync(false, new ScheduledQueueQueryRequest(Page: page, PageSize: 100))).Items);
        Assert.Equal(105, all.Count(x => x.Source == "ExecutionQueue"));
        Assert.Equal(106, all.Count(x => x.Source == "ScheduledJob"));
        Assert.True((await service.GetRunsAsync(jobs[0].PublicId, 200))!.Items.Count(x => x.Status == ExecutionQueueStatuses.Running) >= 55);
        var pending = Assert.Single(all, x => x.Id == jobs[104].PublicId);
        Assert.True(pending.DeletionPending);
        Assert.False(pending.CanRunNow);
        Assert.False(pending.CanPause);
        var crud = new CrudService<ScheduledJob>(db, null!);
        foreach (var field in new[] { "nextRunAt", "lastRunAt" })
        foreach (var direction in new[] { "asc", "desc" })
        {
            var first = await crud.ListAsync(new(1, 100, "ORDEN-CONFIG", field, direction));
            var second = await crud.ListAsync(new(2, 100, "ORDEN-CONFIG", field, direction));
            var expected = direction == "asc" ? jobs.OrderBy(x => x.NextRunAt == null).ThenBy(x => x.NextRunAt).ThenBy(x => x.Id)
                : jobs.OrderBy(x => x.NextRunAt == null).ThenByDescending(x => x.NextRunAt).ThenBy(x => x.Id);
            Assert.Equal(105, first.Total);
            Assert.Equal(expected.Select(x => x.PublicId), first.Items.Concat(second.Items).Select(x => x.PublicId));
        }
    }

    private static async Task VerifyScheduledDisplaySortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        var states = new[] { "Idle", "Queued", "Scheduled", "Ready", "Running", "Completed", "CompletedWithWarnings",
            "Failed", "Paused", "Disabled", "Cancelled", "Retry", "Especial", "", "Running" };
        var stateLabels = new[] { "En espera", "En cola", "Programado", "Listo para ejecutar", "En ejecución", "Completado",
            "Completado con advertencias", "Fallido", "Pausado", "Deshabilitado", "Cancelado", "En reintento", "Especial", "", "Deshabilitado" };
        var types = new[] { "Weekly", "Daily", "Once", "Monthly", "Quarterly", "Cron", "Manual", "Especial", "", "Hourly" };
        var typeLabels = new[] { "Semanal", "Diaria", "Una vez", "Mensual", "Trimestral", "Programación avanzada", "Manual", "Especial", "", "Por hora" };
        var jobs = Enumerable.Range(0, 25).Select(i => new ScheduledJob
        {
            Code = $"ORDEN-ETIQUETAS-{i:D2}", Name = i == 0 ? "" : i % 3 == 0 ? "Carga de Personas" : "Lectura AD Nova",
            JobType = i % 2 == 0 ? "ConnectorRead" : "ImportPersons", ScheduleType = types[i % types.Length],
            ParametersJson = $"{{\"startTime\":\"{23 - i % 24:D2}:00\",\"daysOfWeek\":[\"WED\",\"MON\"]}}",
            Status = i < states.Length ? states[i] : "Idle", IsEnabled = i != 14 && i != 15,
            LastResultMessage = i % 4 == 0 ? "" : i % 3 == 0 ? "Acceso leído" : "Trabajo terminado",
        }).ToArray();
        var expectedStates = stateLabels.Concat(Enumerable.Repeat("Eliminación pendiente", 5)).Concat(Enumerable.Repeat("En espera", 5)).ToArray();
        expectedStates[21] = "Eliminación pendiente";
        await using (var setup = new SataxisDbContext(options))
        {
            setup.ScheduledJobs.AddRange(jobs);
            await setup.SaveChangesAsync();
            var taskStates = new[] { "Paused", "Scheduled", "Queued", "Retry", "Running", "Completed", "Failed", "Running", "Running", "Running" };
            setup.ExecutionQueueItems.AddRange(Enumerable.Range(15, 10).Select(i => new ExecutionQueueItem
            {
                EntityId = jobs[i].Id, EntityType = i == 24 ? ModelActionExecutionPolicies.SysUserEntityType : ModelActionExecutionPolicies.ScheduledJobEntityType,
                JobType = ExecutionQueueTypes.OperationalCatalogLifecycle,
                OperationType = i == 23 ? ExecutionOperationTypes.Create : ExecutionOperationTypes.Delete,
                Status = taskStates[i - 15], IsDeleted = i == 22,
            }));
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var crud = new CrudService<ScheduledJob>(db, null!);
        var service = new ScheduledJobService(db, new ExecutionQueueService(db));
        var comparer = StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("es-ES"), true);
        foreach (var field in new[] { "name", "scheduleType", "status", "lastResultMessage" })
        foreach (var direction in new[] { "asc", "desc" })
        {
            var records = new List<ScheduledJob>();
            for (var page = 1; page <= 5; page++)
            {
                var result = await crud.ListAsync(new(page, 5, "ORDEN-ETIQUETAS", field, direction));
                Assert.Equal(25, result.Total);
                records.AddRange(result.Items);
            }
            var labels = Enumerable.Range(0, jobs.Length).Select(i => new
            {
                Job = jobs[i], Label = field == "name" ? jobs[i].Name : field == "scheduleType" ? typeLabels[i % types.Length]
                    : field == "lastResultMessage" ? jobs[i].LastResultMessage : expectedStates[i],
            });
            var nonEmptyFirst = labels.OrderBy(x => x.Label == "");
            var expected = (direction == "asc" ? nonEmptyFirst.ThenBy(x => x.Label, comparer)
                : nonEmptyFirst.ThenByDescending(x => x.Label, comparer)).ThenBy(x => x.Job.Id);
            Assert.Equal(expected.Select(x => x.Job.PublicId), records.Select(x => x.PublicId));
            await service.DecorateDeletionStateAsync(records);
            Assert.Equal(jobs.Skip(15).Take(5).Append(jobs[21]).Select(x => x.PublicId).OrderBy(x => x),
                records.Where(x => x.DeletionPending).Select(x => x.PublicId).OrderBy(x => x));
        }

        var moduleCodes = new[] { "CONNECTOR_READ_ALL", "IDENTITY_SOURCE_IMPORT", "ACCESS_RECONCILIATION",
            "CERTIFICATION_EXECUTION", "REPORT_GENERATION", "EVIDENCE_RETENTION" };
        var modulesForCode = new[] { "Conectores y accesos efectivos", "Conectores y Identidades", "Centro de certificación",
            "Centro de certificación", "Reportes y auditoría", "Auditoría y evidencias" };
        var moduleTypes = new[] { "ConnectorRead", "IdentityImport", "Reconciliation", "Certification", "Report", "EvidenceRetention", "Otro" };
        var modulesForType = new[] { "Conectores", "Identidades", "Centro de certificación", "Centro de certificación",
            "Reportes y auditoría", "Auditoría y evidencias", "Configuración" };
        await using (var setup = new SataxisDbContext(options))
        {
            var ids = jobs.Select(x => x.Id).ToArray();
            var persisted = await setup.ScheduledJobs.Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id);
            for (var i = 0; i < jobs.Length; i++)
            {
                var job = persisted[jobs[i].Id];
                job.Name = $"ORDEN-MODULO-{i:D2}";
                job.JobType = moduleTypes[i % moduleTypes.Length];
                if (i < moduleCodes.Length) job.Code = moduleCodes[i];
            }
            await setup.SaveChangesAsync();
        }
        foreach (var direction in new[] { "asc", "desc" })
        {
            var records = new List<ScheduledJob>();
            for (var page = 1; page <= 5; page++)
            {
                var result = await crud.ListAsync(new(page, 5, "ORDEN-MODULO", "module", direction));
                Assert.Equal(25, result.Total);
                records.AddRange(result.Items);
            }
            var labels = jobs.Select((job, i) => new { Job = job,
                Label = i < moduleCodes.Length ? modulesForCode[i] : modulesForType[i % moduleTypes.Length] });
            var expected = (direction == "asc" ? labels.OrderBy(x => x.Label, comparer)
                : labels.OrderByDescending(x => x.Label, comparer)).ThenBy(x => x.Job.Id);
            Assert.Equal(expected.Select(x => x.Job.PublicId), records.Select(x => x.PublicId));
        }
    }

    private static async Task VerifyScheduledRunSortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        var instant = DateTimeOffset.Parse("2026-09-13T06:00:37Z");
        var job = new ScheduledJob { Code = "ORDEN-BITACORA", Name = "Proceso con historial" };
        string[] resultLabels = ["Zulu", "Alfa", "Beta", "Alfa", "", new string('Z', 4500), "Gamma"];
        string[] details = ["{}", "{\"error\":\"Alfa\",\"summary\":\"Zulu oculto\"}", "{\"summary\":\"Beta\"}", "JSON inválido", "{}",
            JsonSerializer.Serialize(new { error = new string('Z', 4500) }), "[{},{}]"];
        ScheduledJobRun[] rows;
        await using (var setup = new SataxisDbContext(options))
        {
            setup.ScheduledJobs.Add(job);
            await setup.SaveChangesAsync();
            rows = Enumerable.Range(0, 55).Select(i => new ScheduledJobRun
            { ScheduledJobId = job.Id, Status = i % 3 == 0 ? "Running" : i % 3 == 1 ? "Failed" : "Completed", StartedAt = instant.AddSeconds(i / 2), FinishedAt = i == 54 ? null : instant.AddMinutes(i / 2),
                ResultMessage = i % 7 is 1 or 2 or 5 ? "Texto oculto" : resultLabels[i % 7], DetailsJson = details[i % 7] }).ToArray();
            setup.ScheduledJobRuns.AddRange(rows);
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var service = new ScheduledJobService(db, new ExecutionQueueService(db));
        foreach (var field in new[] { "startedAt", "finishedAt" })
        foreach (var direction in new[] { "asc", "desc" })
        {
            var first = (await service.GetRunsAsync(job.PublicId, 50, page: 1, sortBy: field, sortDir: direction))!;
            var second = (await service.GetRunsAsync(job.PublicId, 50, page: 2, sortBy: field, sortDir: direction))!;
            Func<ScheduledJobRun, DateTimeOffset?> key = x => field == "startedAt" ? x.StartedAt : x.FinishedAt;
            var expected = direction == "asc"
                ? rows.OrderBy(x => key(x) == null).ThenBy(key).ThenBy(x => x.Id)
                : rows.OrderBy(x => key(x) == null).ThenByDescending(key).ThenBy(x => x.Id);
            Assert.Equal(55, first.Total);
            Assert.Equal(5, second.Items.Count);
            Assert.Equal(expected.Select(x => x.PublicId), first.Items.Concat(second.Items).Select(x => x.Id));
        }
        foreach (var direction in new[] { "asc", "desc" })
        {
            var first = (await service.GetRunsAsync(job.PublicId, 50, page: 1, sortBy: "status", sortDir: direction))!;
            var second = (await service.GetRunsAsync(job.PublicId, 50, page: 2, sortBy: "status", sortDir: direction))!;
            string Label(ScheduledJobRun row) => row.Status == "Completed" ? "Completado" : row.Status == "Running" ? "En ejecución" : "Fallido";
            var expected = (direction == "asc" ? rows.OrderBy(Label) : rows.OrderByDescending(Label)).ThenBy(row => row.Id);
            Assert.Equal(expected.Select(x => x.PublicId), first.Items.Concat(second.Items).Select(x => x.Id));
        }
        Assert.Null(await service.GetRunsAsync(Guid.NewGuid(), 20));
        foreach (var direction in new[] { "asc", "desc" })
        {
            var first = (await service.GetRunsAsync(job.PublicId, 50, page: 1, sortBy: "result", sortDir: direction))!;
            var second = (await service.GetRunsAsync(job.PublicId, 50, page: 2, sortBy: "result", sortDir: direction))!;
            var labels = rows.Select((row, index) => new { Row = row, Label = resultLabels[index % resultLabels.Length] });
            var nonEmptyFirst = labels.OrderBy(x => x.Label == "");
            var expected = (direction == "asc" ? nonEmptyFirst.ThenBy(x => x.Label)
                : nonEmptyFirst.ThenByDescending(x => x.Label)).ThenBy(x => x.Row.Id);
            Assert.Equal(55, first.Total);
            Assert.Equal(5, second.Items.Count);
            Assert.Equal(expected.Select(x => x.Row.PublicId), first.Items.Concat(second.Items).Select(x => x.Id));
        }
    }

    private static async Task VerifyWorkerCommandsSortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        var instant = DateTimeOffset.Parse("2026-09-13T06:00:37Z");
        var rows = new[]
        {
            new WorkerControlCommand { RequestedAt = instant.AddSeconds(2), AcknowledgedAt = instant.AddSeconds(2), CompletedAt = instant.AddSeconds(2), TargetWorkerName = "Beta", Reason = "Orden comandos" },
            new WorkerControlCommand { RequestedAt = instant.AddSeconds(3), Reason = "Orden comandos" },
            new WorkerControlCommand { RequestedAt = instant.ToOffset(TimeSpan.FromHours(-3)), AcknowledgedAt = instant.ToOffset(TimeSpan.FromHours(-3)), CompletedAt = instant.ToOffset(TimeSpan.FromHours(-3)), TargetWorkerName = "Alfa", Reason = "Orden comandos" },
            new WorkerControlCommand { RequestedAt = instant, AcknowledgedAt = instant, CompletedAt = instant, TargetWorkerName = "Alfa", Reason = "Orden comandos" },
        };
        await using (var setup = new SataxisDbContext(options))
        {
            setup.WorkerControlCommands.AddRange(rows);
            setup.WorkerControlCommands.AddRange(Enumerable.Range(0, 51).Select(index => new WorkerControlCommand { RequestedAt = instant.AddDays(1).AddSeconds(index), Reason = "Otros comandos" }));
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var service = new ExecutionQueueService(db);
        foreach (var field in new[] { "requestedAt", "acknowledgedAt", "completedAt", "targetWorkerName" })
        foreach (var direction in new[] { "asc", "desc" })
        {
            var first = await service.ControlCommandsAsync(new(1, 2, "Orden comandos", field, direction));
            var second = await service.ControlCommandsAsync(new(2, 2, "Orden comandos", field, direction));
            var expected = direction == "asc" ? new[] { rows[2], rows[3], rows[0], rows[1] }
                : field == "requestedAt" ? new[] { rows[1], rows[0], rows[2], rows[3] }
                : new[] { rows[0], rows[2], rows[3], rows[1] };
            Assert.Equal(4, first.Total);
            Assert.Equal(expected.Select(row => row.Id), first.Items.Concat(second.Items).Select(row => row.InternalId));
        }
        var last = await service.ControlCommandsAsync(new(99, 20));
        Assert.Equal(55, last.Total);
        Assert.Equal(3, last.Page);
        Assert.Equal(15, last.Items.Count);
    }

    private static async Task VerifyWorkerCommandLabelsSortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        var commands = new[] { "RestartService", "ReloadConfiguration", "StopService", "reload", "Pause", "Resume", "", "X" };
        var statuses = new[] { "Completed", "Failed", "Requested", "Acknowledged", "Cancelled", "Requested", "", "X" };
        var rows = commands.Select((type, index) => new WorkerControlCommand
        {
            CommandType = type, Status = statuses[index], Reason = "Etiquetas supervisor",
            TargetWorkerName = $"Servicio {commands.Length - index}"
        }).ToArray();
        await using (var setup = new SataxisDbContext(options))
        {
            setup.WorkerControlCommands.AddRange(rows);
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var service = new ExecutionQueueService(db);
        foreach (var field in new[] { "commandType", "status" })
        foreach (var direction in new[] { "asc", "desc" })
        {
            var actual = new List<long>();
            for (var page = 1; page <= 4; page++)
            {
                var result = await service.ControlCommandsAsync(new(page, 2, "Etiquetas supervisor", field, direction));
                Assert.Equal(8, result.Total);
                actual.AddRange(result.Items.Select(x => x.InternalId));
            }
            var expected = field == "commandType"
                ? direction == "asc" ? new[] { 1, 3, 2, 4, 5, 0, 7, 6 } : new[] { 7, 0, 5, 4, 2, 1, 3, 6 }
                : direction == "asc" ? new[] { 4, 3, 1, 7, 0, 2, 5, 6 } : new[] { 2, 5, 0, 7, 1, 3, 4, 6 };
            Assert.Equal(expected.Select(i => rows[i].Id), actual);
        }
    }

    private static async Task VerifyCompleteWorkerListAsync(DbContextOptions<SataxisDbContext> options)
    {
        var now = DateTimeOffset.UtcNow;
        await using (var setup = new SataxisDbContext(options))
        {
            setup.WorkerNodes.AddRange(Enumerable.Range(1, 55).Select(i => new WorkerNode
            { WorkerName = $"orden-worker-{i:D2}", MachineName = "Prueba", LastHeartbeatAt = now, StartedAt = now.AddHours(-1) }));
            setup.WorkerNodes.Add(new() { WorkerName = "Sin actividad reciente", LastHeartbeatAt = now.AddMinutes(-3), StartedAt = now.AddDays(-1) });
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var metrics = await new ExecutionQueueService(db).MetricsAsync();
        Assert.Equal(55, metrics.Workers.Count);
        Assert.Equal(55, metrics.WorkersOnline);
        Assert.All(metrics.Workers, worker => Assert.Equal(now.AddHours(-1), worker.StartedAt));
    }

    private static async Task VerifyExceptionStatusSortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        var future = DateTimeOffset.UtcNow.AddDays(10);
        var approver = new SysUser { Username = "orden-excepcion", DisplayName = "Aprobador de prueba", Email = "orden-excepcion@example.test", IsActive = true };
        var rows = Enumerable.Range(0, 8).Select(i => new AccessPolicyException
        { Justification = $"orden-excepcion-{i}", ExpiresAt = future, Status = "Active" }).ToArray();
        await using (var setup = new SataxisDbContext(options))
        {
            setup.SysUsers.Add(approver);
            await setup.SaveChangesAsync();
            rows[0].ApprovedBySysUserId = approver.Id;
            rows[1].ExpiresAt = future.AddDays(-20);
            rows[2].Status = "Revoked";
            rows[2].ExpiresAt = future.AddDays(-20);
            rows[3].ExpiresAt = future.AddDays(-20);
            rows[4].Status = "";
            rows[5].Status = "Approved";
            rows[5].ApprovedBySysUserId = approver.Id;
            rows[6].Status = "Revisión";
            rows[7].Status = "Revocada";
            setup.AccessPolicyExceptions.AddRange(rows);
            setup.AccessPolicyExceptions.Add(new() { Justification = "Fuera del filtro", ExpiresAt = future });
            await setup.SaveChangesAsync();
            setup.ExecutionQueueItems.Add(new()
            {
                JobType = ExecutionQueueTypes.OperationalCatalogLifecycle,
                EntityType = ModelActionExecutionPolicies.AccessPolicyExceptionEntityType,
                EntityId = rows[3].Id, OperationType = ExecutionOperationTypes.Revoke, Status = ExecutionQueueStatuses.Queued
            });
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var service = new AccessCatalogPublicBoundaryService(db);
        foreach (var direction in new[] { "asc", "desc" })
        {
            var first = await service.ListExceptionsByVisibleStatusAsync(new(1, 4, "orden-excepcion", "visibleStatus", direction));
            var second = await service.ListExceptionsByVisibleStatusAsync(new(2, 4, "orden-excepcion", "visibleStatus", direction));
            var expected = direction == "asc" ? new[] { 4, 6, 3, 2, 7, 1, 0, 5 } : new[] { 0, 5, 1, 2, 7, 3, 6, 4 };
            Assert.Equal(8, first.Total);
            Assert.Equal(expected.Select(i => rows[i].PublicId), first.Items.Concat(second.Items).Select(x => x.Id));
            var pending = Assert.Single(first.Items.Concat(second.Items), x => x.Id == rows[3].PublicId);
            Assert.True(pending.RevocationPending);
            Assert.True(pending.IsExpired);
            Assert.NotNull(pending.RevocationTaskId);
        }
        var crud = new CrudService<AccessPolicyException>(db, null!);
        var byReason = await crud.ListAsync(new(2, 4, "orden-excepcion", "justification", "asc"));
        Assert.Equal(rows.Skip(4).Select(x => x.PublicId), byReason.Items.Select(x => x.PublicId));
    }

    private static async Task VerifyProgressSortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        var rows = new[]
        {
            new ExecutionQueueItem { JobType = "Orden de progreso", ProgressPercent = 75, ProgressCurrent = 3, ProgressTotal = 4 },
            new ExecutionQueueItem { JobType = "Orden de progreso", ProgressPercent = 25, ProgressCurrent = 10, ProgressTotal = 40 },
            new ExecutionQueueItem { JobType = "Orden de progreso", ProgressPercent = 50, ProgressCurrent = 1, ProgressTotal = 2 },
            new ExecutionQueueItem { JobType = "Orden de progreso", ProgressPercent = 25, ProgressCurrent = 1, ProgressTotal = 4 },
            new ExecutionQueueItem { JobType = "Orden de progreso", ProgressPercent = 120 },
            new ExecutionQueueItem { JobType = "Orden de progreso", ProgressPercent = 100 },
            new ExecutionQueueItem { JobType = "Orden de progreso", ProgressPercent = 0 },
            new ExecutionQueueItem { JobType = "Orden de progreso", ProgressPercent = -10 },
        };
        await using (var setup = new SataxisDbContext(options))
        {
            setup.ExecutionQueueItems.AddRange(rows);
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var service = new ExecutionQueueService(db);
        foreach (var direction in new[] { "asc", "desc" })
        {
            var first = await service.ListAsync(new(1, 4, SortBy: "progressPercent", SortDir: direction), jobType: "Orden de progreso");
            var second = await service.ListAsync(new(2, 4, SortBy: "progressPercent", SortDir: direction), jobType: "Orden de progreso");
            var expected = direction == "asc" ? new[] { 6, 7, 1, 3, 2, 0, 4, 5 } : new[] { 4, 5, 0, 2, 1, 3, 6, 7 };
            Assert.Equal(expected.Select(i => rows[i].Id), first.Items.Concat(second.Items).Select(x => x.Id));
        }
    }

    private static async Task VerifyAttemptSortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        var rows = new[]
        {
            new ExecutionQueueItem { JobType = "Orden de intentos", Attempts = 2, MaxAttempts = 10 },
            new ExecutionQueueItem { JobType = "Orden de intentos", Attempts = 1, MaxAttempts = 3 },
            new ExecutionQueueItem { JobType = "Orden de intentos", Attempts = 3, MaxAttempts = 3 },
            new ExecutionQueueItem { JobType = "Orden de intentos", Attempts = 2, MaxAttempts = 3 },
        };
        await using (var setup = new SataxisDbContext(options))
        {
            setup.ExecutionQueueItems.AddRange(rows);
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var service = new ExecutionQueueService(db);
        foreach (var direction in new[] { "asc", "desc" })
        {
            var first = await service.ListAsync(new(1, 2, SortBy: "attempts", SortDir: direction), jobType: "Orden de intentos");
            var second = await service.ListAsync(new(2, 2, SortBy: "attempts", SortDir: direction), jobType: "Orden de intentos");
            var expected = direction == "asc" ? new[] { rows[1], rows[0], rows[3], rows[2] } : new[] { rows[2], rows[0], rows[3], rows[1] };
            Assert.Equal(expected.Select(x => x.Id), first.Items.Concat(second.Items).Select(x => x.Id));
        }
    }

    private static async Task VerifyAccessGovernancePolicySortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        var instant = DateTimeOffset.Parse("2035-09-13T06:00:37Z");
        var policies = Enumerable.Range(0, 55).Select(index => new AccessGovernancePolicy
        {
            Code = $"ORDPOLICY-{index:000}", Name = index == 54 ? "" : $"Política {index % 7}",
            RequiredApprovalCount = (54 - index) % (ApprovalWorkflowRules.MaximumLevels + 1), MinimumCriticality = new[] { "Low", "Medium", "High", "Critical", "" }[index % 5],
            Status = index % 2 == 0 ? "Active" : "Inactive", RequiresEvidence = index % 3 == 0,
            AppliesToGrant = index % 4 == 0, AppliesToRevoke = index % 5 == 0
        }).ToArray();
        await using (var setup = new SataxisDbContext(options))
        {
            var person = new Person { EmployeeNumber = "ORDPOLICY-APROBADOR", FirstName = "Aprobador de políticas" };
            setup.Persons.Add(person);
            await setup.SaveChangesAsync();
            var user = new SysUser { Username = "ORDPOLICY-APROBADOR", Email = "ordpolicy-aprobador@example.test", PersonId = person.Id, IsActive = true };
            setup.SysUsers.Add(user);
            await setup.SaveChangesAsync();
            foreach (var policy in policies)
                policy.ApprovalLevels = Enumerable.Range(0, policy.RequiredApprovalCount)
                    .Select(_ => new ApprovalLevelDefinition { UserId = user.PublicId }).ToList();
            setup.AccessGovernancePolicies.AddRange(policies);
            await setup.SaveChangesAsync();
            for (var index = 0; index < policies.Length; index++)
            {
                var created = instant.AddSeconds(index / 2).ToOffset(TimeSpan.FromHours(index % 2 == 0 ? -3 : -5));
                DateTimeOffset? updated = index == 54 ? null : instant.AddMinutes(54 - index);
                var id = policies[index].Id;
                await setup.AccessGovernancePolicies.Where(x => x.Id == id).ExecuteUpdateAsync(update => update
                    .SetProperty(x => x.CreatedAt, created).SetProperty(x => x.UpdatedAt, updated));
            }
        }
        await using var verify = new SataxisDbContext(options);
        var saved = await verify.AccessGovernancePolicies.AsNoTracking().Where(x => x.Code.StartsWith("ORDPOLICY-")).ToListAsync();
        var service = new CrudService<AccessGovernancePolicy>(verify, null!);
        object? Value(AccessGovernancePolicy row, string field) => field switch
        {
            "minimumCriticality" => row.MinimumCriticality switch { "Low" => "Baja", "Medium" => "Media", "High" => "Alta", "Critical" => "Crítica", _ => "Cualquier criticidad" },
            "status" => row.Status == "Active" ? "Activa" : "Desactivada",
            "name" => string.IsNullOrWhiteSpace(row.Name) ? null : row.Name,
            "code" => row.Code, "requiredApprovalCount" => row.RequiredApprovalCount,
            "requiresEvidence" => row.RequiresEvidence,
            "appliesToGrant" => row.AppliesToGrant, "appliesToRevoke" => row.AppliesToRevoke,
            "createdAt" => row.CreatedAt, _ => row.UpdatedAt
        };
        var comparer = Comparer<object?>.Create((left, right) => left is string a && right is string b
            ? System.Globalization.CultureInfo.GetCultureInfo("es-AR").CompareInfo.Compare(a, b, System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace)
            : System.Collections.Comparer.DefaultInvariant.Compare(left, right));
        foreach (var field in new[] { "code", "name", "requiredApprovalCount", "requiresEvidence", "appliesToGrant", "appliesToRevoke", "minimumCriticality", "status", "createdAt", "updatedAt" })
        foreach (var direction in new[] { "asc", "desc" })
        {
            var actual = new List<Guid>();
            for (var page = 1; page <= 3; page++)
            {
                var result = await service.ListAsync(new(page, 20, "ORDPOLICY-", field, direction));
                Assert.Equal(55, result.Total);
                actual.AddRange(result.Items.Select(x => x.PublicId));
            }
            var expected = saved.OrderBy(x => Value(x, field) is null);
            expected = direction == "asc" ? expected.ThenBy(x => Value(x, field), comparer) : expected.ThenByDescending(x => Value(x, field), comparer);
            Assert.True(expected.ThenBy(x => x.Id).Select(x => x.PublicId).SequenceEqual(actual), $"Orden de políticas por {field} {direction}.");
        }
    }

    private static async Task VerifyAgileExpirationPolicyDatesAsync(DbContextOptions<SataxisDbContext> options)
    {
        var instant = DateTimeOffset.Parse("2034-09-13T06:00:37Z");
        var role = new AgileRole { Code = "FECHAS-POLITICA-AGILE", Name = "Rol para fechas de política" };
        string overrideKey;
        const string defaultKey = "AgileExpirationPolicy:AgileRole:Default";
        await using (var setup = new SataxisDbContext(options))
        {
            setup.AgileRoles.Add(role);
            await setup.SaveChangesAsync();
            overrideKey = $"AgileExpirationPolicy:AgileRole:{role.Id}";
            foreach (var key in new[] { defaultKey, overrideKey }) setup.SystemParameters.Add(new SystemParameter
            {
                Key = key, ValueType = "Json", Group = "AgileExpiration",
                Value = "{\"Policy\":\"ReviewBeforeExpiration\",\"NoticeDays\":15,\"GraceDays\":3}"
            });
            await setup.SaveChangesAsync();
            await setup.SystemParameters.Where(x => x.Key == defaultKey || x.Key == overrideKey).ExecuteUpdateAsync(setters => setters
                .SetProperty(x => x.CreatedAt, instant).SetProperty(x => x.UpdatedAt, instant.AddSeconds(1)));
        }
        await using var verify = new SataxisDbContext(options);
        var policies = await new AgileExpirationService(verify).GetPoliciesAsync();
        var selected = policies.Where(x => x.SourceType == "AgileRole").ToArray();
        Assert.Equal(2, selected.Length);
        Assert.All(selected, x => { Assert.Equal(instant, x.CreatedAt); Assert.Equal(instant.AddSeconds(1), x.UpdatedAt); });
        Assert.Equal(role.PublicId, Assert.Single(selected.Where(x => x.IsOverride)).SourceId);
        var unconfigured = Assert.Single(policies.Where(x => x.SourceType == "AgileTribe" && !x.IsOverride));
        Assert.Null(unconfigured.CreatedAt); Assert.Null(unconfigured.UpdatedAt);
    }

    private static async Task VerifyGeneratedReportOrderingAsync(DbContextOptions<SataxisDbContext> options)
    {
        var persons = new[]
        {
            new Person { FirstName = "REPORTE-ORDEN-B", EmployeeNumber = "REPORTE-ORDEN-20" },
            new Person { FirstName = "REPORTE-ORDEN-A", EmployeeNumber = "REPORTE-ORDEN-3" },
            new Person { FirstName = "REPORTE-ORDEN-A", EmployeeNumber = "REPORTE-ORDEN-10" },
        };
        await using (var setup = new SataxisDbContext(options))
        {
            setup.Persons.AddRange(persons);
            await setup.SaveChangesAsync();
        }
        foreach (var (field, direction, expected) in new[]
        {
            ("persona", "asc", new[] { persons[1], persons[2], persons[0] }),
            ("persona", "desc", new[] { persons[0], persons[1], persons[2] }),
            ("legajo", "asc", new[] { persons[2], persons[0], persons[1] }),
            ("legajo", "desc", new[] { persons[1], persons[0], persons[2] }),
        })
        {
            // La exportación conserva todo el resultado; el límite del listado no la recorta.
            var filters = new Dictionary<string, string> { ["field_persona"] = "REPORTE-ORDEN", ["sortBy"] = field, ["sortDir"] = direction, ["limit"] = "2" };
            Guid id;
            await using (var generate = new SataxisDbContext(options))
            {
                var result = await new ReportService(generate, new ReportTestTimeZone()).GenerateAsync(new("ORG_PERSONNEL_BY_POSITION", "JSON", FiltersJson: System.Text.Json.JsonSerializer.Serialize(filters)));
                Assert.Equal("Completed", result.Status);
                id = result.Id;
            }
            await using var verify = new SataxisDbContext(options);
            var stored = await verify.ReportRuns.AsNoTracking().SingleAsync(x => x.PublicId == id);
            using var content = System.Text.Json.JsonDocument.Parse(stored.Content);
            var rows = content.RootElement.GetProperty("rows").EnumerateArray().ToArray();
            Assert.Equal(expected.Select(x => x.EmployeeNumber), rows.Select(row => row.GetProperty("legajo").GetString()));
            Assert.All(rows, row => Assert.False(row.TryGetProperty("__sort_id", out _)));
            Assert.Contains("sortBy", stored.FiltersJson);
        }
    }

    [Fact]
    public async Task GeneratedReportDatesPreserveDetectionEvidenceAndTimeZones()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await VerifyGeneratedReportDatesAsync(fixture.Options);
    }

    private static async Task VerifyGeneratedReportDatesAsync(DbContextOptions<SataxisDbContext> options)
    {
        var instant = DateTimeOffset.Parse("2034-09-13T06:00:37Z");
        var person = new Person { FirstName = "REPORTE-FECHAS-PERSONA", EmployeeNumber = "REPORTE-FECHAS-LEG", HireDate = DateTimeOffset.Parse("2026-09-13T00:00:00+14:00"), TerminationDate = DateTimeOffset.Parse("2026-09-14T00:00:00-12:00") };
        var company = new Company { Code = "REPORTE-FECHAS-CIA", Name = "REPORTE-FECHAS-EMPRESA" };
        var platform = new TechnicalPlatform { Code = "REPORTE-FECHAS-PLAT", Name = "REPORTE-FECHAS-PLATAFORMA" };
        await using (var setup = new SataxisDbContext(options))
        {
            setup.Persons.Add(person); setup.Companies.Add(company); setup.TechnicalPlatforms.Add(platform);
            await setup.SaveChangesAsync();
            setup.Accounts.Add(new Account { Username = "REPORTE-FECHAS-CUENTA", NormalizedUsername = "REPORTE-FECHAS-CUENTA", TechnicalPlatformId = platform.Id, PersonId = person.Id, LastLoginAt = instant.ToOffset(TimeSpan.FromHours(-5)), ExpiresAt = instant.AddSeconds(2) });
            setup.AccessDeviations.Add(new AccessDeviation { DeviationNumber = "REPORTE-FECHAS-DESVIO", PersonId = person.Id, DueDate = instant.AddDays(1) });
            await setup.SaveChangesAsync();
            await setup.Companies.Where(x => x.Id == company.Id).ExecuteUpdateAsync(setters => setters.SetProperty(x => x.CreatedAt, instant).SetProperty(x => x.UpdatedAt, instant.AddSeconds(1)));
            await setup.AccessDeviations.Where(x => x.DeviationNumber == "REPORTE-FECHAS-DESVIO").ExecuteUpdateAsync(setters => setters.SetProperty(x => x.CreatedAt, instant).SetProperty(x => x.UpdatedAt, instant.AddSeconds(1)));
            var deviation = await setup.AccessDeviations.SingleAsync(x => x.DeviationNumber == "REPORTE-FECHAS-DESVIO");
            var trackingCase = new AccessDeviationCase
            {
                CaseNumber = deviation.DeviationNumber, IdentityKey = "REPORTE-FECHAS-PERSONA",
                TargetKey = "REPORTE-FECHAS-OBJETIVO", DueDate = instant.AddDays(1)
            };
            setup.AccessDeviationCases.Add(trackingCase);
            await setup.SaveChangesAsync();
            var detection = new AccessDeviationDetection
            {
                AccessDeviationCaseId = trackingCase.Id, AccessDeviationId = deviation.Id,
                OriginKey = "REPORTE-FECHAS-DETECCION", DetectedAt = instant, EvidenceAt = instant
            };
            setup.AccessDeviationDetections.Add(detection);
            await setup.SaveChangesAsync();
            await setup.AccessDeviationDetections.Where(x => x.Id == detection.Id)
                .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.CreatedAt, instant));
        }
        foreach (var zone in new[] { "UTC", "America/Bogota", "America/Argentina/Buenos_Aires" })
        foreach (var code in new[] { "ORG_PERSONNEL_BY_POSITION", "ORG_STRUCTURE", "CERT_DEVIATIONS", "ACCESS_BY_PERSON", "ACCESS_BY_TECHNICAL_PLATFORM" })
        {
            var filters = new Dictionary<string, string> { ["limit"] = "1", ["reportTimeZone"] = zone };
            filters["selectedColumns"] = code == "ORG_PERSONNEL_BY_POSITION" ? "alta,baja"
                : code.StartsWith("ACCESS_", StringComparison.Ordinal) ? "ultimo_login,vence"
                : code == "CERT_DEVIATIONS" ? "creado,modificado,vencimiento,detectado,evidencia_fecha"
                : "creado,modificado";
            filters[code == "ORG_STRUCTURE" ? "field_nombre" : code == "CERT_DEVIATIONS" ? "field_desvio" : "persona"] = code == "ORG_STRUCTURE" ? company.Name : code == "CERT_DEVIATIONS" ? "REPORTE-FECHAS-DESVIO" : "REPORTE-FECHAS-PERSONA";
            Guid reportId;
            await using (var db = new SataxisDbContext(options))
            {
                var generated = await new ReportService(db, new ReportTestTimeZone()).GenerateAsync(new(code, "JSON", FiltersJson: System.Text.Json.JsonSerializer.Serialize(filters)));
                Assert.Equal("Completed", generated.Status);
                reportId = generated.Id;
            }
            await using var verify = new SataxisDbContext(options);
            var saved = await verify.ReportRuns.AsNoTracking().SingleAsync(x => x.PublicId == reportId);
            using var document = System.Text.Json.JsonDocument.Parse(saved.Content);
            using var savedFilters = System.Text.Json.JsonDocument.Parse(saved.FiltersJson);
            Assert.Equal(zone, savedFilters.RootElement.GetProperty("reportTimeZone").GetString());
            Assert.Equal(zone, document.RootElement.GetProperty("timeZone").GetString());
            var timeZone = TimeZoneInfo.FindSystemTimeZoneById(zone);
            string Formatted(DateTimeOffset value) => TimeZoneInfo.ConvertTime(value, timeZone).ToString("yyyy-MM-dd HH:mm:ss zzz");
            var expectedColumn = code == "ORG_PERSONNEL_BY_POSITION" ? "alta"
                : code.StartsWith("ACCESS_", StringComparison.Ordinal) ? "ultimo_login" : "creado";
            var expectedDate = code == "ORG_PERSONNEL_BY_POSITION" ? "2026-09-13" : Formatted(instant);
            var rows = document.RootElement.GetProperty("rows").EnumerateArray().ToArray();
            // Generar exporta todas las filas filtradas aunque la consulta use limit=1.
            var row = rows.FirstOrDefault(candidate => candidate.TryGetProperty(expectedColumn, out var value)
                && value.GetString() == expectedDate);
            Assert.Equal(System.Text.Json.JsonValueKind.Object, row.ValueKind);
            if (code == "ORG_PERSONNEL_BY_POSITION")
            {
                Assert.Equal("2026-09-13", row.GetProperty("alta").GetString());
                Assert.Equal("2026-09-14", row.GetProperty("baja").GetString());
            }
            else if (code.StartsWith("ACCESS_", StringComparison.Ordinal))
            {
                Assert.Equal(Formatted(instant), row.GetProperty("ultimo_login").GetString());
                Assert.Equal(Formatted(instant.AddSeconds(2)), row.GetProperty("vence").GetString());
            }
            else
            {
                Assert.Equal(Formatted(instant), row.GetProperty("creado").GetString());
                Assert.Equal(Formatted(instant.AddSeconds(1)), row.GetProperty("modificado").GetString());
                if (code == "CERT_DEVIATIONS")
                {
                    Assert.Equal(Formatted(instant.AddDays(1)), row.GetProperty("vencimiento").GetString());
                    Assert.Equal(Formatted(instant), row.GetProperty("detectado").GetString());
                    Assert.Equal(Formatted(instant), row.GetProperty("evidencia_fecha").GetString());
                }
            }
        }
    }

    private static async Task VerifyReportEndOfDayAsync(DbContextOptions<SataxisDbContext> options)
    {
        var request = System.Text.Json.JsonSerializer.Deserialize<GenerateReportRequest>(
            """{"reportCode":"AUDIT_EVENTS","format":"JSON","dateFrom":"2026-09-13T03:00:00.000Z","dateTo":"2026-09-14T02:59:59.9999999Z"}""",
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!;
        var boundary = DateTimeOffset.Parse("2026-09-14T03:00:00Z");
        Assert.Equal(boundary.AddTicks(-1), request.DateTo);
        await using (var setup = new SataxisDbContext(options))
        {
            setup.AuditLogs.AddRange(
                new AuditLog { Timestamp = boundary.AddSeconds(-30), Message = "PRUEBA_ULTIMO_MINUTO", Action = "Prueba" },
                new AuditLog { Timestamp = boundary.AddTicks(-1), Message = "PRUEBA_ULTIMO_INSTANTE", Action = "Prueba" },
                new AuditLog { Timestamp = boundary, Message = "PRUEBA_DIA_SIGUIENTE", Action = "Prueba" });
            await setup.SaveChangesAsync();
        }
        Guid reportId;
        await using (var db = new SataxisDbContext(options))
        {
            var report = await new ReportService(db, new ReportTestTimeZone()).GenerateAsync(request);
            Assert.Equal("Completed", report.Status);
            reportId = report.Id;
        }
        await using var verify = new SataxisDbContext(options);
        var saved = await verify.ReportRuns.AsNoTracking().SingleAsync(x => x.PublicId == reportId);
        Assert.Equal(boundary.AddTicks(-1), saved.DateTo);
        Assert.Contains("PRUEBA_ULTIMO_MINUTO", saved.Content);
        Assert.Contains("PRUEBA_ULTIMO_INSTANTE", saved.Content);
        Assert.DoesNotContain("PRUEBA_DIA_SIGUIENTE", saved.Content);
    }

    private static async Task VerifyAccountSortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        var instant = DateTimeOffset.Parse("2026-09-13T06:00:37Z");
        var rows = new[]
        {
            new Account { Username = "orden-cuenta-1", NormalizedUsername = "ORDEN-CUENTA-1", LastLoginAt = instant.AddSeconds(1), ExpiresAt = instant.AddSeconds(1) },
            new Account { Username = "orden-cuenta-2", NormalizedUsername = "ORDEN-CUENTA-2" },
            new Account { Username = "orden-cuenta-3", NormalizedUsername = "ORDEN-CUENTA-3", LastLoginAt = instant.ToOffset(TimeSpan.FromHours(-3)), ExpiresAt = instant },
            new Account { Username = "orden-cuenta-4", NormalizedUsername = "ORDEN-CUENTA-4", LastLoginAt = instant, ExpiresAt = instant },
        };
        await using (var setup = new SataxisDbContext(options))
        {
            var platform = new TechnicalPlatform { Code = "ORDEN-CUENTAS", Name = "Plataforma para fechas de Cuentas" };
            var person = new Person { FirstName = "Persona", LastName = "Orden de cuentas", EmployeeNumber = "ORDEN-CUENTAS" };
            setup.TechnicalPlatforms.Add(platform);
            setup.Persons.Add(person);
            await setup.SaveChangesAsync();
            foreach (var row in rows)
            {
                row.TechnicalPlatformId = platform.Id;
                row.CreatedOnPlatformAt = row.LastLoginAt;
                row.UpdatedAt = row.LastLoginAt;
            }
            rows[1].PersonId = person.Id;
            rows[3].PersonId = person.Id;
            setup.Accounts.AddRange(rows);
            rows[0].IsPrivileged = true;
            rows[2].IsPrivileged = true;
            await setup.SaveChangesAsync();
            foreach (var row in rows)
            {
                var createdAt = row.LastLoginAt ?? instant.AddSeconds(2);
                await setup.Accounts.Where(account => account.Id == row.Id)
                    .ExecuteUpdateAsync(update => update.SetProperty(account => account.CreatedAt, createdAt));
            }
        }
        await using var db = new SataxisDbContext(options);
        var service = new CrudService<Account>(db, null!);
        foreach (var direction in new[] { "asc", "desc" })
        {
            var expected = direction == "asc" ? new[] { rows[1], rows[3], rows[0], rows[2] } : new[] { rows[0], rows[2], rows[1], rows[3] };
            foreach (var field in new[] { "isPrivileged", "isOrphan" })
            {
                var first = await service.ListAsync(new(1, 2, "orden-cuenta", field, direction));
                var second = await service.ListAsync(new(2, 2, "orden-cuenta", field, direction));
                Assert.Equal(4, first.Total);
                Assert.Equal(expected.Select(x => x.PublicId), first.Items.Concat(second.Items).Select(x => x.PublicId));
            }
        }
        foreach (var field in new[] { "lastLoginAt", "expiresAt", "createdOnPlatformAt", "createdAt", "updatedAt" })
        foreach (var direction in new[] { "asc", "desc" })
        {
            var first = await service.ListAsync(new(1, 2, "orden-cuenta", field, direction));
            var second = await service.ListAsync(new(2, 2, "orden-cuenta", field, direction));
            var expected = direction == "asc" ? new[] { rows[2], rows[3], rows[0], rows[1] } : new[] { rows[0], rows[2], rows[3], rows[1] };
            if (field == "createdAt" && direction == "desc") expected = new[] { rows[1], rows[0], rows[2], rows[3] };
            Assert.Equal(4, first.Total);
            Assert.Equal(expected.Select(x => x.PublicId), first.Items.Concat(second.Items).Select(x => x.PublicId));
        }
    }

    private static async Task VerifySoDRuleDateSortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        var instant = DateTimeOffset.Parse("2026-09-13T06:00:37Z");
        DateTimeOffset?[] dates = { instant.AddSeconds(1), null, instant.ToOffset(TimeSpan.FromHours(-5)), instant };
        var rows = dates.Select((date, index) => new SoDRule
        {
            Code = $"ORDSODFECHA-{index}", Name = $"ORDSODFECHA-{index}", Status = "Active",
            ValidFrom = date, ValidTo = date, UpdatedAt = date
        }).ToArray();
        await using (var setup = new SataxisDbContext(options))
        {
            setup.SoDRules.AddRange(rows);
            await setup.SaveChangesAsync();
            for (var index = 0; index < rows.Length; index++)
            {
                var id = rows[index].Id;
                var createdAt = dates[index] ?? instant.AddSeconds(2);
                await setup.SoDRules.Where(rule => rule.Id == id)
                    .ExecuteUpdateAsync(update => update.SetProperty(rule => rule.CreatedAt, createdAt));
            }
        }
        await using var db = new SataxisDbContext(options);
        var service = new CrudService<SoDRule>(db, null!);
        foreach (var field in new[] { "validFrom", "validTo", "createdAt", "updatedAt" })
        foreach (var direction in new[] { "asc", "desc" })
        {
            var first = await service.ListAsync(new(1, 2, "ORDSODFECHA-", field, direction));
            var second = await service.ListAsync(new(2, 2, "ORDSODFECHA-", field, direction));
            var expected = direction == "asc" ? new[] { 2, 3, 0, 1 } : field == "createdAt" ? new[] { 1, 0, 2, 3 } : new[] { 0, 2, 3, 1 };
            Assert.Equal(4, first.Total);
            Assert.Equal(expected.Select(index => rows[index].PublicId), first.Items.Concat(second.Items).Select(row => row.PublicId));
        }
    }

    private static async Task VerifyCatalogLevelAlphabeticalSortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        var levels = new[] { "Low", "Critical", "Medium", "High", "high", "None", "A desconocido", "", " alta " };
        var platforms = levels.Select((level, index) => new TechnicalPlatform { Code = $"ORDNIVEL-{index}", Name = $"ORDNIVEL-{index}", Criticality = level }).ToArray();
        var applications = levels.Select((level, index) => new BusinessApplication { Code = $"ORDNIVEL-{index}", Name = $"ORDNIVEL-{index}", Criticality = level }).ToArray();
        var rules = levels.Select((level, index) => new SoDRule { Code = $"ORDNIVEL-{index}", Name = $"ORDNIVEL-{index}", Severity = level }).ToArray();
        await using (var setup = new SataxisDbContext(options))
        {
            setup.TechnicalPlatforms.AddRange(platforms);
            setup.BusinessApplications.AddRange(applications);
            setup.SoDRules.AddRange(rules);
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var platformService = new CrudService<TechnicalPlatform>(db, null!);
        var ruleService = new CrudService<SoDRule>(db, null!);
        var applicationService = new BusinessApplicationManagementService(db, null!);
        foreach (var direction in new[] { "asc", "desc" })
        {
            var platformIds = new List<Guid>(); var applicationIds = new List<Guid>(); var ruleIds = new List<Guid>();
            for (var page = 1; page <= 3; page++)
            {
                var platformResult = await platformService.ListAsync(new(page, 3, "ORDNIVEL-", "criticality", direction));
                var applicationResult = await applicationService.ListAsync(new(page, 3, "ORDNIVEL-", "criticality", direction));
                var ruleResult = await ruleService.ListAsync(new(page, 3, "ORDNIVEL-", "severity", direction));
                Assert.Equal(9, platformResult.Total); Assert.Equal(9, applicationResult.Total); Assert.Equal(9, ruleResult.Total);
                platformIds.AddRange(platformResult.Items.Select(x => x.PublicId));
                applicationIds.AddRange(applicationResult.Items.Select(x => x.PublicId));
                ruleIds.AddRange(ruleResult.Items.Select(x => x.PublicId));
            }
            var expected = direction == "asc" ? new[] { 3, 4, 8, 0, 1, 2, 5, 6, 7 } : new[] { 5, 2, 1, 0, 3, 4, 8, 6, 7 };
            Assert.Equal(expected.Select(index => platforms[index].PublicId), platformIds);
            Assert.Equal(expected.Select(index => applications[index].PublicId), applicationIds);
            Assert.Equal(expected.Select(index => rules[index].PublicId), ruleIds);
        }
    }

    private static async Task VerifyCompanyOrganizationCatalogSortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        var companies = new[]
        {
            new Company { Code = "ORDCAT-Z", Name = "Zeta" }, new Company { Code = "ORDCAT-A", Name = "Alfa" },
            new Company { Code = "ORDCAT-A2", Name = "Alfa" }, new Company { Code = "ORDCAT-VACIA", Name = "" },
        };
        await using (var setup = new SataxisDbContext(options))
        { setup.Companies.AddRange(companies); await setup.SaveChangesAsync(); }
        var names = new[] { "Ventas", "Compras", "Ventas", "Ventas", "Ventas", "", "Ventas" };
        var codes = new[] { "3", "C", "20", "10", "4", "ZZ", "2" };
        var companyIndexes = new[] { 0, 1, 2, 0, 1, 3, 0 };
        var centers = names.Select((name, i) => new CostCenter { Code = $"ORDCAT-{codes[i]}", Name = name,
            CompanyId = companies[companyIndexes[i]].Id, Status = i % 2 == 0 ? "Inactive" : "Active" }).ToArray();
        var types = centers.Select((x, i) => new OrganizationUnitType { Code = x.Code, Name = x.Name, CompanyId = i == 3 ? null : x.CompanyId, Status = x.Status }).ToArray();
        var processes = centers.Select((x, i) => new BusinessProcess { Code = x.Code, Name = x.Name, CompanyId = i == 3 ? null : x.CompanyId, Status = x.Status }).ToArray();
        await using (var setup = new SataxisDbContext(options))
        {
            setup.CostCenters.AddRange(centers); setup.OrganizationUnitTypes.AddRange(types); setup.BusinessProcesses.AddRange(processes);
            await setup.SaveChangesAsync();
            var states = new[] { "Paused", "Scheduled", "Queued", "Retry", "Running" };
            for (var i = 0; i < states.Length; i++)
            {
                setup.ExecutionQueueItems.AddRange(
                    new ExecutionQueueItem { EntityType = "CostCenter", EntityId = centers[i + 2].Id, OperationType = "Delete", Status = states[i] },
                    new ExecutionQueueItem { EntityType = "OrganizationUnitType", EntityId = types[i + 2].Id, OperationType = "Delete", Status = states[i] },
                    new ExecutionQueueItem { EntityType = "BusinessProcess", EntityId = processes[i + 2].Id, OperationType = "Delete", Status = states[i] });
            }
            setup.CostCenters.Add(new CostCenter { Code = "ORDCAT-BAJA", CompanyId = companies[0].Id, Name = "Anterior", IsDeleted = true });
            setup.OrganizationUnitTypes.Add(new OrganizationUnitType { Code = "ORDCAT-BAJA", Name = "Anterior", IsDeleted = true });
            setup.BusinessProcesses.Add(new BusinessProcess { Code = "ORDCAT-BAJA", Name = "Anterior", IsDeleted = true });
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var centerService = new CrudService<CostCenter>(db, null!);
        var typeService = new CrudService<OrganizationUnitType>(db, null!);
        var processService = new BusinessProcessCatalogService(db);
        var filters = new Dictionary<string, string> { ["isDeleted"] = "false" };
        foreach (var field in new[] { "name", "companyId", "status" })
        foreach (var direction in new[] { "asc", "desc" })
        {
            var centerIds = new List<Guid>(); var typeIds = new List<Guid>(); var processIds = new List<Guid>();
            for (var page = 1; page <= 3; page++)
            {
                var request = new PagedRequest(page, 3, "ORDCAT-", field, direction, filters);
                var centerResult = await centerService.ListAsync(request);
                var typeResult = await typeService.ListAsync(request);
                var processResult = await processService.ListAsync(request);
                Assert.Equal(7, centerResult.Total); Assert.Equal(7, typeResult.Total); Assert.Equal(7, processResult.Total);
                centerIds.AddRange(centerResult.Items.Select(x => x.PublicId));
                typeIds.AddRange(typeResult.Items.Select(x => x.PublicId));
                processIds.AddRange(processResult.Items.Select(x => x.PublicId));
            }
            var expected = field switch
            {
                "name" => direction == "asc" ? new[] { 1, 3, 6, 2, 0, 4, 5 } : new[] { 4, 0, 2, 6, 3, 1, 5 },
                "companyId" => direction == "asc" ? new[] { 1, 2, 4, 0, 3, 6, 5 } : new[] { 0, 3, 6, 1, 2, 4, 5 },
                _ => direction == "asc" ? new[] { 1, 2, 3, 4, 5, 6, 0 } : new[] { 0, 2, 3, 4, 5, 6, 1 },
            };
            Assert.Equal(expected.Select(i => centers[i].PublicId), centerIds);
            if (field == "companyId") expected = direction == "asc" ? new[] { 1, 2, 4, 0, 6, 3, 5 } : new[] { 0, 6, 1, 2, 4, 3, 5 };
            Assert.Equal(expected.Select(i => types[i].PublicId), typeIds);
            Assert.Equal(expected.Select(i => processes[i].PublicId), processIds);
        }
        filters["status"] = "Active";
        var activeTypes = await typeService.ListAsync(new(1, 2, "ORDCAT-", "status", "asc", filters));
        Assert.Equal(3, activeTypes.Total);
        Assert.Equal(new[] { types[1].PublicId, types[3].PublicId }, activeTypes.Items.Select(x => x.PublicId));
        var activeProcesses = await processService.ListAsync(new(1, 2, "ORDCAT-", "status", "asc", filters));
        Assert.Equal(3, activeProcesses.Total);
        Assert.Equal(new[] { processes[1].PublicId, processes[3].PublicId }, activeProcesses.Items.Select(x => x.PublicId));
        filters["status"] = "inactive";
        var inactiveTypes = await typeService.ListAsync(new(1, 20, "ORDCAT-", "status", "asc", filters));
        Assert.Equal(4, inactiveTypes.Total);
        Assert.All(inactiveTypes.Items, item => Assert.Equal("Inactive", item.Status));
        filters["status"] = "Act";
        Assert.Empty((await typeService.ListAsync(new(1, 20, "ORDCAT-", Filters: filters))).Items);
    }

    private static async Task VerifyOrganizationCatalogReferenceCoverageAsync(DbContextOptions<SataxisDbContext> options)
    {
        var people = Enumerable.Range(1, 1001).Select(i => new Person
        {
            EmployeeNumber = $"ORDUNIT-{i:D4}", FirstName = "Persona", LastName = $"ZZZ{i:D4}"
        }).ToArray();
        var type = new OrganizationUnitType { Code = "ORDUNIT", Name = "Unidad de prueba", Status = "Active" };
        var unit = new OrganizationUnit { Code = "ORDUNIT", Name = "Unidad con responsable final", Status = "Active" };
        await using (var setup = new SataxisDbContext(options))
        {
            setup.Persons.AddRange(people);
            setup.OrganizationUnitTypes.Add(type);
            await setup.SaveChangesAsync();
            unit.OrganizationUnitTypeId = type.Id;
            unit.ResponsiblePersonId = people[^1].Id;
            setup.OrganizationUnits.Add(unit);
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var service = new OrganizationTreeAdministrationService(db, null!, null!);
        var page = await service.GetTableAsync(new(PageSize:100));
        var catalogPerson = Assert.Single(page.Persons);
        Assert.Equal(people[^1].PublicId,catalogPerson.Id);
        Assert.Equal("Persona ZZZ1001 · ORDUNIT-1001",catalogPerson.Label);
        var catalogUnit = Assert.Single(page.Items,item => item.Id == unit.PublicId);
        Assert.Equal(people[^1].PublicId,catalogUnit.ResponsiblePersonId);
    }

    private static async Task VerifyTechnicalCatalogIdentityAndStateSortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        var people = new[]
        {
            new Person { FirstName = "Ana", LastName = "López", EmployeeNumber = "ORDTEC-20" },
            new Person { FirstName = "Ana", LastName = "López", EmployeeNumber = "ORDTEC-3" },
            new Person { FirstName = "Beatriz", LastName = "Díaz", EmployeeNumber = "ORDTEC-1" },
            new Person { FirstName = "", LastName = "", EmployeeNumber = "ORDTEC-11" },
        };
        var technicalPeople = people.Select(x => new Person { FirstName = x.FirstName, LastName = x.LastName,
            EmployeeNumber = x.EmployeeNumber.Replace("ORDTEC-", "ORDTEC-T-") }).ToArray();
        var securityPeople = people.Select(x => new Person { FirstName = x.FirstName, LastName = x.LastName,
            EmployeeNumber = x.EmployeeNumber.Replace("ORDTEC-", "ORDTEC-S-") }).ToArray();
        var platforms = Enumerable.Range(0, 6).Select(i => new TechnicalPlatform
        {
            Name = i is 0 or 1 ? "Linux" : i == 5 ? "" : "Zeta",
            Code = $"ORDTEC-{(i == 0 ? "3" : i == 1 ? "20" : (i + 10).ToString())}",
            Status = i % 2 == 0 ? "Inactive" : "Active",
        }).ToArray();
        await using (var setup = new SataxisDbContext(options))
        {
            setup.Persons.AddRange(people.Concat(technicalPeople).Concat(securityPeople));
            await setup.SaveChangesAsync();
            platforms[0].FunctionalOwnerPersonId = people[2].Id;
            platforms[1].FunctionalOwnerPersonId = people[1].Id;
            platforms[3].FunctionalOwnerPersonId = platforms[4].FunctionalOwnerPersonId = people[0].Id;
            platforms[5].FunctionalOwnerPersonId = people[3].Id;
            for (var index = 0; index < platforms.Length; index++)
            {
                platforms[index].TechnicalOwnerPersonId = index == 2 ? null : technicalPeople[(index + 1) % technicalPeople.Length].Id;
                platforms[index].SecurityOwnerPersonId = index == 4 ? null : securityPeople[(index + 2) % securityPeople.Length].Id;
                platforms[index].Type = new[] { "Directory", "Database", "Legacy", "CoreBanking", "Application", "Infrastructure" }[index];
            }
            setup.TechnicalPlatforms.AddRange(platforms);
            await setup.SaveChangesAsync();
        }
        var rules = Enumerable.Range(0, 5).Select(i => new SoDRule
        {
            Code = $"ORDTEC-REGLA-{i}", Name = "Regla de orden",
            TechnicalPlatformId = i == 1 ? null : i == 2 ? platforms[1].Id : i == 4 ? platforms[5].Id : platforms[0].Id,
            Status = i == 4 ? "" : i % 2 == 0 ? "Inactive" : "Active",
        }).ToArray();
        await using (var setup = new SataxisDbContext(options))
        {
            setup.SoDRules.AddRange(rules);
            await setup.SaveChangesAsync();
            foreach (var index in new[] { 1, 2, 3 })
                setup.ExecutionQueueItems.Add(new ExecutionQueueItem { EntityType = "TechnicalPlatform", EntityId = platforms[index].Id,
                    JobType = ExecutionQueueTypes.TechnicalCatalogLifecycle,
                    OperationType = "Delete", Status = index == 1 ? "Paused" : index == 2 ? "Scheduled" : "Running" });
            setup.ExecutionQueueItems.AddRange(
                new ExecutionQueueItem { EntityType = "TechnicalPlatform", EntityId = platforms[0].Id, JobType = ExecutionQueueTypes.TechnicalCatalogLifecycle, OperationType = "Delete", Status = "Completed" },
                new ExecutionQueueItem { EntityType = "TechnicalPlatform", EntityId = platforms[4].Id, JobType = ExecutionQueueTypes.TechnicalCatalogLifecycle, OperationType = "Update", Status = "Queued" },
                new ExecutionQueueItem { EntityType = "TechnicalPlatform", EntityId = platforms[5].Id, JobType = ExecutionQueueTypes.TechnicalCatalogLifecycle, OperationType = "Delete", Status = "Queued", IsDeleted = true },
                new ExecutionQueueItem { EntityType = "SoDRule", EntityId = rules[2].Id, JobType = ExecutionQueueTypes.OperationalCatalogLifecycle, OperationType = "Delete", Status = "Retry" },
                new ExecutionQueueItem { EntityType = "SoDRule", EntityId = rules[3].Id, JobType = ExecutionQueueTypes.OperationalCatalogLifecycle, OperationType = "Delete", Status = "Queued" });
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var platformService = new CrudService<TechnicalPlatform>(db, null!);
        var ruleService = new CrudService<SoDRule>(db, null!);
        var boundary = new AccessCatalogPublicBoundaryService(db);
        foreach (var direction in new[] { "asc", "desc" })
        {
            foreach (var field in new[] { "functionalOwnerPersonId", "technicalOwnerPersonId", "securityOwnerPersonId", "status", "type", "governance" })
            {
                var ids = new List<Guid>();
                for (var page = 1; page <= 3; page++)
                {
                    var result = await platformService.ListAsync(new(page, 2, "ORDTEC-", field, direction));
                    Assert.Equal(6, result.Total);
                    ids.AddRange(result.Items.Select(x => x.PublicId));
                    foreach (var row in await boundary.ToResponsesAsync(result.Items))
                    {
                        var index = Array.FindIndex(platforms, x => x.PublicId == row.Id);
                        Assert.Equal(index is >= 1 and <= 3, row.DeletionPending);
                        if (index is 3 or 4) { Assert.Equal("Ana López", row.FunctionalOwnerName); Assert.Equal("ORDTEC-20", row.FunctionalOwnerEmployeeNumber); }
                        var technical = technicalPeople.FirstOrDefault(x => x.Id == platforms[index].TechnicalOwnerPersonId);
                        var security = securityPeople.FirstOrDefault(x => x.Id == platforms[index].SecurityOwnerPersonId);
                        Assert.Equal(technical?.PublicId, row.TechnicalOwnerPersonId);
                        Assert.Equal(technical is null ? null : (technical.FirstName + " " + technical.LastName).Trim(), row.TechnicalOwnerName);
                        Assert.Equal(technical?.EmployeeNumber, row.TechnicalOwnerEmployeeNumber);
                        Assert.Equal(security?.PublicId, row.SecurityOwnerPersonId);
                        Assert.Equal(security is null ? null : (security.FirstName + " " + security.LastName).Trim(), row.SecurityOwnerName);
                        Assert.Equal(security?.EmployeeNumber, row.SecurityOwnerEmployeeNumber);
                    }
                }
                var expected = field switch
                {
                    "status" => direction == "asc" ? new[] { 1, 3, 5, 0, 2, 4 } : new[] { 0, 2, 4, 1, 3, 5 },
                    "type" => direction == "asc" ? new[] { 4, 1, 3, 0, 5, 2 } : new[] { 2, 5, 0, 3, 1, 4 },
                    "technicalOwnerPersonId" => direction == "asc" ? new[] { 3, 0, 4, 1, 5, 2 } : new[] { 1, 5, 0, 4, 3, 2 },
                    "securityOwnerPersonId" => direction == "asc" ? new[] { 2, 3, 0, 1, 5, 4 } : new[] { 0, 3, 2, 1, 5, 4 },
                    "governance" => direction == "asc" ? new[] { 4, 3, 1, 2, 5, 0 } : new[] { 2, 1, 3, 4, 5, 0 },
                    _ => direction == "asc" ? new[] { 3, 4, 1, 0, 5, 2 } : new[] { 0, 1, 3, 4, 5, 2 },
                };
                Assert.True(expected.Select(i => platforms[i].PublicId).SequenceEqual(ids),
                    $"Orden {field} {direction}. Esperado: {string.Join(',', expected)}. Obtenido: {string.Join(',', ids.Select(id => Array.FindIndex(platforms, x => x.PublicId == id)))}. Ids: {string.Join(',', platforms.Select(x => x.Id))}");
            }
            foreach (var field in new[] { "technicalPlatform", "status" })
            {
                var ids = new List<Guid>();
                for (var page = 1; page <= 3; page++)
                {
                    var result = await ruleService.ListAsync(new(page, 2, "ORDTEC-REGLA-", field, direction));
                    Assert.Equal(5, result.Total);
                    ids.AddRange(result.Items.Select(x => x.PublicId));
                    foreach (var row in await boundary.ToResponsesAsync(result.Items))
                    {
                        var index = Array.FindIndex(rules, x => x.PublicId == row.Id);
                        Assert.Equal(index is 2 or 3, row.DeletionPending);
                        if (index == 2) { Assert.Equal("Linux", row.TechnicalPlatformName); Assert.Equal("ORDTEC-20", row.TechnicalPlatformCode); }
                    }
                }
                var expected = field == "status"
                    ? direction == "asc" ? new[] { 1, 2, 3, 0, 4 } : new[] { 0, 2, 3, 1, 4 }
                    : direction == "asc" ? new[] { 2, 0, 3, 1, 4 } : new[] { 1, 0, 3, 2, 4 };
                Assert.Equal(expected.Select(i => rules[i].PublicId), ids);
            }
        }
    }

    private static async Task VerifyPositionAndLaborRoleSortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        var levels = new[] { "Low", "Critical", "Medium", "High", "high", "None", "Otro", "", " alta ", "0", "1", "2", "3", "4" };
        var positions = levels.Select((level, index) => new Position
        {
            Code = $"ORDFORMAL-{index}", Name = index == 1 ? "Compras" : index == 7 ? "" : "Ventas",
            Criticality = level, Status = index % 2 == 0 ? "Active" : "Inactive",
        }).ToArray();
        var roles = positions.Select(x => new LaborRole { Code = x.Code, Name = x.Name, Criticality = x.Criticality, Status = x.Status }).ToArray();
        await using (var setup = new SataxisDbContext(options))
        {
            setup.Positions.AddRange(positions);
            setup.LaborRoles.AddRange(roles);
            await setup.SaveChangesAsync();
            var pendingStates = new[] { "Paused", "Scheduled", "Queued", "Retry", "Running" };
            for (var i = 0; i < pendingStates.Length; i++)
                setup.ExecutionQueueItems.Add(new ExecutionQueueItem { EntityType = "Position", EntityId = positions[i + 1].Id,
                    OperationType = "Delete", Status = pendingStates[i] });
            setup.ExecutionQueueItems.AddRange(
                new ExecutionQueueItem { EntityType = "Position", EntityId = positions[6].Id, OperationType = "Delete", Status = "Completed" },
                new ExecutionQueueItem { EntityType = "Position", EntityId = positions[8].Id, OperationType = "Update", Status = "Queued" },
                new ExecutionQueueItem { EntityType = "Otra entidad", EntityId = positions[9].Id, OperationType = "Delete", Status = "Queued" },
                new ExecutionQueueItem { EntityType = "Position", EntityId = positions[10].Id, OperationType = "Delete", Status = "Queued", IsDeleted = true });
            setup.Positions.Add(new Position { Code = "ORDFORMAL-ELIMINADA", Name = "Anterior", IsDeleted = true });
            setup.LaborRoles.Add(new LaborRole { Code = "ORDFORMAL-ELIMINADO", Name = "Anterior", IsDeleted = true });
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var positionService = new CrudService<Position>(db, null!);
        var roleService = new CrudService<LaborRole>(db, null!);
        var boundary = new RelationshipPublicBoundaryService(db);
        foreach (var field in new[] { "name", "criticality", "status", "deletionPending" })
        foreach (var direction in new[] { "asc", "desc" })
        {
            var positionIds = new List<Guid>(); var roleIds = new List<Guid>();
            for (var page = 1; page <= 5; page++)
            {
                var filters = new Dictionary<string, string> { ["isDeleted"] = "false" };
                var result = await positionService.ListAsync(new(page, 3, "ORDFORMAL-", field, direction, filters));
                Assert.Equal(14, result.Total);
                positionIds.AddRange(result.Items.Select(x => x.PublicId));
                foreach (var item in await boundary.ToResponsesAsync(result.Items))
                    Assert.Equal(Array.FindIndex(positions, x => x.PublicId == item.Id) is >= 1 and <= 5, item.DeletionPending);
                if (field == "deletionPending") continue;
                var roleResult = await roleService.ListAsync(new(page, 3, "ORDFORMAL-", field, direction, filters));
                Assert.Equal(14, roleResult.Total);
                roleIds.AddRange(roleResult.Items.Select(x => x.PublicId));
            }
            var expected = field switch
            {
                "name" => direction == "asc" ? new[] { 1, 0, 10, 11, 12, 13, 2, 3, 4, 5, 6, 8, 9, 7 }
                    : new[] { 9, 8, 6, 5, 4, 3, 2, 13, 12, 11, 10, 0, 1, 7 },
                "criticality" => direction == "asc" ? new[] { 3, 4, 8, 12, 0, 10, 1, 13, 2, 6, 11, 5, 9, 7 }
                    : new[] { 5, 9, 2, 6, 11, 1, 13, 0, 10, 3, 4, 8, 12, 7 },
                "status" => direction == "asc" ? new[] { 0, 2, 4, 6, 8, 10, 12, 1, 3, 5, 7, 9, 11, 13 }
                    : new[] { 1, 3, 5, 7, 9, 11, 13, 0, 2, 4, 6, 8, 10, 12 },
                _ => direction == "asc" ? new[] { 1, 2, 3, 4, 5, 0, 6, 7, 8, 9, 10, 11, 12, 13 }
                    : new[] { 0, 6, 7, 8, 9, 10, 11, 12, 13, 1, 2, 3, 4, 5 },
            };
            Assert.Equal(expected.Select(index => positions[index].PublicId), positionIds);
            if (field != "deletionPending") Assert.Equal(expected.Select(index => roles[index].PublicId), roleIds);
        }
    }

    private static async Task VerifyAccountLabelSortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        var types = new[] { "Named", "Technical", "Service", "Privileged", "Shared", "Named", "", "Zeta" };
        var states = new[] { "Inactive", "Disabled", "Blocked", "Active", "Active", "", "Zeta", " " };
        var rows = types.Select((type, index) => new Account
        {
            Username = $"orden-etiqueta-{index}", NormalizedUsername = $"ORDEN-ETIQUETA-{index}",
            Notes = "ORDEN-ETIQUETAS-CUENTAS", AccountType = type, Status = states[index]
        }).ToArray();
        await using (var setup = new SataxisDbContext(options))
        {
            var platform = new TechnicalPlatform { Name = "Orden etiquetas", Code = "ORD-ETIQ" };
            setup.TechnicalPlatforms.Add(platform);
            await setup.SaveChangesAsync();
            foreach (var account in rows) account.TechnicalPlatformId = platform.Id;
            setup.Accounts.AddRange(rows);
            setup.Accounts.Add(new Account { TechnicalPlatformId = platform.Id, Username = "eliminada-etiqueta",
                NormalizedUsername = "ELIMINADA-ETIQUETA", Notes = "ORDEN-ETIQUETAS-CUENTAS", IsDeleted = true });
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var service = new CrudService<Account>(db, null!);
        foreach (var field in new[] { "accountType", "status" })
        foreach (var direction in new[] { "asc", "desc" })
        {
            var actual = new List<Guid>();
            for (var page = 1; page <= 4; page++)
            {
                var result = await service.ListAsync(new(page, 2, "ORDEN-ETIQUETAS-CUENTAS", field, direction));
                Assert.Equal(8, result.Total);
                actual.AddRange(result.Items.Select(x => x.PublicId));
            }
            var expected = (field, direction) switch
            {
                ("accountType", "asc") => new[] { 4, 0, 5, 3, 2, 1, 7, 6 },
                ("accountType", "desc") => new[] { 7, 1, 2, 3, 0, 5, 4, 6 },
                ("status", "asc") => new[] { 3, 4, 2, 1, 0, 6, 5, 7 },
                _ => new[] { 6, 0, 1, 2, 3, 4, 5, 7 }
            };
            Assert.Equal(expected.Select(index => rows[index].PublicId), actual);
        }
    }

    private static async Task VerifyAccountIdentitySortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        var platforms = new[]
        {
            new TechnicalPlatform { Name = "Windows AD", Code = "ORDID-AD" },
            new TechnicalPlatform { Name = "Linux", Code = "ORDID-LNX-02" },
            new TechnicalPlatform { Name = "Linux", Code = "ORDID-LNX-01" },
            new TechnicalPlatform { Name = "", Code = "" }
        };
        var people = new[]
        {
            new Person { FirstName = "Beatriz", LastName = "Díaz", EmployeeNumber = "ORDID-1" },
            new Person { FirstName = "Ana", LastName = "López", EmployeeNumber = "ORDID-3" },
            new Person { FirstName = "Ana", LastName = "López", EmployeeNumber = "ORDID-20" },
            new Person { FirstName = "", LastName = "", EmployeeNumber = "ORDID-SINNOMBRE" }
        };
        var rows = new[]
        {
            new Account { Username = "b", Domain = "NOVA" },
            new Account { Username = "a", Domain = "NOVA" },
            new Account { Username = "a", Domain = "CLIENTE" },
            new Account { Username = "a", Domain = "CLIENTE" },
            new Account { Username = "a", Domain = null },
            new Account { Username = "", Domain = null },
            new Account { Username = "c", Domain = "" },
            new Account { Username = "a", Domain = "" }
        };
        var platformIndexes = new[] { 0, 1, 2, 0, 2, 3, 2, 1 };
        var personIndexes = new[] { 0, 1, 2, 2, 0, -1, 3, -1 };
        await using (var setup = new SataxisDbContext(options))
        {
            setup.TechnicalPlatforms.AddRange(platforms);
            setup.Persons.AddRange(people);
            await setup.SaveChangesAsync();
            for (var i = 0; i < rows.Length; i++)
            {
                rows[i].TechnicalPlatformId = platforms[platformIndexes[i]].Id;
                rows[i].PersonId = personIndexes[i] < 0 ? null : people[personIndexes[i]].Id;
                rows[i].Notes = "ORDEN-IDENTIDADES-CUENTAS";
                rows[i].Status = "Active";
                rows[i].NormalizeUsername();
            }
            setup.Accounts.AddRange(rows);
            setup.Accounts.AddRange(
                new Account { TechnicalPlatformId = platforms[0].Id, Username = "excluida", NormalizedUsername = "EXCLUIDA", Notes = "ORDEN-IDENTIDADES-CUENTAS", Status = "Inactive" },
                new Account { TechnicalPlatformId = platforms[0].Id, Username = "eliminada", NormalizedUsername = "ELIMINADA", Notes = "ORDEN-IDENTIDADES-CUENTAS", Status = "Active", IsDeleted = true });
            await setup.SaveChangesAsync();
            // Las referencias históricas deben resolver la misma identidad sin reactivar entidades.
            platforms[0].IsDeleted = true;
            people[0].IsDeleted = true;
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var service = new CrudService<Account>(db, null!);
        var boundary = new AccessCatalogPublicBoundaryService(db);
        var filters = new Dictionary<string, string> { ["status"] = "Active" };
        var expectedPersonAccounts = rows.Where((_, index) => personIndexes[index] is 1 or 2)
            .Select(account => account.PublicId).OrderBy(id => id).ToArray();
        foreach (var personSearch in new[] { "Ana", "López", "Ana López", "López Ana" })
        {
            var matching = await service.ListAsync(new(1, 100, personSearch, "username", "asc", filters));
            Assert.Equal(expectedPersonAccounts, matching.Items.Select(account => account.PublicId).OrderBy(id => id));
        }
        foreach (var field in new[] { "username", "technicalPlatform", "person", "personEmployeeNumber" })
        foreach (var direction in new[] { "asc", "desc" })
        {
            var actual = new List<Guid>();
            for (var page = 1; page <= 4; page++)
            {
                var result = await service.ListAsync(new(page, 2, "ORDEN-IDENTIDADES-CUENTAS", field, direction, filters));
                Assert.Equal(8, result.Total);
                var responses = await boundary.ToResponsesAsync(result.Items.ToArray());
                actual.AddRange(responses.Select(x => x.Id));
                foreach (var response in responses)
                {
                    var i = Array.FindIndex(rows, x => x.PublicId == response.Id);
                    Assert.Equal(platforms[platformIndexes[i]].Name, response.TechnicalPlatformName);
                    Assert.Equal(platforms[platformIndexes[i]].Code, response.TechnicalPlatformCode);
                    Assert.Equal(personIndexes[i] < 0 ? null : $"{people[personIndexes[i]].LastName} {people[personIndexes[i]].FirstName}".Trim(), response.PersonName);
                    Assert.Equal(personIndexes[i] < 0 ? null : people[personIndexes[i]].EmployeeNumber, response.PersonEmployeeNumber);
                    Assert.Equal(personIndexes[i] < 0 ? (Guid?)null : people[personIndexes[i]].PublicId, response.PersonId);
                }
            }
            var expected = (field, direction) switch
            {
                ("username", "asc") => new[] { 2, 3, 1, 4, 7, 0, 6, 5 },
                ("username", "desc") => new[] { 6, 0, 1, 2, 3, 4, 7, 5 },
                ("technicalPlatform", "asc") => new[] { 2, 4, 6, 1, 7, 0, 3, 5 },
                ("technicalPlatform", "desc") => new[] { 0, 3, 1, 7, 2, 4, 6, 5 },
                ("person", "asc") => new[] { 0, 4, 2, 3, 1, 6, 5, 7 },
                ("personEmployeeNumber", "asc") => new[] { 0, 4, 2, 3, 1, 6, 5, 7 },
                ("personEmployeeNumber", "desc") => new[] { 6, 1, 2, 3, 0, 4, 5, 7 },
                _ => field == "person" ? new[] { 1, 2, 3, 0, 4, 6, 5, 7 } : new[] { 0, 4, 1, 2, 3, 6, 5, 7 }
            };
            Assert.Equal(expected.Select(i => rows[i].PublicId), actual);
        }
        var detail = await boundary.ToResponseAsync((await service.GetByPublicIdAsync(rows[0].PublicId))!);
        Assert.Equal("Windows AD", detail.TechnicalPlatformName);
        Assert.Equal("Díaz Beatriz", detail.PersonName);
        var inactive = await service.ListAsync(new(1, 2, "ORDEN-IDENTIDADES-CUENTAS", "person", "asc",
            new Dictionary<string, string> { ["status"] = "inactive" }));
        Assert.Equal(1, inactive.Total);
        Assert.Equal("excluida", Assert.Single(inactive.Items).Username);
        Assert.Empty(await boundary.ToResponsesAsync(Array.Empty<Account>()));
        Assert.True(await db.Persons.IgnoreQueryFilters().Where(x => x.Id == people[0].Id).Select(x => x.IsDeleted).SingleAsync());
    }

    private static async Task VerifyQueueLabelSortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        var rows = new[] { "reports", "", "iam-access", "certification", "iam-access" }
            .Select(queue => new ExecutionQueueItem { QueueName = queue, JobType = "OrdenColaVisible", Status = "Completed" }).ToArray();
        await using (var setup = new SataxisDbContext(options))
        {
            setup.ExecutionQueueItems.AddRange(rows);
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var service = new ExecutionQueueService(db);
        foreach (var direction in new[] { "asc", "desc" })
        {
            var first = await service.ListAsync(new(1, 3, SortBy: "queueName", SortDir: direction), jobType: "OrdenColaVisible");
            var second = await service.ListAsync(new(2, 3, SortBy: "queueName", SortDir: direction), jobType: "OrdenColaVisible");
            var expected = direction == "asc" ? new[] { rows[2], rows[4], rows[3], rows[0], rows[1] }
                : new[] { rows[0], rows[3], rows[2], rows[4], rows[1] };
            Assert.Equal(5, first.Total);
            Assert.Equal(expected.Select(x => x.Id), first.Items.Concat(second.Items).Select(x => x.Id));
        }
    }

    private static async Task VerifyQueueListTechnicalJsonProjectionAsync(DbContextOptions<SataxisDbContext> options)
    {
        var model = new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.LaborRoleModelApplication,
            CorrelationId = "QUEUE-PROJECTION",
            Status = ExecutionQueueStatuses.Completed,
            PayloadJson = "{\"privatePayload\":\"model\"}",
            ResultJson = "{\"privateResult\":\"model\"}"
        };
        var remediation = new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.AccessRemediationExecution,
            CorrelationId = "QUEUE-PROJECTION",
            EntityType = nameof(AccessRemediationTask),
            EntityId = 42,
            Status = ExecutionQueueStatuses.Failed,
            Attempts = 1,
            PayloadJson = "{\"privatePayload\":\"remediation\"}",
            ResultJson = "{\"externalMutationStarted\":false,\"status\":\"Failed\",\"errorMessage\":\"Sin cambio externo\",\"privateResult\":\"remediation\"}"
        };
        var historical = new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.GrantPermission,
            CorrelationId = "QUEUE-PROJECTION",
            Status = ExecutionQueueStatuses.Failed,
            PayloadJson = "{\"accessRemediationTaskId\":99,\"privatePayload\":\"historical\"}",
            ResultJson = "{\"externalMutationStarted\":false}"
        };
        await using (var setup = new SataxisDbContext(options))
        {
            setup.ExecutionQueueItems.AddRange(model, remediation, historical);
            await setup.SaveChangesAsync();
        }

        await using var db = new SataxisDbContext(options);
        var service = new ExecutionQueueService(db);
        var page = await service.ListAsync(new PagedRequest(1, 10, "QUEUE-PROJECTION"));
        Assert.Equal(3, page.Total);
        var modelList = page.Items.Single(x => x.PublicId == model.PublicId);
        var remediationList = page.Items.Single(x => x.PublicId == remediation.PublicId);
        var historicalList = page.Items.Single(x => x.PublicId == historical.PublicId);
        Assert.Equal("{}", modelList.PayloadJson);
        Assert.Equal("{}", modelList.ResultJson);
        Assert.Equal("{}", remediationList.PayloadJson);
        Assert.Equal(remediation.ResultJson, remediationList.ResultJson);
        Assert.Equal("{}", historicalList.PayloadJson);
        Assert.Equal("{}", historicalList.PublicPayloadJson);
        Assert.Equal("{}", remediationList.PublicPayloadJson);
        Assert.Contains("Sin cambio externo", remediationList.PublicResultJson, StringComparison.Ordinal);
        Assert.DoesNotContain("privateResult", remediationList.PublicResultJson, StringComparison.Ordinal);
        var detail = (await service.GetAsync(remediation.PublicId))!;
        Assert.Equal(remediation.PayloadJson, detail.PayloadJson);
        Assert.Equal(remediation.ResultJson, detail.ResultJson);
        Assert.Equal(detail.RetryBlockReason, remediationList.RetryBlockReason);
        Assert.Equal(detail.CancelBlockReason, remediationList.CancelBlockReason);
        Assert.Equal(historical.PayloadJson, (await service.GetAsync(historical.PublicId))!.PayloadJson);
    }

    private static async Task VerifyTraceSortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        var instant = DateTimeOffset.Parse("2033-09-13T06:00:37Z");
        var people = new[]
        {
            new Person { FirstName = "Ana", LastName = "López", EmployeeNumber = "TRACE-3" },
            new Person { FirstName = "Ana", LastName = "López", EmployeeNumber = "TRACE-20" },
            new Person { FirstName = "Beatriz", LastName = "Díaz", EmployeeNumber = "TRACE-1" },
        };
        var root = new ExecutionQueueItem { JobType = "AccessModelReconciliation" };
        AccessRemediationTask[] tasks;
        ExecutionQueueItem[] jobs;
        ExecutionQueueItem[] origins;
        await using (var setup = new SataxisDbContext(options))
        {
            setup.Persons.AddRange(people);
            setup.ExecutionQueueItems.Add(root);
            await setup.SaveChangesAsync();
            var taskTypes = new[] { "GovernedPermissionRevoke", "GovernedPermissionGrant", "GovernedAccountResolveOrLink", "GovernedAccountCreate" };
            var taskStates = new[] { "Failed", "Approved", "Verified", "Running" };
            var numbers = new[] { "3", "20", "1", "4" };
            tasks = Enumerable.Range(0, 4).Select(index => new AccessRemediationTask
            {
                PersonId = index < 3 ? people[index].Id : null, TaskNumber = $"ORDEN-TRAZA-{numbers[index]}",
                RemediationType = taskTypes[index], Status = taskStates[index],
                ExecutedAt = index == 1 ? null : index == 0 ? instant.AddSeconds(1) : instant.ToOffset(TimeSpan.FromHours(-5)),
            }).ToArray();
            setup.AccessRemediationTasks.AddRange(tasks);
            var jobTypes = new[] { "RevokePermission", "GrantPermission", "ReportGeneration", "ConnectorRead" };
            var jobStates = new[] { "Failed", "Completed", "Queued", "Running" };
            ExecutionQueueItem MakeQueue(int index, bool child) => new()
            {
                JobType = jobTypes[index], Status = jobStates[index], EntityType = index < 3 ? nameof(Person) : "",
                EntityId = index < 3 ? people[index].Id : null, ParentExecutionQueueItemId = child ? root.Id : null,
                StartedAt = tasks[index].ExecutedAt, FinishedAt = tasks[index].ExecutedAt,
            };
            jobs = Enumerable.Range(0, 4).Select(index => MakeQueue(index, true)).ToArray();
            origins = Enumerable.Range(0, 4).Select(index => MakeQueue(index, false)).ToArray();
            setup.ExecutionQueueItems.AddRange(jobs.Concat(origins));
            await setup.SaveChangesAsync();
            for (var index = 0; index < 4; index++)
            {
                await AccessRemediationTaskOriginRecorder.RecordAsync(setup, tasks[index], root.Id, default);
                await AccessRemediationTaskOriginRecorder.RecordAsync(setup, tasks[index], origins[index].Id, default);
                var created = index == 1 ? instant.AddSeconds(2) : tasks[index].ExecutedAt!.Value;
                var taskId = tasks[index].Id;
                var queueIds = new[] { jobs[index].Id, origins[index].Id };
                await setup.AccessRemediationTasks.Where(task => task.Id == taskId).ExecuteUpdateAsync(update => update.SetProperty(task => task.CreatedAt, created));
                await setup.ExecutionQueueItems.Where(item => queueIds.Contains(item.Id)).ExecuteUpdateAsync(update => update.SetProperty(item => item.CreatedAt, created));
            }
            // La asociación sigue siendo resoluble después de una baja lógica.
            people[1].IsDeleted = true;
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var service = new ExecutionQueueTraceService(db);
        foreach (var section in new[] { "tasks", "jobs", "origins" })
        foreach (var field in new[] { "personReference", "label", "type", "status", "relationship", "createdAt", section == "tasks" ? "executedAt" : "startedAt", "finishedAt" })
        foreach (var direction in new[] { "asc", "desc" })
        {
            var actual = new List<Guid>();
            for (var page = 1; page <= 2; page++)
            {
                var result = (await service.GetAsync(root.PublicId, section, page, 2, sortBy: field, sortDir: direction))!;
                Assert.Equal(4, result.Relations.Total);
                Assert.Equal(3, result.Summary.Persons);
                actual.AddRange(result.Relations.Items.Select(row => row.Id));
                foreach (var row in result.Relations.Items.Where(row => row.PersonReference is not null))
                    Assert.Contains(row.PersonReference!.EntityId, people.Select(person => person.PublicId));
                if (section == "tasks") Assert.All(result.Relations.Items, row => { Assert.Null(row.StartedAt); Assert.Null(row.FinishedAt); });
            }
            var asc = direction == "asc";
            var expected = field switch
            {
                "personReference" => asc ? new[] { 1, 0, 2, 3 } : new[] { 2, 0, 1, 3 },
                "label" when section == "tasks" => asc ? new[] { 2, 1, 0, 3 } : new[] { 3, 0, 1, 2 },
                "type" when section == "tasks" => asc ? new[] { 3, 1, 2, 0 } : new[] { 0, 2, 1, 3 },
                "label" or "type" => asc ? new[] { 1, 0, 2, 3 } : new[] { 3, 2, 0, 1 },
                "status" when section == "tasks" => asc ? new[] { 1, 3, 0, 2 } : new[] { 2, 0, 3, 1 },
                "status" => asc ? new[] { 3, 2, 0, 1 } : new[] { 1, 0, 2, 3 },
                "relationship" => new[] { 0, 1, 2, 3 },
                "finishedAt" when section == "tasks" => new[] { 0, 1, 2, 3 },
                "createdAt" => asc ? new[] { 2, 3, 0, 1 } : new[] { 1, 0, 2, 3 },
                _ => asc ? new[] { 2, 3, 0, 1 } : new[] { 0, 2, 3, 1 }
            };
            var ids = section == "tasks" ? tasks.Select(row => row.PublicId).ToArray()
                : (section == "jobs" ? jobs : origins).Select(row => row.PublicId).ToArray();
            Assert.True(expected.Select(index => ids[index]).SequenceEqual(actual), $"Trazabilidad: {section}, {field}, {direction}");
        }
    }

    private static async Task VerifyQueuePublicIdSortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        var ids = new[]
        {
            "ffffffff-0000-0000-0000-000000000001",
            "1a2b3c4d-ffff-ffff-ffff-ffffffffffff",
            "00000001-0000-0000-0000-ffffffffffff",
            "1a2b3c4d-0000-0000-0000-000000000002",
        }.Select(Guid.Parse).ToArray();
        await using (var setup = new SataxisDbContext(options))
        {
            setup.ExecutionQueueItems.AddRange(ids.Select(id => new ExecutionQueueItem
            { PublicId = id, CorrelationId = "OrdenIdentificadorPublico", Status = "Completed" }));
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var service = new ExecutionQueueService(db);
        foreach (var direction in new[] { "asc", "desc" })
        {
            var actual = new List<Guid>();
            for (var page = 1; page <= 2; page++)
            {
                var result = await service.ListAsync(new(page, 2, Search: "OrdenIdentificadorPublico", SortBy: "publicId", SortDir: direction));
                Assert.Equal(4, result.Total);
                actual.AddRange(result.Items.Select(item => item.PublicId));
            }
            var expected = direction == "asc" ? new[] { 2, 3, 1, 0 } : new[] { 0, 1, 3, 2 };
            Assert.Equal(expected.Select(index => ids[index]), actual);
        }
    }

    private static async Task VerifyQueueJobTypeSortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        var types = new[] { "ScheduledJob", "ConnectorRead", "GrantPermission", "ReportGeneration", "Desconocido", "", "GrantPermission", "grantpermission" };
        var rows = types.Select(type => new ExecutionQueueItem { JobType = type, CorrelationId = "OrdenTipoTrabajo", Status = "Completed" }).ToArray();
        await using (var setup = new SataxisDbContext(options))
        {
            setup.ExecutionQueueItems.AddRange(rows);
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var service = new ExecutionQueueService(db);
        foreach (var direction in new[] { "asc", "desc" })
        {
            var ids = new List<long>();
            for (var page = 1; page <= 4; page++)
            {
                var result = await service.ListAsync(new(page, 2, Search: "OrdenTipoTrabajo", SortBy: "jobType", SortDir: direction));
                Assert.Equal(8, result.Total);
                ids.AddRange(result.Items.Select(item => item.Id));
            }
            // Alta, Generación, Lectura, Proceso y luego tipos no reconocidos; vacíos al final.
            var expected = direction == "asc" ? new[] { 2, 6, 3, 1, 0, 4, 7, 5 } : new[] { 7, 4, 0, 1, 3, 2, 6, 5 };
            Assert.Equal(expected.Select(index => rows[index].Id), ids);
        }
    }

    private static async Task VerifyConfiguredCampaignCoverageAsync(DbContextOptions<SataxisDbContext> options)
    {
        var rows = Enumerable.Range(1, 55).Select(index => new CertificationCampaign
        {
            Code = $"orden-campana-{index:D3}", Name = $"Campaña de cobertura {index}", Status = "Draft",
            StartDate = DateTimeOffset.Parse("2026-09-13T06:00:37Z").AddMinutes(index),
            EndDate = index == 55 ? null : DateTimeOffset.Parse("2026-09-13T07:00:38Z").AddMinutes(index),
            NextOccurrenceAt = DateTimeOffset.Parse("2026-09-13T06:00:37Z").AddMinutes(index)
        }).ToArray();
        await using (var setup = new SataxisDbContext(options))
        {
            setup.CertificationCampaigns.AddRange(rows);
            setup.CertificationCampaigns.Add(new CertificationCampaign { Code = "FUERA-CAMPANAS", Name = "Fuera del filtro" });
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var serviceType = typeof(AccessChangeTaskApplicationService).Assembly.GetType(
            "SATAxis.Infrastructure.Operations.CertificationWorkbenchCampaignQueryService", throwOnError: true)!;
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        // Esta consulta sólo usa la sesión; no ejecuta resolución de actor ni proyecciones de detalle.
        var service = Activator.CreateInstance(serviceType, flags, null, [new EfApplicationDataSession(db), null!, null!], null)!;
        var call = (Task<object>)serviceType.GetMethod("GetCampaignsAsync", flags)!.Invoke(service,
            [db.CertificationCampaigns.AsNoTracking().Where(x => x.Code.StartsWith("orden-campana-")), true, CancellationToken.None])!;
        var payload = System.Text.Json.JsonSerializer.SerializeToElement(await call,
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        var actual = payload.EnumerateArray().ToArray();
        Assert.Equal(55, actual.Length);
        Assert.Equal(rows.Select(x => x.PublicId), actual.Select(x => x.GetProperty("id").GetGuid()));
        Assert.Equal(rows[^1].NextOccurrenceAt, actual[^1].GetProperty("nextOccurrenceAt").GetDateTimeOffset());
        var operationalService = new CertificationCampaignApplicationService(db, null!, null!, null!, null!, new TestUser(true));
        var operational = (await operationalService.ListOperationalAsync()).Where(row => row.Code.StartsWith("orden-campana-")).ToDictionary(row => row.Id);
        Assert.Equal(55, operational.Count);
        foreach (var row in rows)
        {
            Assert.Equal(row.StartDate, operational[row.PublicId].StartDate);
            Assert.Equal(row.EndDate, operational[row.PublicId].EndDate);
            Assert.Equal(row.NextOccurrenceAt, operational[row.PublicId].NextOccurrenceAt);
        }
    }

    private static async Task VerifyConnectorSortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        var instant = DateTimeOffset.Parse("2026-09-13T06:00:37Z");
        var connector = new Connector { Code = "ORDEN-HISTORIAL", Name = "Conector para ordenar validaciones" };
        var rows = new List<ConnectorRun>();
        var statuses = new[] { "Running", "Failed", "Completed", "Pending", "Cancelled", "CompletedWithWarnings" };
        await using (var setup = new SataxisDbContext(options))
        {
            var platform = new TechnicalPlatform { Code = "ORDEN-VALIDACION", Name = "Plataforma para ordenar validaciones" };
            setup.TechnicalPlatforms.Add(platform);
            await setup.SaveChangesAsync();
            var connection = new TechnicalConnection { Code = "ORDEN-VALIDACION", Name = "Conexión de prueba sin credenciales", TechnicalPlatformId = platform.Id };
            setup.TechnicalConnections.Add(connection);
            await setup.SaveChangesAsync();
            connector.TechnicalConnectionId = connection.Id;
            setup.Connectors.Add(connector);
            await setup.SaveChangesAsync();
            for (var i = 0; i < 55; i++)
            {
                rows.Add(new ConnectorRun { ConnectorId = connector.Id, TechnicalConnectionId = connection.Id, TechnicalPlatformId = platform.Id,
                    RunNumber = i == 54 ? "" : $"ORDEN-VALIDACION-{i}", Status = i == 54 ? "" : statuses[i % statuses.Length],
                    StartedAt = instant.AddSeconds(i), FinishedAt = i == 0 ? null : instant.AddSeconds(i + 1),
                    RecordsRead = i, RecordsNormalized = i, ErrorCount = i });
            }
            setup.ConnectorRuns.AddRange(rows);
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var service = new ConnectorConsoleApplicationService(db, null!, null!, PartialUpdateSqlFixture.Audit(db));
        var jsonOptions = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web);
        var connectorList = System.Text.Json.JsonSerializer.SerializeToElement(await service.GetOperationalListAsync(1, 1000), jsonOptions);
        var connectorDto = connectorList.GetProperty("items").EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == connector.PublicId);
        var storedConnector = await db.Connectors.AsNoTracking().SingleAsync(x => x.PublicId == connector.PublicId);
        Assert.Equal(storedConnector.CreatedAt, connectorDto.GetProperty("createdAt").GetDateTimeOffset());
        Assert.Equal(storedConnector.UpdatedAt, connectorDto.GetProperty("updatedAt").ValueKind == System.Text.Json.JsonValueKind.Null ? (DateTimeOffset?)null : connectorDto.GetProperty("updatedAt").GetDateTimeOffset());
        var connectionList = System.Text.Json.JsonSerializer.SerializeToElement(await new TechnicalConnectionConsoleApplicationService(db, null!, PartialUpdateSqlFixture.Audit(db)).GetOperationalListAsync(1, 1000), jsonOptions);
        var storedConnection = await db.TechnicalConnections.AsNoTracking().SingleAsync(x => x.Id == storedConnector.TechnicalConnectionId);
        var connectionDto = connectionList.GetProperty("items").EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == storedConnection.PublicId);
        Assert.Equal(storedConnection.CreatedAt, connectionDto.GetProperty("createdAt").GetDateTimeOffset());
        Assert.Equal(storedConnection.UpdatedAt, connectionDto.GetProperty("updatedAt").ValueKind == System.Text.Json.JsonValueKind.Null ? (DateTimeOffset?)null : connectionDto.GetProperty("updatedAt").GetDateTimeOffset());
        foreach (var field in new[] { "startedAt", "finishedAt", "recordsRead", "recordsNormalized", "errorCount", "runNumber", "status" })
        foreach (var direction in new[] { "asc", "desc" })
        {
            var first = await service.GetRunsAsync(connector.PublicId, new(1, 50, SortBy: field, SortDir: direction));
            var second = await service.GetRunsAsync(connector.PublicId, new(2, 50, SortBy: field, SortDir: direction));
            var expected = direction == "asc" ? rows.ToList() : rows.AsEnumerable().Reverse().ToList();
            if (field == "finishedAt") { expected.Remove(rows[0]); expected.Add(rows[0]); }
            if (field == "runNumber")
                expected = (direction == "asc" ? rows.Take(54).OrderBy(x => x.RunNumber, StringComparer.Ordinal)
                    : rows.Take(54).OrderByDescending(x => x.RunNumber, StringComparer.Ordinal)).Append(rows[54]).ToList();
            if (field == "status")
            {
                // Orden visible: Cancelada, Completada, Completada con advertencias, En ejecución, Fallida, Pendiente.
                var ranks = new[] { 3, 4, 1, 5, 0, 2 };
                expected = (direction == "asc" ? Enumerable.Range(0, 54).OrderBy(i => ranks[i % statuses.Length])
                    : Enumerable.Range(0, 54).OrderByDescending(i => ranks[i % statuses.Length])).Select(i => rows[i]).Append(rows[54]).ToList();
            }
            Assert.Equal(55, first.Total);
            Assert.Equal(5, second.Items.Count);
            Assert.Equal(expected.Select(x => x.PublicId), first.Items.Concat(second.Items).Select(x => x.Id));
        }
        var searchResult = await service.GetRunsAsync(connector.PublicId, new(1, 50, Search: "VALIDACION-10"));
        Assert.Equal(1, searchResult.Total);
        Assert.Equal(rows[10].PublicId, Assert.Single(searchResult.Items).Id);

        var statusResult = await service.GetRunsAsync(connector.PublicId, new(1, 50, Filters:
            new Dictionary<string, string> { ["status"] = "Failed,CompletedWithWarnings" }));
        Assert.Equal(18, statusResult.Total);
        Assert.All(statusResult.Items, item => Assert.Contains(item.Status,
            new[] { ConnectorRunStatuses.Failed, ConnectorRunStatuses.CompletedWithWarnings }));
        Assert.Empty((await service.GetRunsAsync(Guid.NewGuid(), new(1, 10))).Items);
    }

    private static async Task VerifySysGroupDateProjectionAsync(DbContextOptions<SataxisDbContext> options)
    {
        var instant = DateTimeOffset.Parse("2026-09-13T06:00:37Z");
        var rows = Enumerable.Range(0, 3).Select(i => new SysGroup
        {
            Code = $"ORDGROUP-{i}", Name = "Grupo de prueba", IsActive = true,
            CreatedAt = instant.AddSeconds(i), UpdatedAt = i == 0 ? null : instant.AddMinutes(i)
        }).ToArray();
        await using (var setup = new SataxisDbContext(options))
        {
            setup.SysGroups.AddRange(rows);
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var service = new SysSecurityCatalogService(new EfApplicationDataSession(db), null!);
        var first = await service.SearchGroupsAsync(new(1, 2, "ORDGROUP-", "name", "asc", null));
        var second = await service.SearchGroupsAsync(new(2, 2, "ORDGROUP-", "name", "asc", null));
        Assert.Equal(3, first.Total);
        var all = first.Items.Concat(second.Items).ToArray();
        Assert.Equal(rows.Select(row => row.PublicId), all.Select(row => row.Id));
        for (var index = 0; index < rows.Length; index++)
        {
            Assert.Equal(rows[index].CreatedAt, all[index].CreatedAt);
            Assert.Equal(rows[index].UpdatedAt, all[index].UpdatedAt);
            var item = await service.GetGroupAsync(rows[index].PublicId);
            Assert.Equal(rows[index].CreatedAt, item!.CreatedAt);
            Assert.Equal(rows[index].UpdatedAt, item.UpdatedAt);
        }
    }

    private static async Task VerifySysRoleSortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        var rows = new[] { "Z", "A", "M", "B" }.Select(code => new SysRole
        { Code = $"ORDEN-ROL-{code}", Name = $"Rol de prueba {code}" }).ToArray();
        rows[0].Name = "";
        rows[1].Name = "Operador";
        rows[2].Name = "Auditor";
        rows[3].Name = "Auditor";
        await using (var setup = new SataxisDbContext(options))
        {
            setup.SysRoles.AddRange(rows);
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var service = new SysSecurityCatalogService(new EfApplicationDataSession(db), null!);
        foreach (var direction in new[] { "asc", "desc" })
        {
            var first = (await service.SearchRolesAsync(new(1, 2, "ORDEN-ROL", "code", direction, null))).Value!;
            var second = (await service.SearchRolesAsync(new(2, 2, "ORDEN-ROL", "code", direction, null))).Value!;
            Assert.NotNull(first);
            Assert.NotNull(second);
            Assert.Equal(4, first.Total);
            var expected = direction == "asc" ? new[] { 1, 3, 2, 0 } : new[] { 0, 2, 3, 1 };
            Assert.Equal(expected.Select(i => rows[i].PublicId), first.Items.Concat(second.Items).Select(x => x.Id));
            var namesFirst = (await service.SearchRolesAsync(new(1, 2, "ORDEN-ROL", "name", direction, null))).Value!;
            var namesSecond = (await service.SearchRolesAsync(new(2, 2, "ORDEN-ROL", "name", direction, null))).Value!;
            var namesExpected = direction == "asc" ? new[] { 2, 3, 1, 0 } : new[] { 1, 2, 3, 0 };
            Assert.Equal(namesExpected.Select(i => rows[i].PublicId), namesFirst.Items.Concat(namesSecond.Items).Select(x => x.Id));
        }
    }

    private static async Task VerifySysUserVisibleSortingAsync()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var options = fixture.Options;
        var rows = new[]
        {
            new SysUser { Username = "SYS-VISIBLE-B", DisplayName = "Beatriz", IsActive = false },
            new SysUser { Username = "SYS-VISIBLE-Z", DisplayName = "Ana", IsActive = false },
            new SysUser { Username = "SYS-VISIBLE-A", DisplayName = "Ana", IsActive = true },
            new SysUser { Username = "SYS-VISIBLE-M", Email = "Ana", IsActive = true },
            new SysUser { Username = "SYS-VISIBLE-X", Email = "SYS-VISIBLE-X", IsActive = true },
            new SysUser { Username = "", Email = "Zeta", IsActive = false },
            new SysUser { Username = "SYS-VISIBLE-D", DisplayName = "Carlos", IsActive = true },
            new SysUser { Username = "SYS-VISIBLE-C", DisplayName = "Beatriz", IsActive = false },
        };
        await using (var setup = new SataxisDbContext(options))
        {
            foreach (var row in rows)
            {
                if (row.Email == "") row.Email = $"{row.Username}@example.test";
            }
            setup.SysUsers.AddRange(rows);
            await setup.SaveChangesAsync();
            setup.ExecutionQueueItems.AddRange(
                new ExecutionQueueItem { EntityType = ModelActionExecutionPolicies.SysUserEntityType, EntityId = rows[0].Id, JobType = ExecutionQueueTypes.OperationalCatalogLifecycle, OperationType = ExecutionOperationTypes.Delete, Status = ExecutionQueueStatuses.Completed },
                new ExecutionQueueItem { EntityType = ModelActionExecutionPolicies.SysUserEntityType, EntityId = rows[1].Id, JobType = ExecutionQueueTypes.OperationalCatalogLifecycle, OperationType = ExecutionOperationTypes.Delete, Status = ExecutionQueueStatuses.Running },
                new ExecutionQueueItem { EntityType = ModelActionExecutionPolicies.SysUserEntityType, EntityId = rows[2].Id, JobType = ExecutionQueueTypes.OperationalCatalogLifecycle, OperationType = ExecutionOperationTypes.Delete, Status = ExecutionQueueStatuses.Paused },
                new ExecutionQueueItem { EntityType = "OtraEntidad", EntityId = rows[3].Id, JobType = ExecutionQueueTypes.OperationalCatalogLifecycle, OperationType = ExecutionOperationTypes.Delete, Status = ExecutionQueueStatuses.Running },
                new ExecutionQueueItem { EntityType = ModelActionExecutionPolicies.SysUserEntityType, EntityId = rows[4].Id, JobType = ExecutionQueueTypes.OperationalCatalogLifecycle, OperationType = ExecutionOperationTypes.Delete, Status = ExecutionQueueStatuses.Running, IsDeleted = true },
                new ExecutionQueueItem { EntityType = ModelActionExecutionPolicies.SysUserEntityType, EntityId = rows[6].Id, JobType = ExecutionQueueTypes.OperationalCatalogLifecycle, OperationType = "Update", Status = ExecutionQueueStatuses.Running },
                new ExecutionQueueItem { EntityType = ModelActionExecutionPolicies.SysUserEntityType, EntityId = rows[7].Id, JobType = ExecutionQueueTypes.OperationalCatalogLifecycle, OperationType = ExecutionOperationTypes.Delete, Status = ExecutionQueueStatuses.Failed });
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var service = new SysUserSecurityAssignmentService(new EfApplicationDataSession(db), null!, null!);
        foreach (var field in new[] { "title", "status" })
        foreach (var direction in new[] { "asc", "desc" })
        {
            var actual = new List<SysUserResponse>();
            for (var page = 1; page <= 4; page++)
            {
                var result = await service.SearchSysUsersAsync(new(page, 2, null, field, direction, null));
                Assert.Equal(8, result.Total);
                actual.AddRange(result.Items);
            }
            var expected = field == "title"
                ? direction == "asc" ? new[] { 2, 3, 1, 0, 7, 6, 4, 5 } : new[] { 5, 4, 6, 7, 0, 1, 3, 2 }
                : direction == "asc" ? new[] { 2, 3, 4, 6, 0, 1, 5, 7 } : new[] { 0, 1, 5, 7, 2, 3, 4, 6 };
            Assert.Equal(expected.Select(i => rows[i].PublicId), actual.Select(x => x.Id));
            // Una baja fallida sin resolver sigue bloqueando la entidad.
            Assert.Equal(new[] { rows[1], rows[2], rows[7] }.Select(x => x.PublicId).Order(), actual.Where(x => x.DeletionPending).Select(x => x.Id).Order());
        }
    }

    private static async Task VerifySysUserSortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        var rows = new[]
        {
            new SysUser { Username = "ORDEN-USUARIO-0", Email = "zeta@example.test", UserType = "Internal" },
            new SysUser { Username = "ORDEN-USUARIO-1", Email = "", UserType = "ExternalAd" },
            new SysUser { Username = "ORDEN-USUARIO-2", Email = "ana@example.test", UserType = "Internal" },
            new SysUser { Username = "ORDEN-USUARIO-3", Email = "beatriz@example.test", UserType = "ExternalAd" },
        };
        await using (var setup = new SataxisDbContext(options))
        {
            setup.SysUsers.AddRange(rows);
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var service = new SysUserSecurityAssignmentService(new EfApplicationDataSession(db), null!, null!);
        foreach (var field in new[] { "email", "userType", "title" })
        foreach (var direction in new[] { "asc", "desc" })
        {
            var first = await service.SearchSysUsersAsync(new(1, 2, "ORDEN-USUARIO", field, direction, null));
            var second = await service.SearchSysUsersAsync(new(2, 2, "ORDEN-USUARIO", field, direction, null));
            var expected = field == "userType"
                ? direction == "asc" ? new[] { 1, 3, 0, 2 } : new[] { 0, 2, 1, 3 }
                : field == "title" ? direction == "asc" ? new[] { 2, 3, 1, 0 } : new[] { 0, 1, 3, 2 }
                : field == "email" && direction == "desc" ? new[] { 0, 3, 2, 1 }
                : direction == "asc" ? new[] { 2, 3, 0, 1 } : new[] { 0, 2, 3, 1 };
            Assert.Equal(4, first.Total);
            Assert.Equal(expected.Select(i => rows[i].PublicId), first.Items.Concat(second.Items).Select(x => x.Id));
        }
    }

    private static async Task VerifyPersonStateAndDatesSortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        var instant = DateTimeOffset.Parse("2026-09-13T06:00:37Z");
        var statuses = new[] { "Inactive", "Active", "", "OnLeave", "active", " Active ", " " };
        var rows = statuses.Select((status, index) => new Person
        {
            EmployeeNumber = $"ORDPERSON-{index}", FirstName = "Prueba", EmploymentStatus = status,
            CreatedAt = instant.AddSeconds(index), UpdatedAt = index == 0 ? null : instant.AddSeconds(index)
        }).ToArray();
        await using (var setup = new SataxisDbContext(options))
        {
            setup.Persons.AddRange(rows);
            setup.Persons.Add(new Person { EmployeeNumber = "ORDPERSON-DELETED", FirstName = "Antes", IsDeleted = true, CreatedAt = instant.AddDays(-1) });
            await setup.SaveChangesAsync();
            // SaveChanges asigna la fecha real de creación. Preparar instantes distintos
            // en esta base aislada para acreditar el orden y la precisión en SQL Server.
            for (var index = 0; index < rows.Length; index++)
            {
                var id = rows[index].Id;
                var createdAt = instant.AddSeconds(index);
                await setup.Persons.Where(person => person.Id == id)
                    .ExecuteUpdateAsync(update => update.SetProperty(person => person.CreatedAt, createdAt));
            }
            setup.ExecutionQueueItems.AddRange(new[] { 0, 1, 2, 4 }.Select(index => new ExecutionQueueItem
            {
                EntityType = "Person", EntityId = rows[index].Id, OperationType = ExecutionOperationTypes.Delete,
                Status = ExecutionQueueStatuses.Queued
            }));
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var service = new CrudService<Person>(db, null!);
        var filters = new Dictionary<string, string> { ["isDeleted"] = "false" };
        foreach (var field in new[] { "status", "createdAt", "updatedAt" })
        foreach (var direction in new[] { "asc", "desc" })
        {
            var actual = new List<Guid>();
            for (var page = 1; page <= 4; page++)
            {
                var result = await service.ListAsync(new(page, 2, "ORDPERSON-", field, direction, filters));
                Assert.Equal(7, result.Total);
                actual.AddRange(result.Items.Select(x => x.PublicId));
            }
            var expected = field switch
            {
                "status" => direction == "asc" ? new[] { 1, 4, 5, 3, 0, 2, 6 } : new[] { 2, 6, 0, 3, 1, 4, 5 },
                "updatedAt" => direction == "asc" ? new[] { 1, 2, 3, 4, 5, 6, 0 } : new[] { 6, 5, 4, 3, 2, 1, 0 },
                _ => direction == "asc" ? new[] { 0, 1, 2, 3, 4, 5, 6 } : new[] { 6, 5, 4, 3, 2, 1, 0 }
            };
            Assert.True(expected.Select(index => rows[index].PublicId).SequenceEqual(actual),
                $"Orden de Personas por {field} {direction}: esperado [{string.Join(", ", expected)}], recibido [{string.Join(", ", actual.Select(id => Array.FindIndex(rows, row => row.PublicId == id)))}].");
        }
        filters["employmentStatus"] = "Active";
        var active = await service.ListAsync(new(1, 20, "ORDPERSON-", "status", "asc", filters));
        Assert.Equal(new[] { rows[1].PublicId, rows[4].PublicId, rows[5].PublicId }, active.Items.Select(x => x.PublicId));
    }

    private static async Task VerifyPersonEmailSortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        var emails = new[] { "zeta@example.test", "", "ana@example.test", "ana@example.test" };
        var rows = emails.Select((email, i) => new Person { EmployeeNumber = $"ORDEN-CORREO-{i}", FirstName = "Prueba", Email = email }).ToArray();
        await using (var setup = new SataxisDbContext(options))
        {
            setup.Persons.AddRange(rows);
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var service = new CrudService<Person>(db, null!);
        foreach (var direction in new[] { "asc", "desc" })
        {
            var first = await service.ListAsync(new(1, 2, "ORDEN-CORREO", "email", direction));
            var second = await service.ListAsync(new(2, 2, "ORDEN-CORREO", "email", direction));
            var expected = direction == "asc" ? new[] { 2, 3, 0, 1 } : new[] { 0, 2, 3, 1 };
            Assert.Equal(expected.Select(i => rows[i].PublicId), first.Items.Concat(second.Items).Select(x => x.PublicId));
        }
    }

    private static async Task VerifyReportDisplaySortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        var codes = new[] { "CERT_DEVIATIONS", "CERT_DEVIATIONS", "AUD_ACTIVITY", "CERT_DEVIATIONS", "CUSTOM_REPORT", "" };
        var numbers = new[] { "R-3", "R-20", "R-1", "R-21", "R-4", "R-5" };
        var statuses = new[] { "Completed", "Failed", "Pending", "Running", "Cancelled", "" };
        var filters = new[]
        {
            "{\"campaignName\":\"Campaña anual\",\"runId\":\"c1000000-0000\"}",
            "{\"campaign\":\"Campaña anual\",\"certificationCampaignRunId\":\"a1000000-ffff\"}",
            "{\"customReportName\":\"Inventario\"}",
            "{\"campaignName\":\"Campaña anual\",\"runId\":\"a1000000-0000\"}",
            "null", "datos inválidos"
        };
        var rows = codes.Select((code, index) => new ReportRun { ReportCode = code, RunNumber = $"ORDEN-VISIBLE-{numbers[index]}",
            Format = "HTML", Status = statuses[index], FiltersJson = filters[index], Content = $"Informe {index}" }).ToArray();
        await using (var setup = new SataxisDbContext(options))
        {
            setup.ReportRuns.AddRange(rows);
            setup.ReportRuns.Add(new ReportRun { RunNumber = "ORDEN-VISIBLE-EXCLUIDO", Format = "EXCEL" });
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var service = new ReportService(db);
        foreach (var field in new[] { "report", "context", "status" })
        foreach (var direction in new[] { "asc", "desc" })
        {
            var actual = new List<long>();
            for (var page = 1; page <= 3; page++)
            {
                var result = await service.SearchRunsAsync(page, 2, "ORDEN-VISIBLE-", format: "HTML", sortBy: field, sortDir: direction);
                Assert.Equal(6, result.Total);
                Assert.All(result.Items, row => Assert.Empty(row.Content));
                foreach (var row in result.Items)
                    Assert.StartsWith("Informe ", (await service.GetRunAsync(row.PublicId))!.Content);
                actual.AddRange(result.Items.Select(row => row.Id));
            }
            var expected = field switch
            {
                "report" => direction == "asc" ? new[] { 2, 1, 3, 0, 5, 4 } : new[] { 4, 5, 0, 3, 1, 2 },
                "context" => direction == "asc" ? new[] { 5, 4, 0, 1, 3, 2 } : new[] { 2, 0, 1, 3, 4, 5 },
                _ => direction == "asc" ? new[] { 4, 0, 3, 1, 2, 5 } : new[] { 2, 1, 3, 0, 4, 5 }
            };
            Assert.Equal(expected.Select(index => rows[index].Id), actual);
        }
    }

    private static async Task VerifyReportFormatSortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        var formats = new[] { "HTML", "XLSX", "PDF", "EXCEL", "XLS", "" };
        var rows = formats.Select((format, i) => new ReportRun { RunNumber = $"ORDEN-FORMATO-{i}", Format = format }).ToArray();
        await using (var setup = new SataxisDbContext(options))
        {
            setup.ReportRuns.AddRange(rows);
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var service = new ReportService(db);
        foreach (var direction in new[] { "asc", "desc" })
        {
            var first = await service.SearchRunsAsync(1, 3, "ORDEN-FORMATO", sortBy: "format", sortDir: direction);
            var second = await service.SearchRunsAsync(2, 3, "ORDEN-FORMATO", sortBy: "format", sortDir: direction);
            var expected = direction == "asc" ? new[] { 1, 3, 4, 0, 2, 5 } : new[] { 2, 0, 1, 3, 4, 5 };
            Assert.Equal(expected.Select(i => rows[i].PublicId), first.Items.Concat(second.Items).Select(x => x.PublicId));
        }
    }

    private static async Task VerifyReportSortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        var instant = DateTimeOffset.Parse("2026-09-13T06:00:37Z");
        var rows = new[]
        {
            new ReportRun { RunNumber = "ORDEN-REPORTE-1", RequestedAt = instant.AddSeconds(1), CompletedAt = instant.AddSeconds(1) },
            new ReportRun { RunNumber = "ORDEN-REPORTE-2", RequestedAt = instant.AddSeconds(2) },
            new ReportRun { RunNumber = "ORDEN-REPORTE-3", RequestedAt = instant.ToOffset(TimeSpan.FromHours(-5)), CompletedAt = instant },
            new ReportRun { RunNumber = "ORDEN-REPORTE-4", RequestedAt = instant, CompletedAt = instant },
        };
        await using (var setup = new SataxisDbContext(options))
        {
            foreach (var row in rows)
            {
                row.ReportCode = "CERT_CAMPAIGN_RESULTS";
                row.Format = "HTML";
                row.Status = "Completed";
                row.FiltersJson = "{\"runId\":\"misma-ejecucion-de-prueba\"}";
            }
            setup.ReportRuns.AddRange(rows);
            setup.ReportRuns.Add(new ReportRun { RunNumber = "ORDEN-REPORTE-EXCEL", Format = "EXCEL", Status = "Completed" });
            setup.ReportRuns.Add(new ReportRun { RunNumber = "ORDEN-REPORTE-FALLIDO", Format = "HTML", Status = "Failed" });
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var service = new ReportService(db);
        foreach (var field in new[] { "requestedAt", "completedAt" })
        foreach (var direction in new[] { "asc", "desc" })
        {
            var first = await service.SearchRunsAsync(1, 2, "ORDEN-REPORTE", format: "HTML", status: "Completed", sortBy: field, sortDir: direction);
            var second = await service.SearchRunsAsync(2, 2, "ORDEN-REPORTE", format: "HTML", status: "Completed", sortBy: field, sortDir: direction);
            var expected = direction == "asc" ? new[] { rows[2], rows[3], rows[0], rows[1] }
                : field == "completedAt" ? new[] { rows[0], rows[2], rows[3], rows[1] } : new[] { rows[1], rows[0], rows[2], rows[3] };
            Assert.Equal(4, first.Total);
            Assert.Equal(4, second.Total);
            Assert.Equal(expected.Select(x => x.PublicId), first.Items.Concat(second.Items).Select(x => x.PublicId));
        }
        Assert.Equal(2, (await service.SearchRunsAsync(99, 2, "ORDEN-REPORTE", format: "HTML", status: "Completed")).Page);
        Assert.Equal(4, (await service.SearchRunsAsync(
            1, 10, "ORDEN-REPORTE", format: "HTML", status: "Completed",
            entityType: "CertificationCampaign",
            requestedFrom: new DateOnly(2026, 9, 13), requestedTo: new DateOnly(2026, 9, 13))).Total);
        Assert.Equal(3, (await service.SearchRunsAsync(
            1, 10, "ORDEN-REPORTE", format: "HTML", status: "Completed",
            entityType: "CertificationCampaign",
            completedFrom: new DateOnly(2026, 9, 13), completedTo: new DateOnly(2026, 9, 13))).Total);
        Assert.Equal(0, (await service.SearchRunsAsync(
            1, 10, "ORDEN-REPORTE", format: "HTML", status: "Completed",
            entityType: "AgileSquad")).Total);
    }

    private static async Task VerifyRemediationSortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        var instant = DateTimeOffset.Parse("2026-09-13T06:00:37Z");
        var rows = new[]
        {
            new AccessRemediationTask { TaskNumber = "ORDEN-1", Status = "Verified", DueDate = instant.AddSeconds(1), ExecutedAt = instant.AddSeconds(1), VerifiedAt = instant.AddSeconds(1) },
            new AccessRemediationTask { TaskNumber = "ORDEN-2", Status = "Verified" },
            new AccessRemediationTask { TaskNumber = "ORDEN-3", Status = "Verified", DueDate = instant, ExecutedAt = instant, VerifiedAt = instant },
            new AccessRemediationTask { TaskNumber = "ORDEN-4", Status = "Verified", DueDate = instant, ExecutedAt = instant, VerifiedAt = instant },
        };
        await using (var setup = new SataxisDbContext(options))
        {
            setup.AccessRemediationTasks.AddRange(rows);
            setup.AccessRemediationTasks.Add(new AccessRemediationTask { TaskNumber = "OTRO-ESTADO", Status = "Failed", ExecutedAt = instant.AddDays(-1) });
            await setup.SaveChangesAsync();
            foreach (var row in rows)
            {
                var createdAt = row == rows[0] ? instant.AddSeconds(1) : row == rows[1] ? instant.AddSeconds(2) : instant;
                await setup.AccessRemediationTasks.Where(x => x.Id == row.Id).ExecuteUpdateAsync(update => update.SetProperty(x => x.CreatedAt, createdAt));
            }
        }
        await using var db = new SataxisDbContext(options);
        var service = new AccessRemediationTaskService(db, null!, null!, null!);
        foreach (var field in new[] { "createdAt", "dueDate", "executedAt", "verifiedAt" })
        foreach (var direction in new[] { "asc", "desc" })
        {
            var filter = new AccessRemediationOperationalFilter(Status: "Verified", SortBy: field, SortDir: direction);
            var first = await service.ListOperationalPageAsync(filter, 1, 2);
            var second = await service.ListOperationalPageAsync(filter, 2, 2);
            Assert.Equal(4, first.Total);
            Assert.Equal(4, second.Totals.Verified);
            var expected = direction == "asc" ? new[] { rows[2], rows[3], rows[0], rows[1] }
                : field == "createdAt" ? new[] { rows[1], rows[0], rows[2], rows[3] }
                : new[] { rows[0], rows[2], rows[3], rows[1] };
            Assert.Equal(expected.Select(x => x.PublicId), first.Items.Concat(second.Items).Select(x => x.Id));
        }
    }

    private static async Task VerifyModelSortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        var instant = DateTimeOffset.Parse("2026-09-13T06:00:37Z");
        var rows = Enumerable.Range(0, 4).Select(index => new ExecutionQueueItem
        {
            JobType = "LaborRoleModelApplication", EntityType = "LaborRole", Status = "Completed",
            CorrelationId = "ORDEN-MODELO",
            StartedAt = index == 1 ? null : index == 0 ? instant.AddSeconds(1) : instant,
            FinishedAt = index == 1 ? null : index == 0 ? instant.AddSeconds(2) : instant.AddSeconds(1)
        }).ToArray();
        await using (var setup = new SataxisDbContext(options))
        {
            setup.ExecutionQueueItems.AddRange(rows);
            await setup.SaveChangesAsync();
            foreach (var row in rows)
            {
                var createdAt = row == rows[0] ? instant.AddSeconds(1) : row == rows[1] ? instant.AddSeconds(2) : instant;
                await setup.ExecutionQueueItems.Where(x => x.Id == row.Id).ExecuteUpdateAsync(update => update.SetProperty(x => x.CreatedAt, createdAt));
            }
        }
        await using var db = new SataxisDbContext(options);
        var service = new AccessChangeTaskApplicationService(db, new TestUser());
        foreach (var field in new[] { "createdAt", "startedAt", "finishedAt" })
        foreach (var direction in new[] { "asc", "desc" })
        {
            var first = await service.ListAsync(1, 2, "ORDEN-MODELO", "Completed", sortBy: field, sortDir: direction);
            var second = await service.ListAsync(2, 2, "ORDEN-MODELO", "Completed", sortBy: field, sortDir: direction);
            Assert.Equal(4, first.Total);
            var expected = direction == "asc" ? new[] { rows[2], rows[3], rows[0], rows[1] }
                : field == "createdAt" ? new[] { rows[1], rows[0], rows[2], rows[3] }
                : new[] { rows[0], rows[2], rows[3], rows[1] };
            Assert.Equal(expected.Select(x => x.PublicId), first.Items.Concat(second.Items).Select(x => x.Id));
        }
        Assert.Equal(2, (await service.ListAsync(99, 2, "ORDEN-MODELO", "Completed", sortBy: "startedAt", sortDir: "asc")).Page);
    }

    private static async Task VerifyModelVisibleSortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        var statuses = new[] { "Paused", "Paused", "Paused", "Running", "Cancelled", "Completed", "Cancelled", "Queued", "Scheduled", "Rejected", "Failed", "Retry", "Paused", "Zeta", "", "Paused" };
        var statusRows = statuses.Select((status, i) => new ExecutionQueueItem
        {
            JobType = "LaborRoleModelApplication", EntityType = "LaborRole", Status = status,
            CorrelationId = "ORDEN-MODELO-ESTADO", ProgressPercent = 100 - i, ProgressMessage = $"Resumen {i}",
            ResultJson = i switch
            {
                0 => "{\"requiredApprovalCount\":3,\"approvalCount\":2}",
                1 => "{\"RequiredApprovalCount\":10,\"ApprovalCount\":10}",
                2 => "{\"approved\":true}", 4 => "{\"Extended\":true}",
                6 => "{\"extended\":false}", 13 => "JSON inválido",
                15 => "{\"requiredApprovalCount\":3,\"approvalCount\":2,\"workerDispatch\":{\"status\":\"Otro\"}}", _ => "{}"
            }
        }).ToArray();
        var payloads = new[]
        {
            "{\"action\":\"Modificar Rol\",\"sourceName\":\"Cajero\"}",
            "{\"Action\":\"Modificar Rol\",\"SourceName\":\"Auditor\"}",
            "{\"action\":\"Eliminar Rol\",\"sourceName\":\"Operador\"}",
            "{\"positionName\":\"Ventanilla\"}", "{\"roleName\":\"Operador\"}",
            "{\"action\":\"\",\"sourceName\":\"Sin título\"}",
            "{\"action\":\"Modificar Rol\",\"sourceName\":\"Auditor\",\"affectedPersons\":999}", "{}", "JSON inválido"
        };
        var identityRows = payloads.Select((payload, i) => new ExecutionQueueItem
        {
            JobType = "LaborRoleModelApplication", EntityType = i == 8 ? "" : "Person", Status = "Completed",
            // El orden usa la operación canónica, no el texto histórico action del payload.
            OperationType = i switch { 0 or 1 or 6 => ExecutionOperationTypes.UpdateAttributes,
                2 => ExecutionOperationTypes.Delete, _ => "" },
            CorrelationId = "ORDEN-MODELO-IDENTIDAD", ProgressMessage = "Consulta", PayloadJson = payload
        }).ToArray();
        await using (var setup = new SataxisDbContext(options))
        {
            setup.AddRange(statusRows);
            setup.AddRange(identityRows);
            setup.ExecutionQueueItems.Add(new ExecutionQueueItem { JobType = "LaborRoleModelApplication", Status = "Paused", CorrelationId = "ORDEN-MODELO-ESTADO", IsDeleted = true });
            setup.ExecutionQueueItems.Add(new ExecutionQueueItem { JobType = "Tipo ajeno al gobierno", Status = "Paused", CorrelationId = "ORDEN-MODELO-ESTADO" });
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var service = new AccessChangeTaskApplicationService(db, new TestUser());
        foreach (var direction in new[] { "asc", "desc" })
        {
            var actualStatuses = new List<Guid>();
            for (var page = 1; page <= 4; page++)
            {
                var result = await service.ListAsync(page, 5, "ORDEN-MODELO-ESTADO", null, sortBy: "status", sortDir: direction);
                Assert.Equal(16, result.Total);
                actualStatuses.AddRange(result.Items.Select(x => x.Id));
            }
            var expectedStatuses = direction == "asc" ? new[] { 1, 0, 15, 2, 5, 3, 7, 10, 12, 14, 8, 4, 9, 11, 6, 13 }
                : new[] { 13, 6, 11, 9, 4, 8, 12, 14, 10, 7, 3, 5, 2, 0, 15, 1 };
            Assert.Equal(expectedStatuses.Select(i => statusRows[i].PublicId), actualStatuses);
            var actualIdentities = new List<Guid>();
            for (var page = 1; page <= 3; page++)
            {
                var result = await service.ListAsync(page, 3, "ORDEN-MODELO-IDENTIDAD", "Completed", sortBy: "identity", sortDir: direction);
                Assert.Equal(9, result.Total);
                foreach (var malformed in result.Items.Where(x => x.Id == identityRows[8].PublicId))
                {
                    var unavailable = Assert.Single(malformed.ApprovalRequirements);
                    Assert.Equal("Unavailable", unavailable.Status);
                    Assert.True(unavailable.ResolutionBlocked);
                    Assert.False(unavailable.CanApprove);
                    Assert.False(unavailable.CanReject);
                }
                actualIdentities.AddRange(result.Items.Select(x => x.Id));
            }
            var expectedIdentities = direction == "asc" ? new[] { 1, 6, 0, 7, 8, 4, 5, 3, 2 }
                : new[] { 2, 3, 5, 4, 8, 7, 0, 1, 6 };
            Assert.Equal(expectedIdentities, actualIdentities.Select(id => Array.FindIndex(identityRows, row => row.PublicId == id)));
        }
    }

    private static async Task VerifyPersonAccountSortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        AccessRemediationTask[] rows;
        await using (var setup = new SataxisDbContext(options))
        {
            var ana = new Person { EmployeeNumber = "ORDEN-ANA", FirstName = "Ana", LastName = "López" };
            var beatriz = new Person { EmployeeNumber = "ORDEN-BEATRIZ", FirstName = "Beatriz", LastName = "Díaz" };
            var platform = new TechnicalPlatform { Code = "ORDEN", Name = "Plataforma de prueba de orden" };
            var campaign = new CertificationCampaign { Code = "ORDEN", Name = "Certificación de prueba de orden" };
            setup.AddRange(ana, beatriz, platform, campaign);
            await setup.SaveChangesAsync();
            var account1 = new Account { TechnicalPlatformId = platform.Id, Username = "alopez1", NormalizedUsername = "ALOPEZ1" };
            var account2 = new Account { TechnicalPlatformId = platform.Id, Username = "alopez2", NormalizedUsername = "ALOPEZ2" };
            var run = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "ORDEN-1" };
            setup.AddRange(account1, account2, run);
            await setup.SaveChangesAsync();
            var item = new CertificationItem { CertificationCampaignId = campaign.Id, CertificationCampaignRunId = run.Id,
                SequenceNumber = 1, PersonId = ana.Id, AccountId = account1.Id };
            setup.Add(item);
            await setup.SaveChangesAsync();
            rows = new[]
            {
                new AccessRemediationTask { TaskNumber = "PERSONA-1", Status = "Approved", PersonId = beatriz.Id },
                new AccessRemediationTask { TaskNumber = "PERSONA-2", Status = "Approved", PersonId = ana.Id, AccountId = account2.Id },
                new AccessRemediationTask { TaskNumber = "PERSONA-3", Status = "Approved", CertificationItemId = item.Id },
                new AccessRemediationTask { TaskNumber = "PERSONA-4", Status = "Approved", PersonId = ana.Id, AccountId = account1.Id },
                new AccessRemediationTask { TaskNumber = "PERSONA-5", Status = "Approved", PersonId = ana.Id },
                new AccessRemediationTask { TaskNumber = "PERSONA-6", Status = "Approved", AccountId = account1.Id },
            };
            setup.AccessRemediationTasks.AddRange(rows);
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var service = new AccessRemediationTaskService(db, null!, null!, null!);
        foreach (var direction in new[] { "asc", "desc" })
        {
            var filter = new AccessRemediationOperationalFilter(Status: "Approved", Search: "PERSONA-", SortBy: "personAccount", SortDir: direction);
            var actual = new List<Guid>();
            for (var page = 1; page <= 3; page++)
            {
                var result = await service.ListOperationalPageAsync(filter, page, 2);
                Assert.Equal(6, result.Total);
                actual.AddRange(result.Items.Select(x => x.Id));
                var inherited = result.Items.SingleOrDefault(x => x.Id == rows[2].PublicId);
                if (inherited is not null) { Assert.Equal("Ana López", inherited.Person); Assert.Equal("alopez1", inherited.Account); }
            }
            var expected = direction == "asc" ? new[] { rows[2], rows[3], rows[1], rows[4], rows[0], rows[5] }
                : new[] { rows[0], rows[1], rows[2], rows[3], rows[4], rows[5] };
            Assert.Equal(expected.Select(x => x.PublicId), actual);
        }
    }

    private static async Task VerifyAgileValiditySortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        var person = new Person { EmployeeNumber = "ORDEN-AGILE", FirstName = "Persona", LastName = "Agile" };
        var chapter = new AgileChapter { Code = "ORDEN-AGILE", Name = "Chapter de orden", Status = "Activo" };
        var roles = Enumerable.Range(0, 4).Select(index => new AgileRole { Code = $"ORDEN-AGILE-{index}", Name = $"Rol de orden {index}", Status = "Activo" }).ToArray();
        PersonAgileRoleAssignment[] assignments;
        AgileStructureRoleConfiguration[] configurations;
        // Los conteos son de participación vigente; el escenario debe seguir vigente al ejecutarse.
        var start = DateTime.UtcNow.Date.AddDays(-2);
        DateTime?[] dates = [start.AddDays(1), null, start, start];
        await using (var setup = new SataxisDbContext(options))
        {
            // Este escenario de orden consulta cuatro funciones simultáneas de la misma Persona.
            var functions = await setup.SystemParameters.SingleOrDefaultAsync(x => x.Key == PersonFunctionPolicyParameters.AllowMultiple);
            if (functions is null) setup.Add(new SystemParameter { Key = PersonFunctionPolicyParameters.AllowMultiple, Value = "true" });
            else functions.Value = "true";
            setup.AddRange(person, chapter);
            setup.AgileRoles.AddRange(roles);
            await setup.SaveChangesAsync();
            configurations = roles.Select((role, index) => new AgileStructureRoleConfiguration
            {
                ChapterId = chapter.Id, AgileRoleId = role.Id, StructureType = "Chapter", Status = "Activo",
                ValidFrom = dates[index], ValidTo = dates[index]?.AddDays(10),
            }).ToArray();
            setup.AgileStructureRoleConfigurations.AddRange(configurations);
            await setup.SaveChangesAsync();
            var platform = new TechnicalPlatform { Code = "ORDEN-AGILE-ACCESOS", Name = "Plataforma de prueba Agile" };
            var application = new BusinessApplication { Code = "ORDEN-AGILE-ACCESOS", Name = "Aplicación de prueba Agile" };
            setup.AddRange(platform, application);
            await setup.SaveChangesAsync();
            var connection = new TechnicalConnection { Code = "ORDEN-AGILE-ACCESOS", Name = "Conexión de prueba Agile", TechnicalPlatformId = platform.Id };
            setup.Add(connection);
            await setup.SaveChangesAsync();
            var resource = new TechnicalAccessResource { Code = "ORDEN-AGILE-ACCESOS", TechnicalConnectionId = connection.Id };
            setup.Add(resource);
            await setup.SaveChangesAsync();
            var connector = new Connector { Code = "ORDEN-AGILE-ACCESOS", Name = "Conector de prueba Agile", TechnicalConnectionId = connection.Id };
            setup.Add(connector);
            await setup.SaveChangesAsync();
            var technicalRoles = Enumerable.Range(0, 2).Select(i => new TechnicalRole
            { Code = $"ORDEN-AGILE-ROL-{i}", Name = $"Rol técnico {i}", BusinessApplicationId = application.Id, ConnectorId = connector.Id,
                MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement }).ToArray();
            var permissions = Enumerable.Range(0, 3).Select(i => new TechnicalPermission
            { Code = $"ORDEN-AGILE-PERMISO-{i}", Name = $"Permiso técnico {i}", BusinessApplicationId = application.Id,
                ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id }).ToArray();
            setup.TechnicalRoles.AddRange(technicalRoles);
            setup.TechnicalPermissions.AddRange(permissions);
            await setup.SaveChangesAsync();
            for (var i = 0; i < configurations.Length; i++)
            {
                setup.AgileStructureRoleTechnicalRoles.AddRange(technicalRoles.Take(new[] { 2, 0, 1, 1 }[i]).Select(role => new AgileStructureRoleTechnicalRole
                { AgileStructureRoleConfigurationId = configurations[i].Id, TechnicalRoleId = role.Id }));
                setup.AgileStructureRoleTechnicalPermissions.AddRange(permissions.Take(new[] { 1, 3, 0, 0 }[i]).Select(permission => new AgileStructureRoleTechnicalPermission
                { AgileStructureRoleConfigurationId = configurations[i].Id, TechnicalPermissionId = permission.Id }));
            }
            assignments = roles.Select((role, index) => new PersonAgileRoleAssignment
            {
                PersonId = person.Id, ChapterId = chapter.Id, AgileRoleId = role.Id, StructureType = "Chapter", Status = "Activo",
                StartDate = dates[index], EndDate = dates[index]?.AddDays(10),
                DerivedTechnicalPermissionCount = new[] { 12, 0, 4, 4 }[index],
                UnexpectedTechnicalPermissionCount = new[] { 2, 8, 1, 1 }[index],
                SoDConflictCount = new[] { 1, 0, 3, 3 }[index],
            }).ToArray();
            setup.PersonAgileRoleAssignments.AddRange(assignments);
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var service = new AgileEnterpriseService(db, new AccessChangeTaskApplicationService(db, new TestUser()));
        foreach (var field in new[] { "validFrom", "validTo" })
        foreach (var direction in new[] { "asc", "desc" })
        {
            var order = direction == "asc" ? new[] { 2, 3, 0, 1 } : new[] { 0, 2, 3, 1 };
            var first = await service.SearchPersonAgileRoleAssignmentsAsync(person.PublicId, "Chapter", chapter.PublicId, null, 1, 2, sortBy: field, sortDir: direction);
            var second = await service.SearchPersonAgileRoleAssignmentsAsync(person.PublicId, "Chapter", chapter.PublicId, null, 99, 2, sortBy: field, sortDir: direction);
            Assert.Equal(4, first.Total);
            Assert.Equal(2, second.Page);
            Assert.Equal(order.Select(index => assignments[index].PublicId), first.Items.Concat(second.Items).Select(row => row.Id));
            var configsFirst = await service.SearchStructureRoleConfigurationsAsync("Chapter", chapter.PublicId, null, "ORDEN-AGILE", 1, 2, sortBy: field, sortDir: direction);
            var configsSecond = await service.SearchStructureRoleConfigurationsAsync("Chapter", chapter.PublicId, null, "ORDEN-AGILE", 99, 2, sortBy: field, sortDir: direction);
            Assert.Equal(4, configsFirst.Total);
            Assert.Equal(2, configsSecond.Page);
            Assert.Equal(order.Select(index => configurations[index].PublicId), configsFirst.Items.Concat(configsSecond.Items).Select(row => row.Id));
        }
        foreach (var field in new[] { "technicalRoleCount", "technicalPermissionCount" })
        foreach (var direction in new[] { "asc", "desc" })
        {
            var order = (field, direction) switch
            {
                ("technicalRoleCount", "asc") => new[] { 1, 2, 3, 0 },
                ("technicalRoleCount", "desc") => new[] { 0, 2, 3, 1 },
                (_, "asc") => new[] { 2, 3, 0, 1 },
                _ => new[] { 1, 0, 2, 3 },
            };
            var first = await service.SearchStructureRoleConfigurationsAsync("Chapter", chapter.PublicId, null, "ORDEN-AGILE", 1, 2, sortBy: field, sortDir: direction);
            var second = await service.SearchStructureRoleConfigurationsAsync("Chapter", chapter.PublicId, null, "ORDEN-AGILE", 2, 2, sortBy: field, sortDir: direction);
            var actual = first.Items.Concat(second.Items).ToArray();
            Assert.Equal(4, first.Total);
            Assert.Equal(order.Select(i => configurations[i].PublicId), actual.Select(x => x.Id));
            var counts = field == "technicalRoleCount" ? new[] { 2, 0, 1, 1 } : new[] { 1, 3, 0, 0 };
            Assert.Equal(order.Select(i => counts[i]), actual.Select(x => field == "technicalRoleCount" ? x.TechnicalRoleIds.Count : x.TechnicalPermissionIds.Count));
        }
        var instant = DateTimeOffset.Parse("2026-09-13T06:00:37Z");
        DateTimeOffset?[] events = [instant.AddSeconds(1), null, instant.ToOffset(TimeSpan.FromHours(-3)), instant];
        foreach (var field in new[] { "removalRequestedAt", "removalFailedAt" })
        {
            await using (var setup = new SataxisDbContext(options))
            {
                var ids = assignments.Select(x => x.Id).ToArray();
                var saved = await setup.PersonAgileRoleAssignments.Where(x => ids.Contains(x.Id)).ToListAsync();
                foreach (var row in saved)
                {
                    var index = Array.FindIndex(assignments, x => x.Id == row.Id);
                    row.RemovalRequestedAt = field == "removalRequestedAt" ? events[index] : events[index]?.AddMinutes(-1);
                    row.RemovalFailedAt = field == "removalFailedAt" ? events[index] : null;
                    row.Status = events[index] == null ? "Activo" : field == "removalFailedAt" ? "Baja fallida" : "Pendiente de baja";
                }
                await setup.SaveChangesAsync();
            }
            foreach (var direction in new[] { "asc", "desc" })
            {
                var order = direction == "asc" ? new[] { 2, 3, 0, 1 } : new[] { 0, 2, 3, 1 };
                var first = await service.SearchPersonAgileRoleAssignmentsAsync(person.PublicId, "Chapter", chapter.PublicId, null, 1, 2, sortBy: field, sortDir: direction);
                var second = await service.SearchPersonAgileRoleAssignmentsAsync(person.PublicId, "Chapter", chapter.PublicId, null, 2, 2, sortBy: field, sortDir: direction);
                var actual = first.Items.Concat(second.Items).ToArray();
                Assert.Equal(4, first.Total);
                Assert.Equal(order.Select(index => assignments[index].PublicId), actual.Select(row => row.Id));
                Assert.Equal(order.Select(index => events[index]), actual.Select(row => field == "removalRequestedAt" ? row.RemovalRequestedAt : row.RemovalFailedAt));
            }
        }
        foreach (var field in new[] { "derivedTechnicalPermissionCount", "unexpectedTechnicalPermissionCount", "soDConflictCount", "status" })
        foreach (var direction in new[] { "asc", "desc" })
        {
            var order = (field, direction) switch
            {
                ("derivedTechnicalPermissionCount", "asc") => new[] { 1, 2, 3, 0 },
                ("derivedTechnicalPermissionCount", "desc") => new[] { 0, 2, 3, 1 },
                ("unexpectedTechnicalPermissionCount", "asc") => new[] { 2, 3, 0, 1 },
                ("unexpectedTechnicalPermissionCount", "desc") => new[] { 1, 0, 2, 3 },
                ("soDConflictCount", "asc") => new[] { 1, 0, 2, 3 },
                ("soDConflictCount", "desc") => new[] { 2, 3, 0, 1 },
                (_, "asc") => new[] { 1, 0, 2, 3 },
                _ => new[] { 0, 2, 3, 1 },
            };
            var first = await service.SearchPersonAgileRoleAssignmentsAsync(person.PublicId, "Chapter", chapter.PublicId, null, 1, 2, sortBy: field, sortDir: direction);
            var second = await service.SearchPersonAgileRoleAssignmentsAsync(person.PublicId, "Chapter", chapter.PublicId, null, 2, 2, sortBy: field, sortDir: direction);
            Assert.Equal(4, first.Total);
            Assert.Equal(order.Select(i => assignments[i].PublicId), first.Items.Concat(second.Items).Select(x => x.Id));
        }
        await using (var setup = new SataxisDbContext(options))
        {
            var extraPeople = Enumerable.Range(0, 2).Select(i => new Person
            { EmployeeNumber = $"ORDEN-AGILE-CANTIDAD-{i}", FirstName = "Persona", LastName = $"Cantidad {i}" }).ToArray();
            var otherChapter = new AgileChapter { Code = "ORDEN-AGILE-OTRO", Name = "Otro Chapter", Status = "Activo" };
            setup.Persons.AddRange(extraPeople);
            setup.AgileChapters.Add(otherChapter);
            await setup.SaveChangesAsync();
            var removed = await setup.PersonAgileRoleAssignments.SingleAsync(x => x.Id == assignments[1].Id);
            removed.IsDeleted = true;
            setup.PersonAgileRoleAssignments.AddRange(extraPeople.Select(p => new PersonAgileRoleAssignment
            { PersonId = p.Id, ChapterId = chapter.Id, AgileRoleId = roles[0].Id, StructureType = "Chapter", Status = "Activo" }));
            setup.PersonAgileRoleAssignments.Add(new PersonAgileRoleAssignment
            { PersonId = person.Id, ChapterId = otherChapter.Id, AgileRoleId = roles[1].Id, StructureType = "Chapter", Status = "Activo" });
            await setup.SaveChangesAsync();
        }
        foreach (var direction in new[] { "asc", "desc" })
        {
            var order = direction == "asc" ? new[] { 1, 2, 3, 0 } : new[] { 0, 2, 3, 1 };
            var first = await service.SearchStructureRoleConfigurationsAsync("Chapter", chapter.PublicId, null, "ORDEN-AGILE", 1, 2, sortBy: "assignedPeople", sortDir: direction);
            var second = await service.SearchStructureRoleConfigurationsAsync("Chapter", chapter.PublicId, null, "ORDEN-AGILE", 2, 2, sortBy: "assignedPeople", sortDir: direction);
            var actual = first.Items.Concat(second.Items).ToArray();
            Assert.Equal(4, first.Total);
            Assert.Equal(order.Select(i => configurations[i].PublicId), actual.Select(x => x.Id));
            Assert.Equal(direction == "asc" ? new[] { 0, 1, 1, 3 } : new[] { 3, 1, 1, 0 }, actual.Select(x => x.AssignedPeople));
        }
    }

    private static async Task VerifyAgileConfigurationTaskSortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        await using var db = new SataxisDbContext(options);
        var configurations = await db.AgileStructureRoleConfigurations.Where(row => row.AgileRole!.Code.StartsWith("ORDEN-AGILE-"))
            .OrderBy(row => row.Id).ToArrayAsync();
        Assert.Equal(4, configurations.Length);
        var jobs = Enumerable.Range(0, 3).Select(_ => new ExecutionQueueItem { JobType = "AgileStructureModelApplication" }).ToArray();
        db.ExecutionQueueItems.AddRange(jobs);
        await db.SaveChangesAsync();
        for (var index = 0; index < jobs.Length; index++) configurations[index].ExecutionQueueItemId = jobs[index].Id;
        await db.SaveChangesAsync();
        foreach (var scenario in new[] { new[] { "Queued", "Running", "Running" }, new[] { "Acknowledged", "", "running" } })
        {
            for (var index = 0; index < jobs.Length; index++) jobs[index].Status = scenario[index];
            await db.SaveChangesAsync();
            foreach (var direction in new[] { "asc", "desc" })
            {
                await using var verify = new SataxisDbContext(options);
                var service = new AgileEnterpriseService(verify, new AccessChangeTaskApplicationService(verify, new TestUser()));
                var first = await service.SearchStructureRoleConfigurationsAsync(null, null, null, "ORDEN-AGILE-", 1, 2, sortBy: "task", sortDir: direction);
                var second = await service.SearchStructureRoleConfigurationsAsync(null, null, null, "ORDEN-AGILE-", 2, 2, sortBy: "task", sortDir: direction);
                Assert.Equal(4, first.Total);
                var expected = scenario[0] == "Queued"
                    ? direction == "asc" ? new[] { 1, 2, 0, 3 } : new[] { 0, 1, 2, 3 }
                    : direction == "asc" ? new[] { 0, 2, 1, 3 } : new[] { 1, 2, 0, 3 };
                Assert.Equal(expected.Select(index => configurations[index].PublicId), first.Items.Concat(second.Items).Select(row => row.Id));
            }
        }
    }

    private static async Task VerifyAgileIdentitySortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        var chapterNames = new[] { "Ventas", "Compras", "Ventas", "" };
        var chapters = chapterNames.Select((name, i) => new AgileChapter { Code = $"ORDAG-ID-CH-{i}", Name = name }).ToArray();
        var guild = new AgileGuild { Code = "ORDAG-ID-GU", Name = "Ventas" };
        var roles = new[]
        {
            new AgileRole { Name = "Responsable", Code = "ORDAG-ID-R-3" },
            new AgileRole { Name = "Analista", Code = "ORDAG-ID-A-1" },
            new AgileRole { Name = "Responsable", Code = "ORDAG-ID-R-20" },
            new AgileRole { Name = "", Code = "ORDAG-ID-Z" }
        };
        var people = new[]
        {
            new Person { FirstName = "Beatriz", LastName = "Díaz", EmployeeNumber = "ORDAG-ID-1" },
            new Person { FirstName = "Ana", LastName = "López", EmployeeNumber = "ORDAG-ID-3" },
            new Person { FirstName = "Ana", LastName = "López", EmployeeNumber = "ORDAG-ID-20" },
            new Person { FirstName = "", LastName = "", EmployeeNumber = "ORDAG-ID-Z" }
        };
        var roleIndexes = new[] { 0, 1, 2, 2, 3, 0, 1, 0 };
        var chapterIndexes = new[] { 0, 1, 0, -1, 3, 2, -1, -1 };
        var personIndexes = new[] { 0, 1, 2, 2, 3, 2, 0, 3 };
        var assignments = new PersonAgileRoleAssignment[8];
        var configurations = new AgileStructureRoleConfiguration[8];
        await using (var setup = new SataxisDbContext(options))
        {
            setup.AddRange(chapters);
            setup.Add(guild);
            setup.AddRange(roles);
            setup.AddRange(people);
            await setup.SaveChangesAsync();
            for (var i = 0; i < assignments.Length; i++)
            {
                var chapterId = chapterIndexes[i] < 0 ? (long?)null : chapters[chapterIndexes[i]].Id;
                var guildId = chapterId.HasValue ? (long?)null : guild.Id;
                var type = chapterId.HasValue ? "Chapter" : "Guild";
                configurations[i] = new AgileStructureRoleConfiguration
                {
                    AgileRoleId = roles[roleIndexes[i]].Id, ChapterId = chapterId, GuildId = guildId,
                    StructureType = type, Status = "Activo"
                };
                assignments[i] = new PersonAgileRoleAssignment
                {
                    PersonId = people[personIndexes[i]].Id, AgileRoleId = roles[roleIndexes[i]].Id,
                    ChapterId = chapterId, GuildId = guildId, StructureType = type, Status = "Activo",
                    AssignmentMode = i % 2 == 0 ? "Permanente" : "Temporal"
                };
            }
            setup.AddRange(configurations);
            await setup.SaveChangesAsync();
            setup.AddRange(assignments);
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var service = new AgileEnterpriseService(db, new AccessChangeTaskApplicationService(db, new TestUser()));
        foreach (var field in new[] { "person", "agileRole", "structure" })
        foreach (var direction in new[] { "asc", "desc" })
        {
            var expected = (field, direction) switch
            {
                ("person", "asc") => new[] { 2, 3, 5, 1, 0, 6, 4, 7 },
                ("person", "desc") => new[] { 0, 6, 1, 2, 3, 5, 4, 7 },
                ("agileRole", "asc") => new[] { 1, 6, 2, 3, 0, 5, 7, 4 },
                ("agileRole", "desc") => new[] { 0, 5, 7, 2, 3, 1, 6, 4 },
                ("structure", "asc") => new[] { 1, 0, 2, 5, 3, 6, 7, 4 },
                _ => new[] { 3, 6, 7, 0, 2, 5, 1, 4 }
            };
            var actualAssignments = new List<Guid>();
            var actualConfigurations = new List<Guid>();
            for (var page = 1; page <= 4; page++)
            {
                var result = await service.SearchPersonAgileRoleAssignmentsAsync(null, null, null, "ORDAG-ID", page, 2, sortBy: field, sortDir: direction);
                Assert.Equal(8, result.Total);
                actualAssignments.AddRange(result.Items.Select(x => x.Id));
                if (field != "person")
                {
                    var configs = await service.SearchStructureRoleConfigurationsAsync(null, null, null, "ORDAG-ID", page, 2, sortBy: field, sortDir: direction);
                    Assert.Equal(8, configs.Total);
                    actualConfigurations.AddRange(configs.Items.Select(x => x.Id));
                }
            }
            Assert.Equal(expected.Select(i => assignments[i].PublicId), actualAssignments);
            if (field != "person") Assert.Equal(expected.Select(i => configurations[i].PublicId), actualConfigurations);
        }
    }

    private static async Task VerifyAuditSeveritySortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        var codes = new[] { "I", "S", "C", "E", "W", "X" };
        var rows = codes.Select(code => new AuditLog { Severity = code, EventCode = "ORDEN-SEVERIDAD" }).ToArray();
        await using (var setup = new SataxisDbContext(options))
        {
            setup.AuditLogs.AddRange(rows);
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var service = new AuditLogApplicationService(new EfApplicationDataSession(db));
        foreach (var direction in new[] { "asc", "desc" })
        {
            var request = new AuditLogSearchRequest(1, 3, "ORDEN-SEVERIDAD", null, null, null, null, null, null, null, true, "severity", direction);
            var first = await service.SearchAsync(request);
            var second = await service.SearchAsync(request with { Page = 2 });
            var expected = direction == "asc" ? new[] { "W", "C", "E", "I", "S", "X" } : new[] { "S", "I", "E", "C", "W", "X" };
            Assert.Equal(expected, first.Items.Concat(second.Items).Select(row => row.Severity));
            Assert.Equal(expected, (await service.ExportAsync(true, request: request)).Select(row => row.Severity));
        }
    }

    private static async Task VerifyAuditLabelSortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        var rows = new[]
        {
            new AuditLog { Category = "Conexion", Action = "Update", TargetEntityType = "SysUser", Result = "Failed" },
            new AuditLog { Category = "", Action = "", TargetEntityType = "", Result = "" },
            new AuditLog { Category = "CambioDatos", Action = "Delete", TargetEntityType = "Account", Result = "Warning" },
            new AuditLog { Category = "CambioDatos", Action = "SoftDelete", TargetEntityType = "Account", Result = "Warning" },
            new AuditLog { Category = "ZZZ", Action = "ZZZ", TargetEntityType = "ZZZ", Result = "ZZZ" },
        };
        await using (var setup = new SataxisDbContext(options))
        {
            foreach (var row in rows) row.EventCode = "ORDEN-ETIQUETAS";
            setup.AuditLogs.AddRange(rows);
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var service = new AuditLogApplicationService(new EfApplicationDataSession(db));
        foreach (var field in new[] { "category", "action", "targetEntityType", "result" })
        foreach (var direction in new[] { "asc", "desc" })
        {
            var request = new AuditLogSearchRequest(1, 2, "ORDEN-ETIQUETAS", null, null, null, null, null, null, null, true, field, direction);
            var first = await service.SearchAsync(request);
            var second = await service.SearchAsync(request with { Page = 2 });
            var last = await service.SearchAsync(request with { Page = 99 });
            var expected = direction == "asc" ? new[] { rows[2], rows[3], rows[0], rows[4], rows[1] }
                : new[] { rows[4], rows[0], rows[2], rows[3], rows[1] };
            Assert.Equal(5, first.Total);
            Assert.Equal(3, last.Page);
            Assert.Equal(expected.Select(x => x.Id), first.Items.Concat(second.Items).Concat(last.Items).Select(x => x.Id));
            Assert.Equal(expected.Select(x => x.Id), (await service.ExportAsync(true, request: request)).Select(x => x.Id));
        }
    }

    private static async Task VerifyAuditSortingAsync(DbContextOptions<SataxisDbContext> options)
    {
        var instant = DateTimeOffset.Parse("2026-09-13T06:00:37Z");
        var rows = new[]
        {
            new AuditLog { Timestamp = instant.AddSeconds(1), Username = "Zulu", EventCode = "C", CorrelationId = "C", Category = "Orden", Result = "Success", IpAddress = "2001:db8::2" },
            new AuditLog { Timestamp = instant.AddSeconds(2), Username = "anonymous", Category = "Orden", Result = "Success", IpAddress = " " },
            new AuditLog { Timestamp = instant, Username = "Ana", EventCode = "A", CorrelationId = "A", Category = "Orden", Result = "Success", IpAddress = "10.0.0.20" },
            new AuditLog { Timestamp = instant, Username = "Ana", EventCode = "A", CorrelationId = "A", Category = "Orden", Result = "Success", IpAddress = "10.0.0.20" },
        };
        await using (var setup = new SataxisDbContext(options))
        {
            setup.AuditLogs.AddRange(rows);
            setup.AuditLogs.Add(new AuditLog { Timestamp = instant.AddDays(1), Category = "Orden", Result = "Failed", Username = "Ajeno" });
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(options);
        var service = new AuditLogApplicationService(new EfApplicationDataSession(db));
        foreach (var field in new[] { "timestamp", "username", "eventCode", "correlationId", "ipAddress" })
        foreach (var direction in new[] { "asc", "desc" })
        {
            var request = new AuditLogSearchRequest(1, 2, null, "Orden", "Success", null, null, null, null, null, true, field, direction);
            var first = await service.SearchAsync(request);
            var second = await service.SearchAsync(request with { Page = 2 });
            Assert.Equal(4, first.Total);
            var expected = field == "username"
                ? direction == "asc" ? new[] { rows[2], rows[3], rows[1], rows[0] } : new[] { rows[0], rows[1], rows[2], rows[3] }
                : direction == "asc" ? new[] { rows[2], rows[3], rows[0], rows[1] }
                : field == "timestamp" ? new[] { rows[1], rows[0], rows[2], rows[3] } : new[] { rows[0], rows[2], rows[3], rows[1] };
            Assert.Equal(expected.Select(x => x.Id), first.Items.Concat(second.Items).Select(x => x.Id));
            var exported = await service.ExportAsync(true, request: request);
            Assert.Equal(expected.Select(x => x.Id), exported.Select(x => x.Id));
        }
    }

    private sealed class ReportTestTimeZone : ISystemTimeZoneProvider
    {
        public Task<TimeZoneInfo> GetAsync(CancellationToken cancellationToken = default) => Task.FromResult(TimeZoneInfo.Utc);
        public Task<SystemTimeZoneDescriptor> GetDescriptorAsync(CancellationToken cancellationToken = default)
        {
            var now = DateTimeOffset.UtcNow;
            return Task.FromResult(new SystemTimeZoneDescriptor("UTC", "UTC", "UTC", "+00:00", now, now.UtcDateTime));
        }
    }

    private sealed class TestUser(bool administrator = false) : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => null;
        public string Username => "Prueba de orden";
        public IReadOnlyList<string> Roles => administrator ? new[] { SysRoleCodes.SuperAdministrator } : Array.Empty<string>();
        public string IpAddress => "";
        public string UserAgent => "";
        public string CorrelationId => "ORDEN";
        public string RequestPath => "";
        public string HttpMethod => "GET";
    }

    private static string ConnectionString(string databaseName) => new SqlConnectionStringBuilder
    {
        DataSource = "localhost", InitialCatalog = databaseName, IntegratedSecurity = true,
        Encrypt = false, ConnectTimeout = 10
    }.ConnectionString;

    private static async Task ExecuteMasterAsync(string databaseName, string sql)
    {
        if (!databaseName.StartsWith(Prefix, StringComparison.Ordinal)
            || !Guid.TryParseExact(databaseName[Prefix.Length..], "N", out _))
            throw new InvalidOperationException("La prueba sólo puede operar sobre su base temporal identificada.");
        await using var connection = new SqlConnection(ConnectionString("master"));
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = 120;
        await command.ExecuteNonQueryAsync();
    }
}
