using SATAxis.Application.Auth;
using System.Data;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Configuration;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationRunPdfExportService(
    SataxisDbContext db,
    ICertificationCampaignApplicationService campaigns,
    IExecutionQueueService queue,
    ICurrentSysUserService actor,
    ISystemTimeZoneProvider timeZone,
    ICertificationPdfRenderer? renderer = null,
    IExternalDirectoryAuthorizationReader? directory = null,
    IReportArtifactStore? artifacts = null,
    ILogger<CertificationRunPdfExportService>? logger = null) : ICertificationRunPdfExportService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { MaxDepth = 64 };
    private const int MaximumSnapshotBytes = 64 * 1024 * 1024;
    private const int MaximumPdfBytes = 128 * 1024 * 1024;

    public async Task<CertificationRunPdfExportResult?> RequestAsync(Guid runId, CertificationRunPdfRequest request, CancellationToken ct)
    {
        await PreparingSlot.WaitAsync(ct);
        try { return await RequestCoreAsync(runId, request, ct); }
        finally { PreparingSlot.Release(); }
    }

    private async Task<CertificationRunPdfExportResult?> RequestCoreAsync(Guid runId, CertificationRunPdfRequest request, CancellationToken ct)
    {
        var requestId = request.RequestId;
        var sections = request.Sections ?? new CertificationPdfSections();
        if (requestId == Guid.Empty) throw new ArgumentException("La solicitud de exportación debe tener un identificador válido.");
        if (!sections.HasSelection()) throw new ArgumentException("Seleccione al menos una sección para exportar.");
        if (actor.SysUserPublicId is not Guid actorId) throw new UnauthorizedAccessException("No se identificó al usuario que solicita el PDF.");
        var requester = await CertificationPdfRequester.ReadAsync(db, actorId, ct, directory);
        await new ResourcePermissionEvaluator(db, actor).RequireAsync(
            [CertificationCampaignRunPermissions.Read, CertificationCampaignRunPermissions.ExportPdf], ct);
        var requesterProfile = (await ReportUserPresentation.ReadAsync(db, publicIds: [actorId], ct: ct)).SingleOrDefault();
        var requesterLabel = ReportUserPresentation.Format(requesterProfile?.Username ?? requester.Username, requesterProfile?.PersonName);
        return await SataxisEfTransaction.ExecuteAsync<CertificationRunPdfExportResult?>(db, async transactionCt =>
        {
            var existing = await db.ReportRuns.AsNoTracking().Where(x => x.ExportRequestId == requestId)
                .Select(x => new ReportRun { Id = x.Id, PublicId = x.PublicId, Status = x.Status,
                    CertificationRunPublicId = x.CertificationRunPublicId, ExportRequestedBySysUserPublicId = x.ExportRequestedBySysUserPublicId,
                    ExportQueueItemPublicId = x.ExportQueueItemPublicId, FiltersJson = x.FiltersJson }).SingleOrDefaultAsync(transactionCt);
            if (existing is not null)
            {
                if (existing.CertificationRunPublicId != runId || existing.ExportRequestedBySysUserPublicId != actorId)
                    throw new ArgumentException("El identificador de solicitud ya corresponde a otra exportación.");
                var allowed = await CertificationPdfReportAccess.FilterAsync(db.ReportRuns.AsNoTracking(), db, requester, transactionCt, directory);
                if (!await allowed.AnyAsync(x => x.Id == existing.Id, transactionCt)) return null;
                var filters = JsonSerializer.Deserialize<CertificationRunPdfExportFilters>(existing.FiltersJson, JsonOptions);
                if ((filters?.Sections ?? new CertificationPdfSections()) != sections)
                    throw new ArgumentException("El identificador de solicitud ya corresponde a una exportación con otras secciones.");
                return await ReadResultAsync(existing, transactionCt);
            }
            var data = await campaigns.GetPdfDataAsync(runId, transactionCt);
            if (data is null) return null;
            if (data.IncludesDiscovery && !(await new ResourcePermissionEvaluator(db, requester).ReadCurrentAsync(transactionCt))
                .Contains(AccountPermissions.ReadDiscovery, StringComparer.Ordinal))
                throw new UnauthorizedAccessException("El usuario ya no tiene permiso para incluir descubrimiento de Cuentas en el PDF.");
            var zone = await timeZone.GetAsync(transactionCt);
            var document = new CertificationRunPdfDocument(CertificationRunPdfDocument.CurrentTemplateVersion,
                DateTimeOffset.UtcNow, zone.Id, SystemTimeZoneConversion.ToIanaId(zone), requesterLabel, data) { Sections = sections };
            var snapshot = JsonSerializer.Serialize(document, JsonOptions);
            if (Encoding.UTF8.GetByteCount(snapshot) > MaximumSnapshotBytes)
                throw new InvalidOperationException("El detalle supera la capacidad de exportación PDF. No se generó un documento parcial.");
            var count = await db.ReportRuns.IgnoreQueryFilters().CountAsync(transactionCt);
            var report = new ReportRun
            {
                RunNumber = OperationalNumberGenerator.CreateFromCount("RPT", count),
                ReportCode = CertificationRunPdfDocument.ReportCode,
                ExportPurpose = ReportExportPurposes.CertificationPdf,
                Format = "PDF", Status = "Pending", ContentType = "application/pdf",
                CertificationRunPublicId = runId, ExportRequestId = requestId,
                ExportRequestedBySysUserPublicId = actorId, IncludesRestrictedSections = data.IncludesDiscovery,
                PdfSnapshotJson = snapshot,
                DateFrom = data.Detail.Run.StartedAt, DateTo = data.Detail.Run.FinishedAt,
                FiltersJson = JsonSerializer.Serialize(new CertificationRunPdfExportFilters(runId, data.Detail.Run.CampaignName,
                    zone.Id, document.TemplateVersion, document.PreparedAt, sections), JsonOptions)
            };
            db.ReportRuns.Add(report);
            await db.SaveChangesAsync(transactionCt);
            var accessible = await CertificationPdfReportAccess.FilterAsync(db.ReportRuns.AsNoTracking(), db, requester, transactionCt);
            if (!await accessible.AnyAsync(row => row.PublicId == report.PublicId, transactionCt))
                throw new UnauthorizedAccessException("El usuario ya no tiene acceso a la Ejecución que solicita exportar.");
            var queued = await queue.EnqueueAsync(new EnqueueExecutionRequest(
                ExecutionQueueTypes.ReportGeneration,
                PayloadJson: JsonSerializer.Serialize(new { reportId = report.PublicId, reportCode = report.ReportCode }, JsonOptions),
                EntityType: nameof(ReportRun), InternalEntityId: report.Id), transactionCt);
            report.ExportQueueItemPublicId = queued.PublicId;
            await db.SaveChangesAsync(transactionCt);
            return new CertificationRunPdfExportResult(report.PublicId, queued.PublicId, report.Status,
                "La exportación PDF fue enviada al Worker con las secciones seleccionadas.");
        }, ct, IsolationLevel.Serializable);
    }

    public async Task<CertificationRunPdfExportResult?> FindAsync(Guid runId, Guid requestId, CancellationToken ct)
    {
        async Task<CertificationRunPdfExportResult?> ReadAsync(CancellationToken token)
        {
            var reports = await CertificationPdfReportAccess.FilterAsync(db.ReportRuns.AsNoTracking(), db, actor, token, directory);
            var report = await reports.Where(x => x.CertificationRunPublicId == runId && x.ExportRequestId == requestId)
                .Select(x => new ReportRun { PublicId = x.PublicId, Status = x.Status, ExportQueueItemPublicId = x.ExportQueueItemPublicId })
                .SingleOrDefaultAsync(token);
            return report is null ? null : await ReadResultAsync(report, token);
        }
        return db.Database.IsSqlServer() && db.Database.CurrentTransaction is null
            ? await SataxisEfTransaction.ExecuteReadOnlyAsync(db, ReadAsync, ct)
            : await ReadAsync(ct);
    }

    private async Task<CertificationRunPdfExportResult> ReadResultAsync(ReportRun report, CancellationToken ct)
    {
        if (report.ExportQueueItemPublicId is not Guid queueId)
            throw new InvalidOperationException("La exportación no tiene un trabajo asociado.");
        var queueStatus = await db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
            .Where(item => item.PublicId == queueId && !item.IsDeleted)
            .Select(item => item.Status).SingleOrDefaultAsync(ct);
        var status = queueStatus is "Failed" or "Cancelled" ? queueStatus : report.Status;
        return new CertificationRunPdfExportResult(report.PublicId, queueId, status,
            status == "Completed" ? "El PDF está disponible para descargar."
                : status is "Failed" or "Cancelled" ? "La exportación no pudo completarse. Consulte el trabajo para conocer la causa."
                : "El Worker está preparando la exportación PDF.");
    }

    public async Task GenerateAsync(Guid reportId, Guid queueItemId, Func<CancellationToken, Task> ensureCanContinue, CancellationToken ct)
    {
        await GenerationSlot.WaitAsync(ct);
        try { await GenerateCoreAsync(reportId, queueItemId, ensureCanContinue, ct); }
        finally { GenerationSlot.Release(); }
    }

    private async Task GenerateCoreAsync(Guid reportId, Guid queueItemId, Func<CancellationToken, Task> ensureCanContinue, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var report = db.ReportRuns.Local.FirstOrDefault(x => x.PublicId == reportId)
            ?? await PdfMetadataQuery().SingleOrDefaultAsync(x => x.PublicId == reportId, ct)
            ?? throw new InvalidOperationException("No se encontró la exportación PDF solicitada.");
        if (report.ReportCode != CertificationRunPdfDocument.ReportCode || report.ExportQueueItemPublicId != queueItemId)
            throw new InvalidOperationException("El trabajo no corresponde a esta exportación PDF.");
        if (report.Status == "Completed") return;
        if (report.Status == "Cancelled") throw new CertificationPdfControlException("La exportación PDF fue cancelada.", true);
        TrackPdfMetadata(report);
        // La cola puede recuperar un trabajo cuya generación anterior todavía esté terminando.
        // Cada intento cambia RowVersion; una respuesta tardía no puede publicar sobre otro intento.
        report.Status = "Running";
        report.Error = string.Empty;
        report.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        var attemptVersion = report.RowVersion.ToArray();
        db.ChangeTracker.Clear();
        string? producedArtifact = null;
        try
        {
            if (renderer is null) throw new InvalidOperationException("El Worker no tiene disponible el motor de exportación PDF.");
            var document = await ReadPdfSnapshotAsync(reportId, ct)
                ?? throw new InvalidOperationException("No se pudo recuperar la fotografía de la exportación PDF.");
            if (document.Sections is null || !document.Sections.HasSelection())
                throw new InvalidOperationException("La fotografía del PDF no contiene una selección válida de secciones.");
            if (document.Data.Detail.Run.Id != report.CertificationRunPublicId
                || document.TemplateVersion != CertificationRunPdfDocument.CurrentTemplateVersion
                || document.Data.IncludesDiscovery != report.IncludesRestrictedSections)
                throw new InvalidOperationException("La fotografía del PDF no corresponde a la Ejecución, permisos o plantilla solicitada.");
            await RequireRequesterExportAccessAsync(report, ct);
            await ensureCanContinue(ct);
            var pdf = await renderer.RenderAsync(document, ct);
            if (pdf.Length < 5 || !pdf.AsSpan(0, 5).SequenceEqual("%PDF-"u8) || pdf.Length > MaximumPdfBytes)
                throw new InvalidOperationException("El motor no produjo un PDF válido dentro de la capacidad permitida.");
            await ensureCanContinue(ct);
            var content = artifacts is null ? "base64:" + Convert.ToBase64String(pdf)
                : await artifacts.WriteAsync(reportId, "PDF", (stream, token) => stream.WriteAsync(pdf, token).AsTask(), ct);
            if (artifacts is not null) producedArtifact = content;
            await ensureCanContinue(ct);
            await RequireRequesterExportAccessAsync(report, ct);
            await PublishAsync(reportId, attemptVersion, "Completed", content, string.Empty, ct);
        }
        catch (Exception exception)
        {
            var failure = exception;
            if (exception is OperationCanceledException && ct.IsCancellationRequested)
            {
                // Distinguir la cancelación administrativa de la detención del servicio.
                try { await ensureCanContinue(CancellationToken.None); }
                catch (CertificationPdfControlException control) { failure = control; }
            }
            var paused = failure is OperationCanceledException || failure is CertificationPdfControlException { Cancelled: false };
            var cancelled = failure is CertificationPdfControlException { Cancelled: true };
            var error = cancelled ? "[PDF_CANCELLED] La exportación PDF fue cancelada."
                : "[PDF_GENERATION_FAILED] No se pudo generar el PDF. " + SafeFailure(failure);
            await PublishAsync(reportId, attemptVersion, paused ? "Pending" : cancelled ? "Cancelled" : "Failed", string.Empty, paused ? string.Empty : error, CancellationToken.None);
            if (!ReferenceEquals(failure, exception)) throw failure;
            throw;
        }
        finally
        {
            if (producedArtifact is not null)
                await UnpublishedReportArtifact.DiscardAsync(db, artifacts!, reportId, producedArtifact, logger);
        }
    }

    private async Task RequireRequesterExportAccessAsync(ReportRun report, CancellationToken ct)
    {
        var requester = await CertificationPdfRequester.ReadAsync(db, report.ExportRequestedBySysUserPublicId, ct, directory);
        var allowed = await CertificationPdfReportAccess.FilterAsync(db.ReportRuns.AsNoTracking(), db, requester, ct);
        if (!await allowed.AnyAsync(item => item.PublicId == report.PublicId, ct))
            throw new UnauthorizedAccessException("El usuario ya no tiene permiso para exportar este detalle de certificación.");
    }

    internal async Task PublishAsync(Guid id, byte[] attemptVersion, string status, string content, string error, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        ct.ThrowIfCancellationRequested();
        var current = await PdfMetadataQuery().SingleAsync(x => x.PublicId == id, ct);
        if (!current.RowVersion.SequenceEqual(attemptVersion))
        {
            if (current.Status is "Completed" or "Cancelled") return;
            throw new InvalidOperationException("Otro intento actualizó la exportación PDF. Se descartó la respuesta anterior.");
        }
        TrackPdfMetadata(current);
        current.Status = status;
        current.Content = content;
        current.Error = error;
        current.CompletedAt = status == "Pending" ? null : DateTimeOffset.UtcNow;
        current.UpdatedAt = DateTimeOffset.UtcNow;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            var latest = await db.ReportRuns.AsNoTracking().Where(x => x.PublicId == id).Select(x => x.Status).SingleAsync(ct);
            if (latest is not ("Completed" or "Cancelled"))
                throw new InvalidOperationException("Otro intento actualizó la exportación PDF. Se descartó la respuesta anterior.");
        }
    }

    private static string SafeFailure(Exception exception) => exception is InvalidOperationException or ArgumentException
        ? exception.Message : "Revise el diagnóstico del Worker y la disponibilidad de la plantilla y del navegador de impresión.";
}
