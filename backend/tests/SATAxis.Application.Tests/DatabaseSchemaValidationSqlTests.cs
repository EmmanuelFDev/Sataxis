using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Abstractions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Application.Tests;

public sealed class DatabaseSchemaValidationSqlTests
{
    [LiveSqlServerFact]
    [Trait("Category", "LiveSqlServer")]
    public async Task UpgradePreservesExistingRowsAndChecksExclusionIndexesOnReinstall()
    {
        await using var fixture = new PartialUpdateSqlFixture { InitialMigration = "20260731003703_SchemaChange001" };
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var previous = new ExecutionQueueItem { JobType = "Conservar datos de QA", Status = "Completed" };
        db.ExecutionQueueItems.Add(previous);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var lifecycle = new DatabaseLifecycleService(db, null!, new ConfigurationBuilder().Build(),
            NullLogger<DatabaseLifecycleService>.Instance);
        Assert.Equal(db.Database.GetMigrations().Skip(1), await db.Database.GetPendingMigrationsAsync());
        // Reproducir la variante 001 de QA únicamente en la base descartable.
        await db.Database.ExecuteSqlRawAsync("""
            DROP INDEX [IX_ApprovalWorkflowDecision_ApprovalWorkflowId] ON [sataxis].[ApprovalWorkflowDecision];
            DROP INDEX [IX_ExecutionQueueItem_JobType_Status] ON [sataxis].[ExecutionQueueItem];
            DROP INDEX [IX_ExecutionQueueItem_RequestSource_EntityType_EntityId] ON [sataxis].[ExecutionQueueItem];
            DROP INDEX [IX_TechnicalPermission_VisibleName] ON [sataxis].[TechnicalPermission];
            DROP INDEX [IX_TechnicalRole_VisibleName] ON [sataxis].[TechnicalRole];
            ALTER TABLE [sataxis].[TechnicalPermission] ALTER COLUMN [Name] nvarchar(max) NOT NULL;
            ALTER TABLE [sataxis].[TechnicalRole] ALTER COLUMN [Name] nvarchar(max) NOT NULL;
            """);
        await lifecycle.EnsureSchemaAsync();
        await lifecycle.EnsureSchemaAsync();
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.Empty(await db.PersonAccessExclusions.ToArrayAsync());
        Assert.Equal(2, await db.Database.SqlQuery<int>($"""
            SELECT COUNT(*) AS [Value] FROM sys.columns
            WHERE object_id IN (OBJECT_ID(N'sataxis.TechnicalPermission'), OBJECT_ID(N'sataxis.TechnicalRole'))
                AND name = 'Name' AND max_length = 360 AND is_nullable = 0
            """).SingleAsync());
        Assert.Equal(previous.PublicId, await db.ExecutionQueueItems.Select(x => x.PublicId).SingleAsync());
        await db.Database.ExecuteSqlRawAsync("DROP INDEX [UX_PersonAccessExclusion_ContextTarget] ON [sataxis].[PersonAccessExclusion]");
        var error = await Assert.ThrowsAsync<SataxisExecutionException>(() => lifecycle.EnsureSchemaAsync());
        Assert.Contains("UX_PersonAccessExclusion_ContextTarget", error.Message);
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveSqlServer")]
    public async Task AppliedInitialMigrationWithMissingReportFunctionsFailsBeforeSeedingWithoutRepairingSchema()
    {
        foreach (var function in new[] { "OrganizationUnitDescendants", "TechnicalRolesByDestination" })
        {
            await using var fixture = new PartialUpdateSqlFixture();
            await fixture.InitializeAsync();
            await using var db = fixture.CreateContext();
            var lifecycle = new DatabaseLifecycleService(db, null!, new ConfigurationBuilder().Build(),
                NullLogger<DatabaseLifecycleService>.Instance);
            await lifecycle.EnsureSchemaAsync();
            var job = new ExecutionQueueItem { JobType = "Prueba de esquema", Status = "Completed" };
            db.ExecutionQueueItems.Add(job);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            // Sólo la base aislada del fixture: ninguna base instalada o de benchmark.
            await db.Database.ExecuteSqlRawAsync(function == "OrganizationUnitDescendants"
                ? "DROP FUNCTION [sataxis].[OrganizationUnitDescendants];"
                : "DROP FUNCTION [sataxis].[TechnicalRolesByDestination];");
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());
            var installerError = await Assert.ThrowsAsync<SataxisExecutionException>(() => lifecycle.EnsureSchemaAsync());
            var runtimeError = await Assert.ThrowsAsync<SataxisExecutionException>(() => lifecycle.InitializeAsync());
            foreach (var error in new[] { installerError, runtimeError })
            {
                Assert.Equal("SQL_SCHEMA_NOT_READY", error.ErrorCode);
                Assert.False(error.Retryable);
                Assert.Contains("Faltan funciones: sataxis." + function, error.Message);
                Assert.DoesNotContain("Faltan tablas:", error.Message);
                Assert.DoesNotContain("Faltan columnas:", error.Message);
                Assert.Contains("No se modificó ni reparó automáticamente", error.UserAction);
            }
            Assert.Equal(db.Database.GetMigrations(), await db.Database.GetAppliedMigrationsAsync());
            Assert.Equal(job.PublicId, await db.ExecutionQueueItems.Select(row => row.PublicId).SingleAsync());
            Assert.False(await db.SysUsers.AnyAsync());
            var functionName = "sataxis." + function;
            Assert.Null(await db.Database.SqlQuery<int?>($"SELECT OBJECT_ID({functionName}) AS [Value]").SingleAsync());
        }
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveSqlServer")]
    public async Task AppliedInitialMigrationWithMissingReportColumnsFailsBeforeSeedingWithoutChangingData()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var lifecycle = new DatabaseLifecycleService(db, null!, new ConfigurationBuilder().Build(),
            NullLogger<DatabaseLifecycleService>.Instance);

        // El esquema inicial vigente debe pasar el mismo control que usa el instalador.
        await lifecycle.EnsureSchemaAsync();
        var report = new ReportRun { RunNumber = "REPORTE-PREVIO", ReportCode = "CertificationCampaign",
            Content = "Contenido previo", Status = "Completed" };
        var job = new ExecutionQueueItem { JobType = "Prueba de esquema", Status = "Completed" };
        db.ReportRuns.Add(report);
        db.ExecutionQueueItems.Add(job);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        // Sólo en la base aislada: reproduce una instalación que conservó el esquema anterior.
        await db.Database.ExecuteSqlRawAsync("""
            DROP INDEX IX_ReportRun_CertificationRunPublicId ON sataxis.ReportRun;
            DROP INDEX IX_ReportRun_ExportRequestId ON sataxis.ReportRun;
            ALTER TABLE sataxis.ReportRun DROP COLUMN CertificationRunPublicId, ExportRequestId,
                ExportQueueItemPublicId, ExportRequestedBySysUserPublicId, IncludesRestrictedSections, PdfSnapshotJson;
            """);
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());

