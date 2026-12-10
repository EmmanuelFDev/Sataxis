using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationCompletionSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SquadValidityRevokesAndRestoresOnlyItsPhysicalSqlAccess()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, role: false, reserveQueue: false);
        await ConfigureExecutableSqlTaskAsync(fixture, seed);
        await using var db = fixture.CreateContext();
        var originalTask = await db.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
        originalTask.IsDeleted = true;
        var personId = originalTask.PersonId!.Value;
        db.Add(new SystemParameter
        {
            Key = WorkerDispatchParameterKeys.ForGroup(WorkerDispatchGroups.TechnicalAccessChange),
            Value = WorkerDispatchModes.AutomaticAfterApproval
        });
        db.Add(new TechnicalPermissionOperation
        {
            TechnicalPermissionId = seed.AccessId,
            OperationType = TechnicalPermissionOperationTypes.Grant,
            ExecutionMode = "Automatic"
        });
        var tribe = new AgileTribe { Code = "TR-SQL", Name = "Tribe de prueba" };
        var role = new AgileRole { Code = "AR-SQL", Name = "Rol Agile de prueba" };
        db.AddRange(tribe, role);
        await db.SaveChangesAsync();
        var end = DateTimeOffset.UtcNow.AddMinutes(-2);
        var squad = new AgileSquad { Code = "SQ-SQL", Name = "Squad de prueba", TribeId = tribe.Id, EndDate = end };
        db.Add(squad);
        await db.SaveChangesAsync();
        var configuration = new AgileStructureRoleConfiguration
        {
            StructureType = "Squad", SquadId = squad.Id, AgileRoleId = role.Id
        };
        var assignment = new PersonAgileRoleAssignment
        {
            PersonId = personId, StructureType = "Squad", SquadId = squad.Id, AgileRoleId = role.Id,
            AssignmentMode = "Permanente", Status = "Activo"
        };
        db.AddRange(configuration, assignment);
        await db.SaveChangesAsync();
        db.Add(new AgileStructureRoleTechnicalPermission
        {
            AgileStructureRoleConfigurationId = configuration.Id, TechnicalPermissionId = seed.AccessId
        });
        await db.SaveChangesAsync();
        // SaveChanges registra la fecha real. El fixture ubica las dos filas antes del vencimiento simulado.
        var registeredAt = end.AddHours(-1);
        await db.AgileStructureRoleConfigurations.Where(x => x.Id == configuration.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.CreatedAt, registeredAt));
        await db.PersonAgileRoleAssignments.Where(x => x.Id == assignment.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.CreatedAt, registeredAt));
        await db.Database.ExecuteSqlRawAsync("CREATE ROLE [rol_ajeno]; ALTER ROLE [rol_ajeno] ADD MEMBER [cuenta_retorno];");

        async Task AssertMembershipAsync(bool targetPresent)
        {
            await using var sql = new SqlConnection(db.Database.GetConnectionString());
            await sql.OpenAsync();
            await using var query = new SqlCommand("""
SELECT roles.name
FROM sys.database_role_members membership
JOIN sys.database_principals roles ON roles.principal_id=membership.role_principal_id
WHERE membership.member_principal_id=DATABASE_PRINCIPAL_ID(N'cuenta_retorno')
  AND roles.name IN (N'rol_retorno',N'rol_ajeno')
ORDER BY roles.name;
""", sql);
            await using var reader = await query.ExecuteReaderAsync();
            var memberships = new List<string>();
            while (await reader.ReadAsync()) memberships.Add(reader.GetString(0));
            Assert.Equal(targetPresent ? ["rol_ajeno", "rol_retorno"] : new[] { "rol_ajeno" }, memberships);
        }

        async Task RunNextAsync(string jobType, string? source = null)
        {
            await using var workerDb = fixture.CreateContext();
            var queue = new ExecutionQueueService(workerDb);
            var audit = PartialUpdateSqlFixture.Audit(workerDb);
            var calculation = new EffectiveAccessCalculationService(workerDb);
            var recipients = new ApplicationConnectorAccountRecipientAccessService(workerDb, calculation,
                new AccessGovernancePolicyService(workerDb), audit, queue);
            var impact = new AccessImpactService(workerDb, audit, calculation, null!, recipients);
            var handler = new AccessImpactQueueJobHandler(impact, null!, null!, null!, null!, null!, null!, executionQueue: queue);
            var item = await queue.ClaimNextAsync("worker-prueba", TimeSpan.FromMinutes(1));
            if (item is null)
            {
                var jobs = await workerDb.ExecutionQueueItems.AsNoTracking().OrderBy(x => x.Id)
                    .Select(x => new { x.JobType, x.RequestSource, x.Status, x.ProgressMessage, x.WaitingReasonCode, x.ResultJson })
                    .ToArrayAsync();
                var remediations = await workerDb.AccessRemediationTasks.AsNoTracking()
                    .Select(x => new { x.RemediationType, x.Status, x.Comment }).ToArrayAsync();
                Assert.Fail($"No se reservó {jobType}. Cola: {System.Text.Json.JsonSerializer.Serialize(jobs)}. "
                    + $"Operaciones: {System.Text.Json.JsonSerializer.Serialize(remediations)}");
            }
            Assert.NotNull(item);
            Assert.Equal(jobType, item.JobType);
            if (source is not null) Assert.Equal(source, item.RequestSource);
            var dispatcher = new ExecutionQueueJobDispatcher([handler], new ExecutionFailureClassifier(),
                NullLogger<ExecutionQueueJobDispatcher>.Instance);
            var result = await dispatcher.ProcessAsync(item, new SapSqlRuntime(fixture, item.Id), default);
            Assert.True(result.Success, result.ErrorMessage + " " + result.TechnicalDetails);
            // El Worker cierra en otro contexto después de publicar progreso y resultados.
            await using var completionDb = fixture.CreateContext();
            Assert.NotNull(await new ExecutionQueueService(completionDb)
                .CompleteOwnedByInternalIdAsync(item.Id, "worker-prueba", result));
        }

        await AssertMembershipAsync(targetPresent: true);
        var calendar = new AgileExpirationService(db);
        await calendar.DiscoverDueAsync(DateTimeOffset.UtcNow);
        await RunNextAsync(ExecutionQueueTypes.AccessModelReconciliation, "SATAxis.AgileExpiration");
        await RunNextAsync(ExecutionQueueTypes.AccessModelPersonReconciliation);
        await RunNextAsync(ExecutionQueueTypes.AccessRemediationExecution);
        await AssertMembershipAsync(targetPresent: false);

        // En la segunda fase el calendario ya contiene un nuevo tramo. No hay esperas de reloj.
        squad.StartDate = DateTimeOffset.UtcNow.AddSeconds(-1);
        squad.EndDate = squad.StartDate.Value.AddHours(1);
        await db.SaveChangesAsync();
        await calendar.DiscoverDueAsync(DateTimeOffset.UtcNow);
        await RunNextAsync(ExecutionQueueTypes.AccessModelReconciliation, "SATAxis.AgileValidity");
        await RunNextAsync(ExecutionQueueTypes.AccessModelPersonReconciliation);
        await RunNextAsync(ExecutionQueueTypes.AccessRemediationExecution);
        await AssertMembershipAsync(targetPresent: true);

        await using var verify = fixture.CreateContext();
        var saved = await verify.PersonAgileRoleAssignments.AsNoTracking().SingleAsync();
        Assert.Equal("Activo", saved.Status);
        Assert.Equal("Permanente", saved.AssignmentMode);
        Assert.Null(saved.EndDate);
    }
}
