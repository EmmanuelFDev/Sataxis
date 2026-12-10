using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task AgileAssignmentActivationPersistsAllSourcesAndRollsBackOnReconciliationFailureSql()
    {
        const string prefix = "SATAxisDemoOriginTest_";
        var databaseName = prefix + Guid.NewGuid().ToString("N");
        var connection = new SqlConnectionStringBuilder
        {
            DataSource = "localhost", InitialCatalog = databaseName, IntegratedSecurity = true,
            Encrypt = false, ConnectTimeout = 10
        }.ConnectionString;
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer(connection, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema))
            .Options;
        try
        {
            await using var fixture = await TestFixture.CreateAsync(databaseOptions: options);
            await fixture.TestData.LoadAsync("Prueba SQL de activación Agile y fuentes completas");
            var db = fixture.Db;
            var account = await db.Accounts.SingleAsync(x => x.Username == "macosta_pr1" && x.Source == "Active Directory");
            var personId = account.PersonId!.Value;
            var sharedPermission = await db.TechnicalPermissions.SingleAsync(x => x.Code == "AD - 452_Intranet");
            var exclusivePermission = await db.TechnicalPermissions.SingleAsync(x => x.Code == "AD - TRNN_PTCAJE");
            var permissionIds = new[] { sharedPermission.Id, exclusivePermission.Id };
            foreach (var permissionId in permissionIds)
                await EnsureScenarioRecipientAsync(db, account.Id, permissionId);
            db.SystemParameters.Add(Parameter(WorkerDispatchParameterKeys.TechnicalAccessChange, WorkerDispatchModes.Manual));
            var chapter = new AgileChapter { Code = "ACTIVATION-CHAPTER", Name = "Chapter temporal", Status = "Activo" };
            var role = new AgileRole { Code = "ACTIVATION-ROLE", Name = "Rol temporal", Status = "Activo" };
            db.AddRange(chapter, role);
            await db.SaveChangesAsync();
            var configuration = new AgileStructureRoleConfiguration
            {
                StructureType = "Chapter", ChapterId = chapter.Id, AgileRoleId = role.Id, Status = "Activo"
            };
            var assignment = new PersonAgileRoleAssignment
            {
                PersonId = personId, StructureType = "Chapter", ChapterId = chapter.Id, AgileRoleId = role.Id,
                Status = "Pendiente de aprobación", AssignmentMode = "Permanente"
            };
            db.AddRange(configuration, assignment);
            await db.SaveChangesAsync();
            foreach (var permissionId in permissionIds)
                db.AgileStructureRoleTechnicalPermissions.Add(new AgileStructureRoleTechnicalPermission
                {
                    AgileStructureRoleConfigurationId = configuration.Id, TechnicalPermissionId = permissionId
                });
            await db.SaveChangesAsync();
            // La activación usa la misma propuesta y evidencia que la API, sin inventar autoridad en el fixture.
            var admin = await db.SysUsers.AsNoTracking().SingleAsync(x => x.Username == "admin");
            var actor = new TestCurrentSysUserService { SysUserId = admin.Id, SysUserPublicId = admin.PublicId };
            var prepared = await SATAxis.Infrastructure.Persistence.SataxisEfTransaction.ExecuteAsync(db,
                ct => AgileAssignmentLifecycleRegistration.PrepareAsync(db,
                    new AccessChangeTaskApplicationService(db, actor, audit: new NullAuditWriter()),
                    assignment, false, "Activación de prueba", ct), default, System.Data.IsolationLevel.Serializable);
            var queue = await db.ExecutionQueueItems.SingleAsync(x => x.Id == prepared.InternalId);
            queue.Status = "Running"; queue.Attempts = 1; queue.LockedByWorkerName = "PruebaActivacion";
            queue.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10);
            await db.SaveChangesAsync();
            var payload = queue.PayloadJson;
            var reason = OperationReasonContextStorage.ReadReason(payload);
            var reasonContext = OperationReasonContextStorage.ReadReused(payload, queue.PublicId)!;
            var initialTaskIds = await db.AccessRemediationTasks.Select(x => x.Id).ToArrayAsync();

            // La falla ocurre durante el cálculo, después de activar dentro de la transacción.
            // Deben revertirse tanto el estado como las fuentes y tareas técnicas.
            var failingRecipients = new ApplicationConnectorAccountRecipientAccessService(db, new FailingScopeCalculation(),
                new AccessGovernancePolicyService(db), new NullAuditWriter());
            var failingImpact = new AccessImpactService(db, new NullAuditWriter(), new EffectiveAccessCalculationService(db),
                new PassThroughSecretProtector(), failingRecipients);
            await Assert.ThrowsAsync<InvalidOperationException>(() => failingImpact.ApplyPersonAgileRoleAssignmentByInternalIdAsync(
                assignment.Id, new AccessImpactRequest(true, false, reason, InternalOriginExecutionQueueItemId: queue.Id,
                    InternalOperationReasonContext: reasonContext)));
            await using (var verification = new SataxisDbContext(options))
            {
                Assert.Equal("Pendiente de aprobación", (await verification.PersonAgileRoleAssignments.SingleAsync(x => x.Id == assignment.Id)).Status);
                Assert.False(await verification.AccessRemediationTasks.AnyAsync(x => !initialTaskIds.Contains(x.Id)));
                Assert.False(await verification.AccountTechnicalPermissionAssignmentSources.AnyAsync(x =>
                    x.SourceType == "PersonAgileRoleAssignment" && x.SourceReference == assignment.Id.ToString()));
            }
            db.ChangeTracker.Clear();
            var recipients = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
                new AccessGovernancePolicyService(db), new NullAuditWriter(), new ExecutionQueueService(db));
            var impact = new AccessImpactService(db, new NullAuditWriter(), new EffectiveAccessCalculationService(db),
                new PassThroughSecretProtector(), recipients);
            var handler = new AccessImpactQueueJobHandler(impact, new AccessImpactPopulationQuery(db), null!, null!, null!, null!, null!);
            await using var services = CreateReconciliationRuntimeServices(options);
            await using var runtime = CreateReconciliationRuntime(services, queue.Id, queue.LockedByWorkerName);
            var context = new ExecutionQueueJobContext((await new ExecutionQueueService(db).GetByInternalIdAsync(queue.Id))!,
                QueuePayload.Parse(payload), runtime);
            await handler.HandleAsync(context, default);

            await using (var verification = new SataxisDbContext(options))
            {
                var applied = await verification.PersonAgileRoleAssignments.SingleAsync(x => x.Id == assignment.Id);
                Assert.Equal("Activo", applied.Status);
                Assert.Equal(2, applied.DerivedTechnicalPermissionCount);
                var sources = await verification.AccountTechnicalPermissionAssignmentSources
                    .Where(x => !x.IsDeleted && x.Status == "Active")
                    .Join(verification.AccountTechnicalPermissionAssignments.Where(x => x.AccountId == account.Id),
                        source => source.AccountTechnicalPermissionAssignmentId, access => access.Id,
                        (source, access) => new { access.TechnicalPermissionId, source.SourceType, source.SourceReference })
                    .ToArrayAsync();
                Assert.Contains(sources, x => x.TechnicalPermissionId == sharedPermission.Id && x.SourceType == "PersonOrganizationalAssignment");
                foreach (var permissionId in permissionIds)
                    Assert.Contains(sources, x => x.TechnicalPermissionId == permissionId
                        && x.SourceType == "PersonAgileRoleAssignment" && x.SourceReference == assignment.Id.ToString());
                var tasks = await verification.AccessRemediationTasks.Where(x => !initialTaskIds.Contains(x.Id)
                    && x.TechnicalPermissionId.HasValue).ToArrayAsync();
                Assert.Equal(permissionIds.OrderBy(x => x), tasks.Select(x => x.TechnicalPermissionId!.Value).OrderBy(x => x));
                Assert.All(tasks, task => Assert.Contains("PersonAgileRoleAssignment", task.AssignmentSourcesSnapshotJson, StringComparison.Ordinal));
                Assert.False(await verification.AccessRemediationTasks.AnyAsync(x => !initialTaskIds.Contains(x.Id) && x.TechnicalRoleId.HasValue));
                Assert.False(await verification.AccountTechnicalPermissionAssignments.AnyAsync(x => x.AccountId == account.Id && x.ObservedState == "Present"));
            }

            // Repetir no crea tareas nuevas, pero las dos justificaciones siguen vigentes.
            db.ChangeTracker.Clear();
            var taskIdsBeforeRepeat = await db.AccessRemediationTasks.Select(x => x.Id).ToArrayAsync();
            await impact.ApplyPersonAgileRoleAssignmentByInternalIdAsync(assignment.Id,
                new AccessImpactRequest(true, false, reason, InternalOriginExecutionQueueItemId: queue.Id,
                    InternalOperationReasonContext: reasonContext));
            await using (var verification = new SataxisDbContext(options))
            {
                Assert.False(await verification.AccessRemediationTasks.AnyAsync(x => !taskIdsBeforeRepeat.Contains(x.Id)));
                Assert.Equal(2, (await verification.PersonAgileRoleAssignments.SingleAsync(x => x.Id == assignment.Id)).DerivedTechnicalPermissionCount);
            }

            // Un cambio poblacional de composición debe refrescar el contador sin volver a dar de alta la asignación.
            db.ChangeTracker.Clear();
            var exclusiveLink = await db.AgileStructureRoleTechnicalPermissions.SingleAsync(x =>
                x.AgileStructureRoleConfigurationId == configuration.Id && x.TechnicalPermissionId == exclusivePermission.Id);
            db.Remove(exclusiveLink);
            await db.SaveChangesAsync();
            await recipients.SynchronizePolicyAccountsByInternalIdAsync(personId, "Retiro del permiso exclusivo",
                reconciliationScope: new PolicyAccessReconciliationScope([], [], permissionIds));
            await using (var verification = new SataxisDbContext(options))
            {
                Assert.Equal(1, (await verification.PersonAgileRoleAssignments.SingleAsync(x => x.Id == assignment.Id)).DerivedTechnicalPermissionCount);
                Assert.Contains(await verification.AccountTechnicalPermissionAssignmentSources.Where(x =>
                    x.SourceType == "PersonAgileRoleAssignment" && x.SourceReference == assignment.Id.ToString()).ToArrayAsync(),
                    x => x.Status == "Closed");
            }
        }
        finally
        {
            if (!databaseName.StartsWith(prefix, StringComparison.Ordinal)
                || !Guid.TryParseExact(databaseName[prefix.Length..], "N", out _))
                throw new InvalidOperationException("El nombre de la base temporal de prueba no es seguro.");
            await using var cleanup = new SataxisDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }
}
