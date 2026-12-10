using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationCompletionSqlTests
{
    [Fact]
    public async Task ResourceDefinitionChangesStillInvalidateRelatedModels()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, false);
        await using var db = fixture.CreateContext();
        var permission = await db.TechnicalPermissions.SingleAsync(x => x.Id == seed.AccessId);
        var resource = await db.TechnicalAccessResources.SingleAsync(x => x.Id == permission.TechnicalAccessResourceId);
        var role = await db.TechnicalRoles.SingleAsync(x => x.TechnicalAccessResourceId == resource.Id);
        Action[] changes = [() => resource.ExternalReference = "destino-nuevo", () => resource.ExternalScope = "ambito-nuevo", () => resource.IsDeleted = true];
        foreach (var change in changes)
        {
            var permissionVersion = permission.RowVersion.ToArray();
            var roleVersion = role.RowVersion.ToArray();
            change();
            await db.SaveChangesAsync();
            await using var check = fixture.CreateContext();
            Assert.NotEqual(permissionVersion, (await check.TechnicalPermissions.SingleAsync(x => x.Id == permission.Id)).RowVersion);
            Assert.NotEqual(roleVersion, (await check.TechnicalRoles.SingleAsync(x => x.Id == role.Id)).RowVersion);
        }
    }

    [Fact]
    public async Task ResourceObservationDoesNotWaitForRelatedDefinitionReadLocks()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, false);
        await using var db = fixture.CreateContext();
        var permission = await db.TechnicalPermissions.SingleAsync(x => x.Id == seed.AccessId);
        var resource = await db.TechnicalAccessResources.SingleAsync(x => x.Id == permission.TechnicalAccessResourceId);
        var role = await db.TechnicalRoles.SingleAsync(x => x.TechnicalAccessResourceId == resource.Id);
        var permissionVersion = permission.RowVersion.ToArray();
        var roleVersion = role.RowVersion.ToArray();
        await using var blocker = new SqlConnection(db.Database.GetConnectionString());
        await blocker.OpenAsync();
        await using var transaction = (SqlTransaction)await blocker.BeginTransactionAsync(IsolationLevel.Serializable);
        await using (var command = new SqlCommand("SELECT Id FROM sataxis.TechnicalRole WITH (ROWLOCK, HOLDLOCK) WHERE TechnicalAccessResourceId=@id; SELECT Id FROM sataxis.TechnicalPermission WITH (ROWLOCK, HOLDLOCK) WHERE TechnicalAccessResourceId=@id;", blocker, transaction))
        {
            command.Parameters.AddWithValue("@id", resource.Id);
            await using var reader = await command.ExecuteReaderAsync();
            do { while (await reader.ReadAsync()) { } } while (await reader.NextResultAsync());
        }
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        await TechnicalAccessResourceIdentityPersistence.PersistAsync(db, resource, "base|recurso", "SqlDatabaseRole", null, deadline.Token);
        Assert.False(db.ChangeTracker.HasChanges());
        await transaction.RollbackAsync();
        await using var check = fixture.CreateContext();
        Assert.Equal(permissionVersion, (await check.TechnicalPermissions.SingleAsync(x => x.Id == permission.Id)).RowVersion);
        Assert.Equal(roleVersion, (await check.TechnicalRoles.SingleAsync(x => x.Id == role.Id)).RowVersion);
        Assert.Equal("base|recurso", (await check.TechnicalAccessResources.SingleAsync(x => x.Id == resource.Id)).ResolvedExternalReference);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InterruptedResourceObservationPreservesFailureAndAllowsSafeRecovery(bool role)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, role);
        await ConfigureExecutableSqlTaskAsync(fixture, seed);
        await using var db = fixture.CreateContext();
        var resourceId = await db.TechnicalPermissions.Where(x => x.Code.StartsWith("P-")).Select(x => x.TechnicalAccessResourceId).SingleAsync();
        await db.TechnicalPermissionOperations.ExecuteUpdateAsync(set => set.SetProperty(x => x.TimeoutSeconds, 5));
        await db.TechnicalRoleOperations.ExecuteUpdateAsync(set => set.SetProperty(x => x.TimeoutSeconds, 5));
        await using var blocker = new SqlConnection(db.Database.GetConnectionString());
        await blocker.OpenAsync();
        await using var transaction = await HoldResourceReadLockAsync(blocker, resourceId);
        var service = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), new EffectiveAccessCalculationService(db), null!);
        var result = await service.ExecuteAccessRemediationTaskByInternalIdAsync(seed.TaskId, Request(seed));
        Assert.NotNull(result);
        Assert.Equal(AccessRemediationStatuses.Failed, result.Status);
        Assert.Contains("La operación externa fue interrumpida.", result.ErrorMessage, StringComparison.Ordinal);
        Assert.DoesNotContain("cambios internos pendientes", result.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        using (var json = JsonDocument.Parse(result.ResultJson))
        {
            Assert.False(json.RootElement.GetProperty("externalMutationStarted").GetBoolean());
            var retryEvidence = json.RootElement.GetProperty("retryEvidence").Deserialize<AccessRetryEvidence>();
            Assert.NotNull(retryEvidence);
            Assert.True(retryEvidence.TransientFailure);
            Assert.False(retryEvidence.ExternalMutationStarted);
            Assert.False(retryEvidence.ExternalEffectPossible);
            Assert.True(retryEvidence.CanRepeatWithoutExternalResolution);
        }
        Assert.False(db.ChangeTracker.HasChanges());
        await using (var membership = new SqlCommand("SELECT COUNT(*) FROM sys.database_role_members WHERE role_principal_id=DATABASE_PRINCIPAL_ID(N'rol_retorno') AND member_principal_id=DATABASE_PRINCIPAL_ID(N'cuenta_retorno')", blocker, transaction))
            Assert.Equal(1, (int)(await membership.ExecuteScalarAsync())!);
        await transaction.RollbackAsync();
        await using (var check = fixture.CreateContext())
        {
            Assert.Equal(AccessRemediationStatuses.Failed, (await check.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId)).Status);
            Assert.Single(await check.AutomatedRemediationRuns.Where(x => x.AccessRemediationTaskId == seed.TaskId).ToArrayAsync());
            Assert.Equal("", (await check.TechnicalAccessResources.SingleAsync(x => x.Id == resourceId)).ResolvedExternalReference);
        }
        var recovered = await service.ExecuteAccessRemediationTaskByInternalIdAsync(seed.TaskId, Request(seed));
        Assert.NotNull(recovered);
        Assert.True(recovered.Status == AccessRemediationStatuses.Verified, recovered.ResultJson + " | " + recovered.ErrorMessage);
        await using var final = fixture.CreateContext();
        Assert.Equal(2, await final.AutomatedRemediationRuns.CountAsync(x => x.AccessRemediationTaskId == seed.TaskId));
        await using var verify = new SqlCommand("SELECT COUNT(*) FROM sys.database_role_members WHERE role_principal_id=DATABASE_PRINCIPAL_ID(N'rol_retorno') AND member_principal_id=DATABASE_PRINCIPAL_ID(N'cuenta_retorno')", blocker);
        Assert.Equal(0, (int)(await verify.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task InterruptedResourceObservationPreservesUnrelatedPendingEdits()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, false);
        await using var db = fixture.CreateContext();
        var task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
        var permission = await db.TechnicalPermissions.SingleAsync(x => x.Id == seed.AccessId);
        var resource = await db.TechnicalAccessResources.SingleAsync(x => x.Id == permission.TechnicalAccessResourceId);
        var platform = await db.TechnicalPlatforms.SingleAsync();
        var originalName = platform.Name;
        platform.Name = "Borrador ajeno que debe conservarse";
        await using var blocker = new SqlConnection(db.Database.GetConnectionString());
        await blocker.OpenAsync();
        await using var transaction = await HoldResourceReadLockAsync(blocker, resource.Id);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => TechnicalAccessResourceIdentityPersistence.PersistAsync(
            db, resource, "base|recurso", "SqlDatabaseRole", null, deadline.Token));
        Assert.Equal("", resource.ResolvedExternalReference);
        Assert.Equal(EntityState.Unchanged, db.Entry(resource).State);
        Assert.Equal("Borrador ajeno que debe conservarse", platform.Name);
        Assert.Equal(EntityState.Modified, db.Entry(platform).State);
        var completion = new AccessImpactService.AccessRemediationCompletion(
            AccessImpactService.CompletionAuthority(task), seed.AccountId, (_, _) => Task.CompletedTask);
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db).PersistAccessRemediationCompletionAsync(
            seed.TaskId, completion, Request(seed), Owner(seed), CreateRun));
        Assert.Contains("cambios internos pendientes", failure.Message);
        await transaction.RollbackAsync();
        await using var check = fixture.CreateContext();
        Assert.Equal(originalName, (await check.TechnicalPlatforms.SingleAsync()).Name);
        Assert.Equal("", (await check.TechnicalAccessResources.SingleAsync(x => x.Id == resource.Id)).ResolvedExternalReference);
    }

    private static async Task<SqlTransaction> HoldResourceReadLockAsync(SqlConnection connection, long resourceId)
    {
        var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable);
        await using var command = new SqlCommand("SELECT Id FROM sataxis.TechnicalAccessResource WITH (ROWLOCK, HOLDLOCK) WHERE Id=@id", connection, transaction);
        command.Parameters.AddWithValue("@id", resourceId);
        await command.ExecuteScalarAsync();
        return transaction;
    }
}
