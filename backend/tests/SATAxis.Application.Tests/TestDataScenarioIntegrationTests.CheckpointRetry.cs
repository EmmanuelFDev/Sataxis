using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    [LiveSqlServerTheory]
    [Trait("Category", "LiveConnector")]
    [InlineData("default", "DemoDataManifest")]
    [InlineData("Demo", "TestData.Demo.Manifest")]
    public async Task ScenarioCheckpointFailureRequiresWholeLoadRetryWithoutReinsertingSavedParentsSql(string set, string manifestKey)
    {
        const string prefix = "SATAxisDemoOriginTest_";
        var databaseName = prefix + Guid.NewGuid().ToString("N");
        var connectionString = new SqlConnectionStringBuilder
        {
            DataSource = "localhost", InitialCatalog = databaseName,
            IntegratedSecurity = true, Encrypt = false, ConnectTimeout = 10,
            MultipleActiveResultSets = false
        }.ConnectionString;
        var fault = new ScenarioCheckpointDeadlockInterceptor(manifestKey);
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer(connectionString, sql => sql.CommandTimeout(120)
                .EnableRetryOnFailure(1, TimeSpan.Zero, null)
                .MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema))
            .AddInterceptors(fault).Options;
        try
        {
            await using var fixture = await TestFixture.CreateAsync(databaseOptions: options, includeDemo: true);
            var failure = await Record.ExceptionAsync(() => fixture.TestData.LoadAsync(
                "Carga SQL con bloqueo inducido después de persistir las fuentes de acceso", setIdentifier: set));
            var blockerFailure = await Record.ExceptionAsync(fault.WaitForReleaseAsync);
            Assert.True(fault.Injected);
            Assert.NotNull(failure);
            var descriptor = new ExecutionFailureClassifier().Classify(failure);
            Assert.Equal("SQL_TRANSIENT_1205", descriptor.ErrorCode);
            Assert.True(descriptor.Retryable);
            Assert.Null(blockerFailure);

            // El checkpoint fallido debe revertir sus filas, sin volver a agregar el
            // grafo de padres cuyas claves ya habían sido materializadas por EF.
            int persistedParents;
            Guid selectedConnectionId;
            await using (var verification = new SataxisDbContext(options))
            {
                Assert.Empty(await verification.AccountTechnicalPermissionAssignmentSources.ToListAsync());
                Assert.NotEmpty(await verification.AccountTechnicalPermissionAssignments.ToListAsync());
                persistedParents = await verification.AccountTechnicalPermissionAssignments.CountAsync();
                selectedConnectionId = await verification.TechnicalConnections.Where(x => x.Code == "AD_NOVA_CONNECTION")
                    .Select(x => x.PublicId).SingleAsync();
                var selection = await verification.SystemParameters.SingleOrDefaultAsync(x => x.Key == ExternalDirectoryConfiguration.ConnectionKey);
                if (selection is null)
                    verification.Add(Parameter(ExternalDirectoryConfiguration.ConnectionKey, selectedConnectionId.ToString()));
                else
                    selection.Value = selectedConnectionId.ToString();
                await verification.SaveChangesAsync();
            }

            var selectedFailure = await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.TestData.LoadAsync(
                "La recuperación debe conservar la Conexión seleccionada por el Directorio", setIdentifier: set));
            Assert.Contains("seleccionada", selectedFailure.GetBaseException().Message, StringComparison.OrdinalIgnoreCase);
            await using (var verification = new SataxisDbContext(options))
            {
                Assert.Equal(persistedParents, await verification.AccountTechnicalPermissionAssignments.CountAsync());
                Assert.True(await verification.TechnicalConnections.AnyAsync(x => x.PublicId == selectedConnectionId));
                var selection = await verification.SystemParameters.SingleAsync(x => x.Key == ExternalDirectoryConfiguration.ConnectionKey);
                Assert.Equal(selectedConnectionId.ToString(), selection.Value);
                selection.Value = string.Empty;
                await verification.SaveChangesAsync();
            }
            var loaded = await fixture.TestData.LoadAsync("Reintento completo de la carga SQL interrumpida", setIdentifier: set);
            Assert.True(loaded.IsLoaded);
            await using (var verification = new SataxisDbContext(options))
            {
                var sources = await verification.AccountTechnicalPermissionAssignmentSources.ToListAsync();
                Assert.NotEmpty(sources);
                Assert.Equal(sources.Count, sources.Select(x => (x.AccountTechnicalPermissionAssignmentId,
                    x.SourceCategory, x.SourceType, x.SourceReference, x.RequestedTechnicalRoleId)).Distinct().Count());
                Assert.NotEmpty(await verification.PersonAgileRoleAssignments.ToListAsync());
                Assert.Empty(await verification.CertificationCampaigns.ToListAsync());
            }
            var repeated = await fixture.TestData.LoadAsync("Repetición idempotente tras el reintento SQL", setIdentifier: set);
            Assert.True(repeated.IsLoaded);
            Assert.Equal(loaded.People, repeated.People);
            Assert.Equal(loaded.BusinessApplications, repeated.BusinessApplications);
        }
        finally
        {
            // Su error ya se comprueba en el cuerpo. No reemplazar una aserción
            // previa ni impedir la limpieza al esperar nuevamente ese auxiliar.
            await Record.ExceptionAsync(fault.WaitForReleaseAsync);
            if (!databaseName.StartsWith(prefix, StringComparison.Ordinal)
                || !Guid.TryParseExact(databaseName[prefix.Length..], "N", out _))
                throw new InvalidOperationException("La limpieza sólo admite la base temporal de esta prueba.");
            await using var cleanup = new SataxisDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }

    private sealed class ScenarioCheckpointDeadlockInterceptor : DbCommandInterceptor
    {
        private readonly string _manifestKey;
        public ScenarioCheckpointDeadlockInterceptor(string manifestKey) => _manifestKey = manifestKey;
        public bool Injected { get; private set; }
        private Task? _blocker;

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (!Injected && command.CommandText.Contains("UPDATE", StringComparison.OrdinalIgnoreCase)
                && command.CommandText.Contains("SystemParameter", StringComparison.Ordinal)
                && eventData.Context?.ChangeTracker.Entries<AccountTechnicalPermissionAssignmentSource>()
                    .Any(x => x.State == EntityState.Unchanged && x.Entity.Id > 0) == true)
            {
                Injected = true;
                var context = eventData.Context!;
                var sourceId = context.ChangeTracker.Entries<AccountTechnicalPermissionAssignmentSource>()
                    .First(x => x.State == EntityState.Unchanged && x.Entity.Id > 0).Entity.Id;
                var parameterType = context.Model.FindEntityType(typeof(SystemParameter))!;
                var sourceType = context.Model.FindEntityType(typeof(AccountTechnicalPermissionAssignmentSource))!;
                var parameterTable = $"[{parameterType.GetSchema()}].[{parameterType.GetTableName()}]";
                var sourceTable = $"[{sourceType.GetSchema()}].[{sourceType.GetTableName()}]";
                await using (var priority = command.Connection!.CreateCommand())
                {
                    priority.Transaction = command.Transaction;
                    priority.CommandText = "SET DEADLOCK_PRIORITY LOW;";
                    await priority.ExecuteNonQueryAsync(cancellationToken);
                }
                var connection = new SqlConnection(command.Connection!.ConnectionString);
                await connection.OpenAsync(cancellationToken);
                var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken);
                try
                {
                    await using var lockCommand = connection.CreateCommand();
                    lockCommand.Transaction = transaction;
                    lockCommand.CommandTimeout = 30;
                    // Comando independiente y sin parámetros: la prioridad debe
                    // quedar en la sesión también durante el UPDATE posterior.
                    lockCommand.CommandText = "SET DEADLOCK_PRIORITY HIGH;";
                    await lockCommand.ExecuteNonQueryAsync(cancellationToken);
                    lockCommand.CommandText = "UPDATE " + parameterTable
                        + " SET [Value] = [Value] WHERE [Key] = @manifestKey;";
                    lockCommand.Parameters.AddWithValue("@manifestKey", _manifestKey);
                    await lockCommand.ExecuteNonQueryAsync(cancellationToken);
                    // La segunda transacción retiene el manifiesto y espera la fila
                    // insertada por la primera. La primera espera el manifiesto:
                    // SQL Server elige esa primera transacción como víctima 1205.
                    _blocker = WaitAndReleaseAsync(connection, transaction, sourceTable, sourceId);
                }
                catch
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                    await transaction.DisposeAsync();
                    await connection.DisposeAsync();
                    throw;
                }
            }
            return result;
        }

        public Task WaitForReleaseAsync() => _blocker ?? Task.CompletedTask;

        private static async Task WaitAndReleaseAsync(SqlConnection connection, SqlTransaction transaction,
            string sourceTable, long sourceId)
        {
            await using (connection)
            await using (transaction)
            {
                try
                {
                    await using var readCommand = connection.CreateCommand();
                    readCommand.Transaction = transaction;
                    readCommand.CommandTimeout = 30;
                    readCommand.CommandText = "UPDATE " + sourceTable
                        + " SET [Reason] = [Reason] WHERE [Id] = @sourceId;";
                    readCommand.Parameters.AddWithValue("@sourceId", sourceId);
                    await readCommand.ExecuteNonQueryAsync();
                }
                finally
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                }
            }
        }
    }
}
