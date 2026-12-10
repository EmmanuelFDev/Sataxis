using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using Xunit;
using Xunit.Abstractions;

namespace SATAxis.Application.Tests;

public sealed class ExecutionQueueTraceSqlTests(ITestOutputHelper output)
{
    private const string Prefix = "SATAxisQueueTraceTest_";

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task TenThousandRelatedJobsKeepTheSpanishOrderAcrossPages()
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
            Guid rootPublicId;
            Guid lexicalRootPublicId;
            Guid[] lexicalExpected;
            var grants = new List<Guid>();
            await using (var db = new SataxisDbContext(options))
            {
                var lifecycle = new DatabaseLifecycleService(db, null!, new ConfigurationBuilder().Build(),
                    NullLogger<DatabaseLifecycleService>.Instance);
                await lifecycle.EnsureSchemaAsync();
                var root = new ExecutionQueueItem { JobType = "Traza de volumen", Status = "Completed" };
                db.ExecutionQueueItems.Add(root);
                await db.SaveChangesAsync();
                rootPublicId = root.PublicId;
                for (var batch = 0; batch < 20; batch++)
                {
                    var rows = Enumerable.Range(batch * 500, 500).Select(index => new ExecutionQueueItem
                    {
                        JobType = index % 2 == 0 ? "GrantPermission" : "RevokePermission",
                        ParentExecutionQueueItemId = root.Id,
                        Status = "Completed"
                    }).ToArray();
                    db.ExecutionQueueItems.AddRange(rows);
                    await db.SaveChangesAsync();
                    grants.AddRange(rows.Where(row => row.JobType == "GrantPermission").Select(row => row.PublicId));
                    db.ChangeTracker.Clear();
                }
                var lexicalRoot = new ExecutionQueueItem { JobType = "Traza de orden cultural", Status = "Completed" };
                db.ExecutionQueueItems.Add(lexicalRoot);
                await db.SaveChangesAsync();
                lexicalRootPublicId = lexicalRoot.PublicId;
                var lexicalRows = new[] { "Árbol", "Arbol", "GrantPermission", "grantpermission" }
                    .Select(type => new ExecutionQueueItem
                    {
                        JobType = type, ParentExecutionQueueItemId = lexicalRoot.Id, Status = "Completed"
                    }).ToArray();
                db.ExecutionQueueItems.AddRange(lexicalRows);
                await db.SaveChangesAsync();
                lexicalExpected = lexicalRows.Where(row => row.JobType == "GrantPermission").Select(row => row.PublicId)
                    .Concat(lexicalRows.Where(row => row.JobType is "Árbol" or "Arbol")
                        .OrderBy(row => row.Id).Select(row => row.PublicId))
                    .Concat(lexicalRows.Where(row => row.JobType == "grantpermission").Select(row => row.PublicId))
                    .ToArray();
            }
            var commands = new List<string>();
            var observedOptions = new DbContextOptionsBuilder<SataxisDbContext>()
                .UseSqlServer(connectionString, sql => sql.CommandTimeout(120)
                    .MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema))
                .LogTo(commands.Add)
                .Options;
            await using (var db = new SataxisDbContext(observedOptions))
            {
                var trace = new ExecutionQueueTraceService(db);
                var first = (await trace.GetAsync(rootPublicId, "jobs", pageSize: 20, sortBy: "label", sortDir: "asc"))!;
                var second = (await trace.GetAsync(rootPublicId, "jobs", page: 2, pageSize: 20, sortBy: "label", sortDir: "asc"))!;
                Assert.Equal(10_000, first.Relations.Total);
                Assert.Equal(10_000, first.Summary.JobCount);
                Assert.Equal(grants.Take(40), first.Relations.Items.Concat(second.Relations.Items).Select(item => item.Id));
                Assert.All(first.Relations.Items, item => Assert.Equal("Trabajo derivado", item.Relationship));
                var lexical = (await trace.GetAsync(lexicalRootPublicId, "jobs", pageSize: 20,
                    sortBy: "label", sortDir: "asc"))!;
                Assert.Equal(lexicalExpected, lexical.Relations.Items.Select(item => item.Id));
            }
            Assert.Contains(commands, command => command.Contains("OFFSET", StringComparison.OrdinalIgnoreCase)
                && command.Contains("FETCH NEXT", StringComparison.OrdinalIgnoreCase));
            output.WriteLine("La traza SQL de 10.000 trabajos conservó orden y páginas de 20 con OFFSET/FETCH en el servidor.");
        }
        finally
        {
            if (created)
            {
                using var pool = new SqlConnection(connectionString);
                SqlConnection.ClearPool(pool);
                await ExecuteMasterAsync(databaseName,
                    $"ALTER DATABASE [{databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{databaseName}]");
                output.WriteLine("Se eliminó únicamente la base temporal de la prueba de paginación de trazabilidad.");
            }
        }
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task InitialMigrationAndTraceQueriesWorkOnAnIsolatedSqlDatabase()
    {
        var databaseName = Prefix + Guid.NewGuid().ToString("N");
        var connectionString = ConnectionString(databaseName);
        var created = false;
        try
        {
            await ExecuteMasterAsync(databaseName, $"CREATE DATABASE [{databaseName}]");
            created = true;
            await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
                .UseSqlServer(connectionString, options => options.CommandTimeout(120)
                    .MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema)).Options);
            // Ejecuta el esquema inicial versionado; no sólo EnsureCreated del modelo en memoria.
            var lifecycle = new DatabaseLifecycleService(db, null!, new ConfigurationBuilder().Build(),
                NullLogger<DatabaseLifecycleService>.Instance);
            await lifecycle.EnsureSchemaAsync();
            var first = new ExecutionQueueItem { JobType = "Cambio de prueba", Status = "Completed" };
            var second = new ExecutionQueueItem { JobType = "Otro cambio de prueba", Status = "Completed" };
            db.ExecutionQueueItems.AddRange(first, second);
            var task = new AccessRemediationTask { TaskNumber = "TRAZA-1",
                RemediationType = "GovernedAccountResolveOrLink", Status = "PendingExecution" };
            db.AccessRemediationTasks.Add(task);
            await db.SaveChangesAsync();
            await AccessRemediationTaskOriginRecorder.RecordAsync(db, task, first.Id, default);
            await AccessRemediationTaskOriginRecorder.RecordAsync(db, task, first.Id, default);
            await AccessRemediationTaskOriginRecorder.RecordAsync(db, task, second.Id, default);
            Assert.Equal(2, await db.Set<AccessRemediationTaskOrigin>().CountAsync());
            var child = new ExecutionQueueItem { JobType = "AccessRemediationExecution",
                EntityType = nameof(AccessRemediationTask), EntityId = task.Id,
                ParentExecutionQueueItemId = first.Id, Status = "Paused" };
            db.ExecutionQueueItems.Add(child);
            await db.SaveChangesAsync();
            var trace = new ExecutionQueueTraceService(db);
            foreach (var section in new[] { "tasks", "jobs", "origins" })
            {
                var page = Assert.IsType<ExecutionQueueTracePage>(await trace.GetAsync(first.PublicId, section));
                Assert.Equal(1, page.Relations.Total);
                Assert.Single(page.Relations.Items);
                Assert.Equal(1, page.Summary.IdentityTaskStatuses["PendingExecution"]);
                Assert.Empty(page.Summary.AccessTaskStatuses);
                Assert.Equal(1, page.Summary.JobStatuses["Paused"]);
            }
            var failedTask = new AccessRemediationTask { TaskNumber = "TRAZA-2",
                RemediationType = "GovernedAccountResolveOrLink", Status = "Failed" };
            db.AccessRemediationTasks.Add(failedTask);
            await db.SaveChangesAsync();
            await AccessRemediationTaskOriginRecorder.RecordAsync(db, failedTask, first.Id, default);
            task.IsDeleted = true;
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            var ascendingStatuses = (await trace.GetAsync(first.PublicId, "tasks", sortBy: "status", sortDir: "asc"))!;
            var descendingStatuses = (await trace.GetAsync(first.PublicId, "tasks", sortBy: "status", sortDir: "desc"))!;
            Assert.Equal(["Deleted", "Failed"], ascendingStatuses.Relations.Items.Select(x => x.Status));
            Assert.Equal(["Failed", "Deleted"], descendingStatuses.Relations.Items.Select(x => x.Status));
            var childTrace = (await trace.GetAsync(child.PublicId, "origins"))!;
            Assert.Equal(2, childTrace.Relations.Total);
            Assert.Equal(first.PublicId, childTrace.ParentQueueItemId);
            var julian = new Person { EmployeeNumber = "TRACE-J", FirstName = "Julián", LastName = "Acosta" };
            var lucia = new Person { EmployeeNumber = "TRACE-L", FirstName = "Lucía", LastName = "Suárez" };
            db.Persons.AddRange(julian, lucia);
            await db.SaveChangesAsync();
            db.ExecutionQueueItems.AddRange(
                new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
                    EntityType = nameof(Person), EntityId = julian.Id, ParentExecutionQueueItemId = first.Id, Status = "Completed" },
                new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
                    EntityType = nameof(Person), EntityId = lucia.Id, ParentExecutionQueueItemId = first.Id, Status = "Paused" });
            await db.SaveChangesAsync();
            // La referencia histórica debe sobrevivir a la baja lógica de la Persona.
            julian.IsDeleted = true;
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            var namedJobs = (await trace.GetAsync(first.PublicId, "jobs"))!;
            Assert.Equal(3, namedJobs.Relations.Total);
            var references = namedJobs.Relations.Items.Where(x => x.PersonReference is not null).Select(x => x.PersonReference!).ToArray();
            Assert.Equal(2, references.Length);
            Assert.Contains(references, x => x.EntityId == julian.PublicId && x.DisplayName == "Julián Acosta");
            Assert.Contains(references, x => x.EntityId == lucia.PublicId && x.DisplayName == "Lucía Suárez");
            Assert.All(references, x => Assert.Equal(nameof(Person), x.EntityType));
            var lastJobPage = (await trace.GetAsync(first.PublicId, "jobs", page: 3, pageSize: 1))!;
            Assert.Equal(lucia.PublicId, Assert.Single(lastJobPage.Relations.Items).PersonReference!.EntityId);
            var grandchild = new ExecutionQueueItem { JobType = "Trabajo nieto", Status = "Failed", ParentExecutionQueueItemId = child.Id };
            var associated = new ExecutionQueueItem { JobType = "Trabajo asociado", Status = "Failed",
                EntityType = nameof(AccessRemediationTask), EntityId = failedTask.Id };
            db.ExecutionQueueItems.AddRange(grandchild, associated);
            await db.SaveChangesAsync();
            var full = (await trace.GetAsync(first.PublicId, "jobs", status: "Failed"))!;
            Assert.Equal(2, full.Relations.Total);
            Assert.Contains(full.Relations.Items, row => row.Id == grandchild.PublicId && row.Relationship.EndsWith("Nivel 2"));
            Assert.Contains(full.Relations.Items, row => row.Id == associated.PublicId && row.Relationship == "Trabajo de una operación asociada");

            var direct = (await trace.GetAsync(first.PublicId, "jobs", page: 3, pageSize: 1, directChildrenOnly: true))!;
            Assert.Equal(3, direct.Relations.Total);
            Assert.Equal(5, direct.Summary.JobCount);
            Assert.DoesNotContain("Failed", direct.AvailableStatuses);
            Assert.Equal(lucia.PublicId, Assert.Single(direct.Relations.Items).PersonReference!.EntityId);
            var excluded = (await trace.GetAsync(first.PublicId, "jobs", search: "Trabajo", status: "Failed", directChildrenOnly: true))!;
            Assert.Empty(excluded.Relations.Items);
            Assert.Equal(0, excluded.Relations.Total);
            var associatedOnly = (await trace.GetAsync(second.PublicId, "jobs", directChildrenOnly: true))!;
            Assert.Equal(0, associatedOnly.Relations.Total);
            Assert.Equal(1, associatedOnly.Summary.JobCount);

            db.Set<AccessRemediationTaskOrigin>().Add(new()
                { ExecutionQueueItemId = first.Id, AccessRemediationTaskId = task.Id });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            db.ChangeTracker.Clear();
            // Sólo en esta base temporal: reproduce el historial aplicado con una tabla ausente.
            await db.Database.ExecuteSqlRawAsync("DROP TABLE sataxis.AccessRemediationTaskOrigin");
            var schemaFailure = await Assert.ThrowsAsync<SataxisExecutionException>(() => lifecycle.EnsureSchemaAsync());
            Assert.Contains("sataxis.AccessRemediationTaskOrigin", schemaFailure.Message);
            await Assert.ThrowsAsync<SataxisExecutionException>(() => lifecycle.InitializeAsync());
            Assert.Equal(3, await db.ExecutionQueueItems.CountAsync(x => x.Status == "Completed"));
            output.WriteLine("El instalador y el inicio runtime rechazaron el esquema incompleto sin reparar tablas ni borrar los datos existentes.");
            output.WriteLine("Esquema inicial aplicado; consultas SQL de tareas, trabajos y orígenes correctas; vínculo idempotente y unicidad verificada.");
        }
        finally
        {
            if (created)
            {
                using var pool = new SqlConnection(connectionString);
                SqlConnection.ClearPool(pool);
                await ExecuteMasterAsync(databaseName,
                    $"ALTER DATABASE [{databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{databaseName}]");
                output.WriteLine("Se eliminó únicamente la base temporal de esta prueba de trazabilidad.");
            }
        }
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
