using System.Data.Common;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class UserNotificationCenterSqlTests
{
    [Fact]
    public async Task BuiltInReportNotificationShowsResourceRunDateAndOutcomeAndLinksToHistory()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var user = (await UsersAsync(db))[0];
        var definition = new ReportDefinition { Code = "HIST194", Name = "Nombre inicial del reporte" };
        db.Add(definition); await db.SaveChangesAsync();
        var report = new ReportRun
        {
            ReportDefinitionId = definition.Id,
            RunNumber = "RPT-NOTIFICATION", ReportCode = "AUD_LOGIN", Status = "Completed", Format = "PDF",
            RequestedAt = DateTimeOffset.UtcNow.AddMinutes(-1), CompletedAt = DateTimeOffset.UtcNow,
            FiltersJson = JsonSerializer.Serialize(new { customReportName = "Ingresos a la aplicación" })
        };
        db.ReportRuns.Add(report);
        await db.SaveChangesAsync();
        var finishedAt = DateTimeOffset.UtcNow;
        db.ExecutionQueueItems.Add(new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.ReportGeneration, EntityType = nameof(ReportRun), EntityId = report.Id,
            RequestedBySysUserId = user.Id, Status = "Completed", FinishedAt = finishedAt,
            ResultJson = JsonSerializer.Serialize(new { id = report.PublicId })
        });
        await db.SaveChangesAsync();

        definition.Name = "Nombre cambiado después de generar"; await db.SaveChangesAsync();
        var notice = Assert.Single((await Center(db, user).SummaryAsync(default)).Recent,
            row => row.Title == "Resultado de Generar reporte: completado");
        var summary = Assert.IsType<SATAxis.Application.Notifications.NotificationEventSummaryDto>(notice.Event);
        Assert.Equal("Ingresos a la aplicación", summary.Resource);
        Assert.Equal("RPT-NOTIFICATION", Assert.Single(summary.Facts, fact => fact.Label == "Ejecución").Value);
        Assert.Equal(finishedAt.ToString("O"), Assert.Single(summary.Facts, fact => fact.Label == "Fecha").Value);
        Assert.Equal("Finalizado correctamente", summary.Outcome);
        Assert.Equal("reportRun", summary.PrimaryResource?.Kind);
        Assert.Equal(report.PublicId, summary.PrimaryResource?.Id);
    }

    [Fact]
    public async Task ReportResourceReadsAndAvailabilityNeverSelectTheFileOrPdfSnapshot()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var seed = fixture.CreateContext();
        var report = new ReportRun
        {
            RunNumber = "METADATA-1", ReportCode = "CERT_RUN_DETAIL", Status = "Completed", Format = "PDF",
            Content = "contenido que sólo corresponde descargar", PdfSnapshotJson = "{\"contenido\":\"fotografía\"}",
            ExportRequestId = Guid.NewGuid(), ExportQueueItemPublicId = Guid.NewGuid(),
            IncludesRestrictedSections = true, FiltersJson = "{\"campaignName\":\"Campaña histórica\"}"
        };
        seed.ReportRuns.Add(report);
        await seed.SaveChangesAsync();

        var guard = new ReportPayloadReadGuard();
        await using var read = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
            .AddInterceptors(guard).Options);
        var resource = Assert.IsType<ReportRun>(await NotificationResourceState.FindAsync(read, nameof(ReportRun), report.Id, default));
        Assert.Equal(report.PublicId, resource.PublicId);
        Assert.Equal(report.RunNumber, resource.RunNumber);
        Assert.Equal(report.ExportRequestId, resource.ExportRequestId);
        Assert.Equal(report.ExportQueueItemPublicId, resource.ExportQueueItemPublicId);
        Assert.Equal(report.FiltersJson, resource.FiltersJson);
        Assert.True(resource.IncludesRestrictedSections);
        Assert.Empty(resource.Content);
        Assert.Empty(resource.PdfSnapshotJson);
        Assert.True(await NotificationResourceState.ExistsAsync(read, nameof(ReportRun), report.Id, report.PublicId, default));
        Assert.False(await NotificationResourceState.ExistsAsync(read, nameof(ReportRun), report.Id, Guid.NewGuid(), default));
        Assert.Null(await NotificationResourceState.FindAsync(read, nameof(ReportRun), long.MaxValue, default));

        // Una instancia ya seguida tampoco autoriza releer las columnas grandes para comprobar la baja actual.
        var stale = new ReportRun { Id = report.Id, PublicId = report.PublicId, RunNumber = report.RunNumber };
        read.ReportRuns.Attach(stale);
        Assert.True(await NotificationResourceState.ExistsAsync(read, nameof(ReportRun), report.Id, report.PublicId, default));
        await seed.ReportRuns.Where(row => row.Id == report.Id).ExecuteUpdateAsync(setters => setters.SetProperty(row => row.IsDeleted, true));
        Assert.False(await NotificationResourceState.ExistsAsync(read, nameof(ReportRun), report.Id, report.PublicId, default));
        Assert.NotEmpty(guard.Commands);

        read.ChangeTracker.Clear();
        var commandsBeforeCancellation = guard.Commands.Count;
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            NotificationResourceState.FindAsync(read, nameof(ReportRun), report.Id, cancellation.Token));
        Assert.Equal(commandsBeforeCancellation, guard.Commands.Count);
    }

    [Fact]
    public async Task ReportAvailabilityPreservesPendingTrackedChangesWithoutReadingThePayload()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var guard = new ReportPayloadReadGuard();
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
            .AddInterceptors(guard).Options);
        foreach (var state in new[] { EntityState.Added, EntityState.Modified, EntityState.Deleted })
        {
            db.ChangeTracker.Clear();
            var report = new ReportRun { Id = 900000 + (int)state, RunNumber = "PENDING-METADATA" };
            db.Entry(report).State = state;
            Assert.Equal(state != EntityState.Deleted,
                await NotificationResourceState.ExistsAsync(db, nameof(ReportRun), report.Id, report.PublicId, default));
            Assert.False(await NotificationResourceState.ExistsAsync(db, nameof(ReportRun), report.Id, Guid.NewGuid(), default));
        }
        Assert.Empty(guard.Commands);
    }

    [Fact]
    public async Task NotificationSummaryAndReportLinksUseMetadataAndKeepHistoricalReferencesAndPermissions()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var seed = fixture.CreateContext();
        var user = (await UsersAsync(seed))[0];
        var definition = new ReportDefinition { Code = "METADATA", Name = "Reporte de metadatos" };
        var campaign = new CertificationCampaign { Code = "METADATA", Name = "Campaña de metadatos" };
        seed.ReportDefinitions.Add(definition);
        seed.CertificationCampaigns.Add(campaign);
        await seed.SaveChangesAsync();
        var run = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "CERT-METADATA" };
        seed.CertificationCampaignRuns.Add(run);
        await seed.SaveChangesAsync();
        var report = new ReportRun
        {
            ReportDefinitionId = definition.Id, ReportCode = definition.Code, RunNumber = "RPT-METADATA",
            CertificationRunPublicId = run.PublicId, Status = "Completed", Format = "PDF",
            Content = "archivo reservado para descarga", PdfSnapshotJson = "{\"reservado\":true}"
        };
        seed.ReportRuns.Add(report);
        await seed.SaveChangesAsync();
        var queue = new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.ReportGeneration, EntityType = nameof(ReportRun), EntityId = report.Id,
            RequestedBySysUserId = user.Id, Status = "Completed", FinishedAt = DateTimeOffset.UtcNow,
            ResultJson = JsonSerializer.Serialize(new { id = report.PublicId })
        };
        seed.ExecutionQueueItems.Add(queue);
        await seed.SaveChangesAsync();
        var receiptId = await seed.UserNotifications.Where(row => row.Occurrence.SourceId == queue.PublicId)
            .Select(row => row.PublicId).SingleAsync();

        var guard = new ReportPayloadReadGuard();
        await using var read = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
            .AddInterceptors(guard).Options);
        var center = Center(read, user);
        var summary = await center.SummaryAsync(default);
        Assert.Contains(summary.Recent, row => row.SourceId == queue.PublicId);
        var detail = await center.DetailAsync(receiptId, default);
        Assert.NotNull(detail);
        Assert.Equal(report.PublicId, Assert.Single(detail.Resources!.Where(row => row.Kind == "reportRun")).Id);
        Assert.Equal(run.PublicId, Assert.Single(detail.Resources!.Where(row => row.Kind == "certificationRun")).Id);

        campaign.IsDeleted = true;
        await seed.SaveChangesAsync();
        detail = (await center.DetailAsync(receiptId, default))!;
        Assert.Contains(detail.Resources!, row => row.Kind == "certificationRun" && row.Id == run.PublicId);

        var role = await seed.SysRoles.SingleAsync();
        var originalRoleCode = role.Code;
        var originalPermissions = role.SysMenuPermissionsJson;
        role.Code = "METADATA_RESTRICTED";
        role.SysMenuPermissionsJson = "{\"permissions\":[{\"menuKey\":\"access-change-tasks\",\"view\":true}]}";
        await seed.SaveChangesAsync();
        Assert.Null(await center.DetailAsync(receiptId, default));
        Assert.DoesNotContain((await center.SummaryAsync(default)).Recent, row => row.SourceId == queue.PublicId);

        role.Code = originalRoleCode;
        role.SysMenuPermissionsJson = originalPermissions;
        report.IsDeleted = true;
        await seed.SaveChangesAsync();
        Assert.Contains((await center.SummaryAsync(default)).Recent, row => row.SourceId == queue.PublicId);
        Assert.NotEmpty(guard.Commands);
    }

    private sealed class ReportPayloadReadGuard : DbCommandInterceptor
    {
        internal List<string> Commands { get; } = [];

        private void Check(DbCommand command)
        {
            if (!command.CommandText.Contains("[ReportRun]", StringComparison.Ordinal)) return;
            Commands.Add(command.CommandText);
            Assert.DoesNotContain("[Content]", command.CommandText, StringComparison.Ordinal);
            Assert.DoesNotContain("[PdfSnapshotJson]", command.CommandText, StringComparison.Ordinal);
        }

        public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result)
        {
            Check(command);
            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Check(command);
            return ValueTask.FromResult(result);
        }
    }
}
