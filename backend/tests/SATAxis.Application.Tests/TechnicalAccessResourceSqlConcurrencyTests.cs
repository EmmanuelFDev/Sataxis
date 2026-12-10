using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using Xunit;
using Xunit.Abstractions;

namespace SATAxis.Application.Tests;

public sealed class TechnicalAccessResourceSqlConcurrencyTests(ITestOutputHelper output)
{
    private const string Prefix = "SATAxisResourceConcurrencyTest_";
    private const string ResourceSid = "S-1-5-21-1-2-3-1001";
    private const string ResourceDn = "CN=GrupoPrueba,DC=prueba,DC=invalid";

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task MigratedSchemaScopesExternalResourceIdentityToTheConnection()
    {
        var databaseName = Prefix + Guid.NewGuid().ToString("N");
        var connectionString = BuildConnectionString(databaseName);
        var created = false;
        try
        {
            await ExecuteMasterAsync(databaseName, $"CREATE DATABASE [{databaseName}]");
            created = true;
            await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
                .UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable(
                    "__EFMigrationsHistory", SataxisDbContext.DefaultSchema)).Options);
            await db.Database.MigrateAsync();
            var platform = new TechnicalPlatform { Code = "RECURSOS-SQL", Name = "Plataforma compartida" };
            db.Add(platform);
            await db.SaveChangesAsync();
            var first = new TechnicalConnection { Code = "BASE-UNO", Name = "Base uno", TechnicalPlatformId = platform.Id };
            var second = new TechnicalConnection { Code = "BASE-DOS", Name = "Base dos", TechnicalPlatformId = platform.Id };
            db.AddRange(first, second);
            await db.SaveChangesAsync();
            TechnicalAccessResource Resource(long connectionId, string code) => new()
            {
                Code = code, TechnicalConnectionId = connectionId,
                ExternalScope = "dbo", ExternalReferenceType = "PermissionCode", ExternalReference = "1"
            };
            db.AddRange(Resource(first.Id, "R-UNO"), Resource(second.Id, "R-DOS"));
            await db.SaveChangesAsync();
            Assert.Equal(2, await db.TechnicalAccessResources.CountAsync());
            var boundary = new RelationshipPublicBoundaryService(db);
            var firstResource = await db.TechnicalAccessResources.SingleAsync(x => x.Code == "R-UNO");
            var response = await boundary.ToResponseAsync(firstResource);
            Assert.Equal(first.PublicId, response.TechnicalConnectionId);
            Assert.Equal(platform.PublicId, response.TechnicalPlatformId);
            var request = new SaveTechnicalAccessResourceRequest(first.PublicId, null, null,
                "R-NUEVO", "Function", "2", "PermissionCode", "dbo", null);
            var resolved = await boundary.ResolveAsync(request);
            Assert.Equal(first.Id, resolved.Value?.TechnicalConnectionId);
            var otherConnectionParent = await boundary.ResolveAsync(request with
            {
                TechnicalConnectionId = second.PublicId,
                ParentTechnicalAccessResourceId = firstResource.PublicId
            });
            Assert.Null(otherConnectionParent.Value);
            Assert.Contains("misma Conexión Técnica", otherConnectionParent.Error);