        var installerError = await Assert.ThrowsAsync<SataxisExecutionException>(() => lifecycle.EnsureSchemaAsync());
        var runtimeError = await Assert.ThrowsAsync<SataxisExecutionException>(() => lifecycle.InitializeAsync());
        foreach (var error in new[] { installerError, runtimeError })
        {
            Assert.Equal("SQL_SCHEMA_NOT_READY", error.ErrorCode);
            Assert.False(error.Retryable);
            Assert.Contains("Faltan columnas:", error.Message);
            Assert.DoesNotContain("Faltan tablas:", error.Message);
            foreach (var column in new[] { "CertificationRunPublicId", "ExportRequestId", "ExportQueueItemPublicId",
                         "ExportRequestedBySysUserPublicId", "IncludesRestrictedSections", "PdfSnapshotJson" })
                Assert.Contains("sataxis.ReportRun." + column, error.Message);
            Assert.Contains("No se modificó ni reparó automáticamente", error.UserAction);
        }

        Assert.Equal(db.Database.GetMigrations(), await db.Database.GetAppliedMigrationsAsync());
        var retainedReport = await db.ReportRuns.Select(row => new { row.RunNumber, row.Content }).SingleAsync();
        Assert.Equal(report.RunNumber, retainedReport.RunNumber);
        Assert.Equal(report.Content, retainedReport.Content);
        Assert.Equal(job.PublicId, await db.ExecutionQueueItems.Select(row => row.PublicId).SingleAsync());
        Assert.False(await db.SysUsers.AnyAsync());
    }
}
