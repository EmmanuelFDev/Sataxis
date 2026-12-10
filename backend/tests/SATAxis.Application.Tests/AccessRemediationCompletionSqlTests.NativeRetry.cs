using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationCompletionSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SqlNativeRoleTimeoutPreservesRollbackThroughCancellationWrapping()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, true);
        await ConfigureExecutableSqlTaskAsync(fixture, seed);
        await using (var setup = fixture.CreateContext())
        {
            foreach (var operation in await setup.TechnicalPermissionOperations.ToArrayAsync())
            { operation.TimeoutSeconds = 5; operation.MaxRetries = 0; }
            foreach (var operation in await setup.TechnicalRoleOperations.ToArrayAsync())
            { operation.TimeoutSeconds = 5; operation.MaxRetries = 0; }
            await setup.SaveChangesAsync();
            // ADD/DROP MEMBER tienen eventos propios dentro del grupo; ALTER_ROLE
            // por sí solo no alcanza la modificación de membresía que se está probando.
            await setup.Database.ExecuteSqlRawAsync("CREATE TRIGGER PruebaDemoraRolNativo ON DATABASE FOR DDL_ROLE_EVENTS AS BEGIN WAITFOR DELAY '00:00:07'; END;");
        }
        await using (var db = fixture.CreateContext())
        {
            var service = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), new EffectiveAccessCalculationService(db), null!);
            var result = await service.ExecuteAccessRemediationTaskByInternalIdAsync(seed.TaskId, Request(seed));
            Assert.NotNull(result);
            Assert.Equal(AccessRemediationStatuses.Failed, result.Status);
            Assert.True(AccessRemediationExecutionPolicy.HasConfirmedNoExternalEffects(result.ResultJson), result.ResultJson + " | " + result.ErrorMessage);
            Assert.True(AccessRemediationExecutionPolicy.CanRetryAutomatically(result.Status, result.ResultJson));
            using var json = JsonDocument.Parse(result.ResultJson);
            Assert.True(json.RootElement.GetProperty("externalMutationStarted").GetBoolean());
        }
        await using (var check = fixture.CreateContext())
        {
            Assert.Equal(1, await check.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM sys.database_role_members WHERE role_principal_id=DATABASE_PRINCIPAL_ID(N'rol_retorno') AND member_principal_id=DATABASE_PRINCIPAL_ID(N'cuenta_retorno')").SingleAsync());
            Assert.Equal(TechnicalAccessAssignmentStates.Present, await ObservedAsync(check, seed));
            await check.Database.ExecuteSqlRawAsync("DROP TRIGGER PruebaDemoraRolNativo ON DATABASE;");
        }
        await using (var db = fixture.CreateContext())
        {
            var service = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), new EffectiveAccessCalculationService(db), null!);
            var result = await service.ExecuteAccessRemediationTaskByInternalIdAsync(seed.TaskId, Request(seed));
            Assert.NotNull(result);
            Assert.True(result.Status == AccessRemediationStatuses.Verified, result.ResultJson + " | " + result.ErrorMessage);
        }
    }
}