            await using var duplicate = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
                .UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable(
                    "__EFMigrationsHistory", SataxisDbContext.DefaultSchema)).Options);
            duplicate.Add(Resource(first.Id, "R-DUPLICADO"));
            await Assert.ThrowsAsync<DbUpdateException>(() => duplicate.SaveChangesAsync());

            await using var invalidForeignKey = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
                .UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable(
                    "__EFMigrationsHistory", SataxisDbContext.DefaultSchema)).Options);
            invalidForeignKey.Add(Resource(long.MaxValue, "R-SIN-CONEXION"));
            await Assert.ThrowsAsync<DbUpdateException>(() => invalidForeignKey.SaveChangesAsync());
            await using var verify = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
                .UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable(
                    "__EFMigrationsHistory", SataxisDbContext.DefaultSchema)).Options);
            Assert.Equal(2, await verify.TechnicalAccessResources.CountAsync());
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
    [Trait("Category", "LiveConnector")]
    public async Task UnnecessaryMetadataWriteProducesARealSqlConcurrencyConflictBeforeExternalWork()
    {
        var databaseName = Prefix + Guid.NewGuid().ToString("N");
        var connectionString = BuildConnectionString(databaseName);
        var created = false;
        try
        {
            await ExecuteMasterAsync(databaseName, $"CREATE DATABASE [{databaseName}]");
            created = true;
            long resourceId;
            await using (var setup = CreateContext(connectionString))
            {
                await setup.Database.EnsureCreatedAsync();
                var platform = new TechnicalPlatform { Code = "PLATAFORMA-CONCURRENCIA", Name = "Plataforma de prueba aislada" };
                setup.TechnicalPlatforms.Add(platform);
                await setup.SaveChangesAsync();
                var connection = new TechnicalConnection { Code = "CONEXION-CONCURRENCIA", Name = "Conexión de prueba aislada", TechnicalPlatformId = platform.Id };
                setup.TechnicalConnections.Add(connection);
                await setup.SaveChangesAsync();
                var resource = new TechnicalAccessResource
                {
                    Code = "RECURSO-CONCURRENCIA",
                    TechnicalConnectionId = connection.Id,
                    ResourceType = "ActiveDirectoryGroup", ExternalReference = ResourceSid, ExternalReferenceType = "SID",
                    ResourcePath = ResourceDn, ResolvedExternalReference = ResourceSid,
                    ResolvedExternalReferenceType = "SID", ResolvedResourcePath = ResourceDn
                };
                setup.TechnicalAccessResources.Add(resource);
                await setup.SaveChangesAsync();
                resourceId = resource.Id;
            }

            await using var first = CreateContext(connectionString);
            await using var second = CreateContext(connectionString);
            var firstResource = await first.TechnicalAccessResources.SingleAsync(x => x.Id == resourceId);
            var secondResource = await second.TechnicalAccessResources.SingleAsync(x => x.Id == resourceId);
            // Reproduce exactamente las asignaciones de metadatos previas a SendRequest(ModifyRequest).
            RefreshUnchangedIdentity(firstResource);
            await first.SaveChangesAsync();
            RefreshUnchangedIdentity(secondResource);
            var failure = await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
            Assert.Contains(failure.Entries, entry => entry.Entity is TechnicalAccessResource);
            var classified = AccessImpactService.CreateAccessRemediationConcurrencyException(
                Guid.NewGuid(), AccessRemediationStatuses.Running, false, failure);
            Assert.Contains("TechnicalAccessResource", classified.ResultJson, StringComparison.Ordinal);
            Assert.Contains(secondResource.PublicId.ToString("D"), classified.ResultJson, StringComparison.Ordinal);
            Assert.DoesNotContain(ResourceSid, classified.ResultJson, StringComparison.Ordinal);
            output.WriteLine("Reproducido con dos contextos SQL: escritura de metadatos sin cambio de identidad; entidad en conflicto TechnicalAccessResource; cero consultas o modificaciones externas.");
            await VerifyCorrectedPersistenceAsync(connectionString, resourceId, firstResource.TechnicalConnectionId);
        }
        finally
        {
            if (created)
            {
                using var pool = new SqlConnection(connectionString);
                SqlConnection.ClearPool(pool);
                await ExecuteMasterAsync(databaseName,
                    $"ALTER DATABASE [{databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{databaseName}]");
                output.WriteLine("Se eliminó únicamente la base temporal creada por esta prueba.");
            }
        }
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task TransactionRunnerCapturesExactRowVersionEvidenceBeforeClearingTheContext()
    {
        var databaseName = Prefix + Guid.NewGuid().ToString("N");
        var connectionString = BuildConnectionString(databaseName);
        var created = false;
        try
        {
            await ExecuteMasterAsync(databaseName, $"CREATE DATABASE [{databaseName}]");
            created = true;
            long platformId;
            await using (var setup = CreateContext(connectionString))
            {
                await setup.Database.EnsureCreatedAsync();
                var platform = new TechnicalPlatform
                {
                    Code = "PLATAFORMA-DIAGNOSTICO-CONCURRENCIA",
                    Name = "Plataforma inicial"
                };
                setup.TechnicalPlatforms.Add(platform);
                await setup.SaveChangesAsync();
                platformId = platform.Id;
            }

            await using var winner = CreateContext(connectionString);
            await using var loser = CreateContext(connectionString);
            var winnerPlatform = await winner.TechnicalPlatforms.SingleAsync(x => x.Id == platformId);
            var loserPlatform = await loser.TechnicalPlatforms.SingleAsync(x => x.Id == platformId);
            winnerPlatform.Name = "Cambio ganador";
            await winner.SaveChangesAsync();
            loserPlatform.Name = "Cambio perdedor";
            var session = new EfApplicationDataSession(loser);

            var failure = await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
                session.ExecuteTransactionAsync(
                    async ct =>
                    {
                        await loser.SaveChangesAsync(ct);
                        return true;
                    },
                    CancellationToken.None));

            Assert.True(PersistenceConcurrencyDiagnostic.TryRead(failure, out var diagnostic));
            var entry = Assert.Single(diagnostic.Entries);
            Assert.Equal(nameof(TechnicalPlatform), entry.EntityType);
            Assert.Equal("sataxis.TechnicalPlatform", entry.TableName);
            Assert.Equal(platformId.ToString(), entry.PrimaryKey[nameof(TechnicalPlatform.Id)]);
            Assert.Equal("Fila presente", entry.DatabaseState);
            Assert.True(entry.OriginalConcurrencyValues.TryGetValue("RowVersion", out var originalRowVersion));
            Assert.True(entry.CurrentConcurrencyValues.TryGetValue("RowVersion", out var currentRowVersion));
            Assert.True(entry.DatabaseConcurrencyValues.TryGetValue("RowVersion", out var databaseRowVersion));
            Assert.Equal(originalRowVersion, currentRowVersion);
            Assert.NotEqual(originalRowVersion, databaseRowVersion);
            Assert.Empty(loser.ChangeTracker.Entries());
            output.WriteLine("El runner conservó entidad, tabla, clave y RowVersion original/actual/SQL antes de limpiar el contexto.");
        }
        finally
        {
            if (created)
            {
                using var pool = new SqlConnection(connectionString);
                SqlConnection.ClearPool(pool);
                await ExecuteMasterAsync(databaseName,
                    $"ALTER DATABASE [{databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{databaseName}]");
                output.WriteLine("Se eliminó únicamente la base temporal creada por esta prueba.");
            }
        }
    }

    [Theory]
    [InlineData("SID", "S-1-5-21-1-2-3-1001", "CN=GrupoPrueba,DC=prueba,DC=invalid")]
    [InlineData("DatabaseRole", "BasePrueba|RolPrueba", null)]
    public async Task UnchangedObservationDoesNotWriteAndNewObservationIsPersisted(string type, string reference, string? path)
    {
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var resource = new TechnicalAccessResource { Code = "RECURSO",};
        db.TechnicalAccessResources.Add(resource);
        await db.SaveChangesAsync();
        await TechnicalAccessResourceIdentityPersistence.PersistAsync(db, resource, reference, type, path);
        Assert.Equal(reference, resource.ResolvedExternalReference);
        Assert.Equal(type, resource.ResolvedExternalReferenceType);
        Assert.Equal(path, resource.ResolvedResourcePath);
        var updatedAt = resource.UpdatedAt;
        var unrelated = new TechnicalPlatform { Code = "NO-GUARDAR", Name = "Cambio ajeno pendiente" };
        db.TechnicalPlatforms.Add(unrelated);
        await TechnicalAccessResourceIdentityPersistence.PersistAsync(db, resource, reference, type, path);
        Assert.Equal(updatedAt, resource.UpdatedAt);
        Assert.Equal(EntityState.Added, db.Entry(unrelated).State);
        Assert.Empty(await db.TechnicalPlatforms.AsNoTracking().ToListAsync());
    }

    private async Task VerifyCorrectedPersistenceAsync(string connectionString, long resourceId, long connectionId)
    {
        await using (var first = CreateContext(connectionString))
        await using (var second = CreateContext(connectionString))
        {
            var left = await first.TechnicalAccessResources.SingleAsync(x => x.Id == resourceId);
            var right = await second.TechnicalAccessResources.SingleAsync(x => x.Id == resourceId);
            var version = left.RowVersion.ToArray();
            var updatedAt = left.UpdatedAt;
            await TechnicalAccessResourceIdentityPersistence.PersistAsync(first, left, ResourceSid, "SID", ResourceDn);
            await TechnicalAccessResourceIdentityPersistence.PersistAsync(second, right, ResourceSid, "SID", ResourceDn);
            await first.Entry(left).ReloadAsync();
            Assert.Equal(version, left.RowVersion);
            Assert.Equal(updatedAt, left.UpdatedAt);
        }

        var cases = new[] { "MismaIdentidad", "Configuracion", "BajaLogica", "OtraIdentidad", "OtraRuta", "BajaFisica" };
        for (var index = 0; index < cases.Length; index++)
        {
            var scenario = cases[index];
            var sid = ResourceSid + "-" + index;
            long id;
            await using (var setup = CreateContext(connectionString))
            {
                var resource = new TechnicalAccessResource
                {
                    Code = scenario, TechnicalConnectionId = connectionId,
                    ResourceType = "ActiveDirectoryGroup", ExternalReference = sid, ExternalReferenceType = "SID"
                };
                setup.TechnicalAccessResources.Add(resource);
                await setup.SaveChangesAsync();
                id = resource.Id;
            }
            await using var winner = CreateContext(connectionString);
            await using var loser = CreateContext(connectionString);
            var left = await winner.TechnicalAccessResources.SingleAsync(x => x.Id == id);
            var right = await loser.TechnicalAccessResources.SingleAsync(x => x.Id == id);
            left.ResolvedExternalReference = scenario == "OtraIdentidad" ? sid + "-otro" : sid;
            left.ResolvedExternalReferenceType = "SID";
            left.ResolvedResourcePath = scenario == "OtraRuta" ? "CN=Otro,DC=prueba,DC=invalid" : ResourceDn;
            if (scenario == "Configuracion") left.ExternalReferenceType = "ObjectGuid";
            if (scenario == "BajaLogica") left.IsDeleted = true;
            if (scenario == "BajaFisica")
                await winner.TechnicalAccessResources.Where(x => x.Id == id).ExecuteDeleteAsync();
            else
                await winner.SaveChangesAsync();

            if (scenario == "MismaIdentidad")
            {
                var pending = new TechnicalPlatform { Code = "PENDIENTE", Name = "Escritura del lote fallido" };
                loser.TechnicalPlatforms.Add(pending);
                await TechnicalAccessResourceIdentityPersistence.PersistAsync(loser, right, sid, "SID", ResourceDn);
                Assert.Equal(left.RowVersion, right.RowVersion);
                Assert.Equal(EntityState.Unchanged, loser.Entry(right).State);
                Assert.True(await winner.TechnicalPlatforms.AnyAsync(x => x.Code == "PENDIENTE"));
            }
            else
            {
                await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
                    TechnicalAccessResourceIdentityPersistence.PersistAsync(loser, right, sid, "SID", ResourceDn));
                var persisted = await winner.TechnicalAccessResources.AsNoTracking().IgnoreQueryFilters().SingleOrDefaultAsync(x => x.Id == id);
                if (scenario == "BajaFisica") Assert.Null(persisted);
                else
                {
                    Assert.NotNull(persisted);
                    Assert.Equal(left.ResolvedExternalReference, persisted.ResolvedExternalReference);
                    Assert.Equal(left.ResolvedResourcePath, persisted.ResolvedResourcePath);
                    Assert.Equal(left.ExternalReferenceType, persisted.ExternalReferenceType);
                    Assert.Equal(left.IsDeleted, persisted.IsDeleted);
                }
            }
            output.WriteLine("Persistencia SQL corregida validada: " + scenario);
        }
    }

    private static void RefreshUnchangedIdentity(TechnicalAccessResource resource)
    {
        resource.ResolvedExternalReference = ResourceSid;
        resource.ResolvedExternalReferenceType = "SID";
        resource.ResolvedResourcePath = ResourceDn;
        resource.UpdatedAt = DateTimeOffset.UtcNow;
    }

    private static SataxisDbContext CreateContext(string connectionString)
        => new(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer(connectionString, options => options.CommandTimeout(120)).Options);

    private static string BuildConnectionString(string databaseName)
        => new SqlConnectionStringBuilder
        {
            DataSource = "localhost", InitialCatalog = databaseName, IntegratedSecurity = true,
            Encrypt = false, ConnectTimeout = 10
        }.ConnectionString;

    private static async Task ExecuteMasterAsync(string databaseName, string sql)
    {
        if (!databaseName.StartsWith(Prefix, StringComparison.Ordinal)
            || !Guid.TryParseExact(databaseName[Prefix.Length..], "N", out _))
            throw new InvalidOperationException("La prueba sólo puede operar sobre su base temporal identificada.");
        await using var connection = new SqlConnection(BuildConnectionString("master"));
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = 120;
        await command.ExecuteNonQueryAsync();
    }
}
