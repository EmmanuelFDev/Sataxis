using SATAxis.Api.Diagnostics;
using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using SATAxis.Api.Middleware;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SATAxis.Api.Serialization;
using SATAxis.Api.Services;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Application.Operations;
using System.Text.Json;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/reports")]
public sealed class ReportsController : ControllerBase
{
    private readonly ICrudService<ReportDefinition> _crud;
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly IReportService _service;
    private readonly IDynamicEntityQueryService<ReportDefinition> _dynamicQueries;
    private readonly IResourcePermissionEvaluator? _permissions;
    private readonly IReportArtifactStore? _artifacts;
    private readonly IReportWorkbookPreviewService? _workbookPreview;
    private readonly GovernedOperationsRealtimeNotifier? _realtime;
    private readonly SATAxis.Api.Security.ReportDownloadLinks? _downloadLinks;
    public ReportsController(
        ICrudService<ReportDefinition> crud,
        IReportService service,
        IDynamicEntityQueryService<ReportDefinition> dynamicQueries,
        IOptions<JsonOptions>? jsonOptions = null,
        GovernedOperationsRealtimeNotifier? realtime = null,
        IReportArtifactStore? artifacts = null,
        IReportWorkbookPreviewService? workbookPreview = null,
        SATAxis.Api.Security.ReportDownloadLinks? downloadLinks = null,
        IResourcePermissionEvaluator? permissions = null
    )
    {
        _crud = crud;
        _service = service;
        _dynamicQueries = dynamicQueries;
        _permissions = permissions;
        _artifacts = artifacts;
        _workbookPreview = workbookPreview;
        _jsonOptions = jsonOptions?.Value.JsonSerializerOptions ?? new(JsonSerializerDefaults.Web);
        _realtime = realtime;
        _downloadLinks = downloadLinks;
    }

    [HttpGet]
    [ResourcePermission(ReportDefinitionPermissions.Read)]
    public async Task<ActionResult<PagedResult<ReportDefinitionResponse>>> List(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        [FromQuery] string? search = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] string? sortDir = null,
        CancellationToken cancellationToken = default
    )
    {
        var filters = Request.Query
            .Where(x => x.Key.StartsWith("filter.", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(
                x => x.Key["filter.".Length..],
                x => x.Value.ToString(),
                StringComparer.OrdinalIgnoreCase);
        var result = await _crud.ListAsync(
            new PagedRequest(page, pageSize, search, sortBy, sortDir, filters),
            cancellationToken);
        var items = await _service.ToDefinitionResponsesAsync(result.Items, cancellationToken);
        return Ok(new PagedResult<ReportDefinitionResponse>(items, result.Total, result.Page, result.PageSize));
    }

    [HttpGet("{id}")]
    [ResourcePermission(ReportDefinitionPermissions.Read)]
    public async Task<ActionResult<ReportDefinitionResponse>> Get(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        var entity = await _crud.GetByPublicIdAsync(id, cancellationToken);
        if (entity is null)
        {
            return NotFound();
        }
        return Ok(await _service.ToDefinitionResponseAsync(entity, cancellationToken));
    }

    [HttpPost]
    [ResourcePermission(ReportDefinitionPermissions.Read)]
    [ResourcePermission(ReportDefinitionPermissions.Create)]
    public async Task<ActionResult<ReportDefinitionResponse>> Create([FromBody] CreateReportDefinitionRequest request, CancellationToken cancellationToken)
    {
        try
        {
            System.ComponentModel.DataAnnotations.Validator.ValidateObject(request, new(request), true);
            var result = await _service.CreateDefinitionAsync(request, cancellationToken);
            return StatusCode((int)result.Status, result.Value);
        }
        catch (System.ComponentModel.DataAnnotations.ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [HttpPut("{id}")]
    [ResourcePermission(ReportDefinitionPermissions.Read)]
    [ResourcePermission(ReportDefinitionPermissions.UpdateAttributes, ReportDefinitionPermissions.Activate, ReportDefinitionPermissions.Deactivate)]
    public async Task<ActionResult<ReportDefinitionResponse>> Replace(Guid id, [FromBody] PutReportDefinitionRequest request, CancellationToken cancellationToken)
    {
        try
        {
            System.ComponentModel.DataAnnotations.Validator.ValidateObject(request, new(request), true);
            var result = await _service.SaveDefinitionAsync(id, request, cancellationToken);
            return StatusCode((int)result.Status, result.Value);
        }
        catch (ResourceVersionConflictException error) { return Conflict(await SATAxis.Api.Diagnostics.GovernedConflict.ResponseAsync(HttpContext, error)); }
        catch (System.ComponentModel.DataAnnotations.ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [HttpPost("{id}/update")]
    [ResourcePermission(ReportDefinitionPermissions.Read)]
    [ResourcePermission(ReportDefinitionPermissions.UpdateAttributes, ReportDefinitionPermissions.Activate, ReportDefinitionPermissions.Deactivate)]
    public Task<ActionResult<ReportDefinitionResponse>> ReplaceViaPost(Guid id, [FromBody] PutReportDefinitionRequest request, CancellationToken cancellationToken)
        => Replace(id, request, cancellationToken);

    [HttpPatch("{id}")]
    [ResourcePermission(ReportDefinitionPermissions.Read)]
    [ResourcePermission(ReportDefinitionPermissions.UpdateAttributes, ReportDefinitionPermissions.Activate, ReportDefinitionPermissions.Deactivate)]
    public async Task<ActionResult<ReportDefinitionResponse>> Patch(Guid id, [FromBody] PatchRequest<PutReportDefinitionRequest> request, CancellationToken cancellationToken)
    {
        var current = await _crud.GetByPublicIdAsync(id, cancellationToken);
        if (current is null) return NotFound();
        if (!current.RowVersion.SequenceEqual(request.RowVersion)) return Conflict(new { error = "El Reporte cambió. Recargue los datos antes de guardar." });
        try { return await Replace(id, PartialUpdateContract<PutReportDefinitionRequest>.Apply(PutReportDefinitionRequest.From(current), request, _jsonOptions), cancellationToken); }
        catch (Exception error) when (error is JsonException or System.ComponentModel.DataAnnotations.ValidationException)
        { return BadRequest(new { error = "Los cambios de la Definición de Reporte no son válidos." }); }
    }

    [HttpDelete("{id}")]
    [ResourcePermission(ReportDefinitionPermissions.Read)]
    [ResourcePermission(ReportDefinitionPermissions.Delete)]
    public async Task<IActionResult> Delete(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var operationReason = await OperationReasonCommandReader.ReadAsync(ControllerContext.HttpContext?.Request, cancellationToken);
            var response = await _service.DeleteDefinitionAsync(id, cancellationToken, operationReason);
            if ((int)response.Status < StatusCodes.Status400BadRequest && _realtime is not null)
            {
                await _realtime.PublishListCompositionAsync(ModelActionExecutionPolicies.ReportDefinitionEntityType, id, cancellationToken);
            }
            return ToActionResult(response);
        }
        catch (Exception error) when (error is JsonException or System.ComponentModel.DataAnnotations.ValidationException)
        { return BadRequest(new { error = error.Message }); }
    }

    [HttpPost("{id}/delete")]
    [ResourcePermission(ReportDefinitionPermissions.Read)]
    [ResourcePermission(ReportDefinitionPermissions.Delete)]
    public async Task<IActionResult> DeleteViaPost(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        return await Delete(id, cancellationToken);
    }

    [HttpPost("search")]
    [ResourcePermission(ReportDefinitionPermissions.Read)]
    [DynamicEntityQueryModelStateFilter]
    [CancellableQuery]
    public async Task<ActionResult<JsonElement>> Search(
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] EntityGetManyDto? request, CancellationToken ct) =>
        Ok(await DynamicEntityQueryExecution.SearchAsync<ReportDefinition, ReportDefinitionDynamicQueryDto>(_dynamicQueries, request, ct));

    [HttpPost("{id}")]
    [ResourcePermission(ReportDefinitionPermissions.Read)]
    [DynamicEntityQueryModelStateFilter]
    [CancellableQuery]
    public async Task<ActionResult<JsonElement>> GetDynamicById(string id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] EntityGetSingleDto? request, CancellationToken ct) =>
        Ok(await DynamicEntityQueryExecution.GetByIdAsync<ReportDefinition, ReportDefinitionDynamicQueryDto>(_dynamicQueries, id, request, ct));

    [HttpGet("capabilities")]
    [ResourcePermission(ReportCenterPermissions.Read)]
    public async Task<IActionResult> Capabilities(CancellationToken ct)
    {
        var grants = _permissions is null ? new HashSet<string>(StringComparer.Ordinal)
            : (await _permissions.ReadCurrentAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var readable = ReportSourcePermissions.ReadByCode.Where(source => source.Value.All(grants.Contains)).Select(source => source.Key);
        return Ok(new { reports = readable.Select(code => new { code,
            canExport = ReportSourcePermissions.RequireFor(code, export: true).All(grants.Contains) }) });
    }

    [ResourcePermission(ReportCenterPermissions.Read)]
    [HttpGet("definitions")] public async Task<IActionResult> Definitions(
        [FromQuery] string[]? codes,
        CancellationToken ct
    )
    {
        try { return Ok(await _service.GetDefinitionsAsync(codes ?? [], ct)); }
        catch (ArgumentException exception) { return BadRequest(new { message = exception.Message }); }
    }

    [HttpGet("filter-options")]
    [ResourcePermission(ReportCenterPermissions.Read)]
    [ResourcePermission(ChangeTaskPermissions.Read)]
    public IActionResult FilterOptions([FromQuery] string reportCode, [FromQuery] string filter)
    {
        if (reportCode.Equals("APPROVAL_HISTORY", StringComparison.OrdinalIgnoreCase)
            && filter.Equals("accion", StringComparison.OrdinalIgnoreCase))
        {
            return Ok(AccessTaskOperationLabels.ApprovalFilterOptions
                .Select(label => new { value = label, label }));
        }

        return BadRequest(new { message = "El filtro solicitado no tiene un catálogo de opciones." });
    }

    [HttpPost("query")]
    [EnableRateLimiting(SATAxis.Api.Security.ReportRequestLimits.Direct)]
    [ResourcePermission(ReportCenterPermissions.Read)]
    [CancellableQuery]
    public async Task<IActionResult> Query(
        [FromBody] ReportQueryRequest request,
        CancellationToken ct
    )
    {
        try
        {
            return Ok(await _service.QueryAsync(request, ct));
        }
        catch (ReportDefinitionExecutionBlockedException ex)
        {
            return Conflict(new
            {
                code = ex.Code,
                entity = ModelActionExecutionPolicies.ReportDefinitionEntityType,
                ex.DeletionTaskId,
                message = ex.Message
            });
        }
    }

    [HttpPost("exports")]
    [ResourcePermission(ReportCenterPermissions.Read)]
    [ResourcePermission(ReportCenterPermissions.Export)]
    public async Task<IActionResult> Export(
        [FromBody] ReportExportRequest request,
        CancellationToken ct
    )
    {
        try
        {
            return Accepted(await _service.RequestExportAsync(request, ct));
        }
        catch (ReportDefinitionExecutionBlockedException ex)
        {
            return Conflict(new
            {
                code = ex.Code,
                entity = ModelActionExecutionPolicies.ReportDefinitionEntityType,
                ex.DeletionTaskId,
                message = ex.Message
            });
        }
        catch (ArgumentException ex) { return BadRequest(new { message = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { message = ex.Message }); }
        catch (UnauthorizedAccessException ex) { return StatusCode(403, new { message = ex.Message }); }
    }

    [HttpGet("exports/{requestId}")]
    [ResourcePermission(ReportCenterPermissions.Read)]
    [ResourcePermission(ReportCenterPermissions.Export)]
    public async Task<IActionResult> ExportStatus(
        Guid requestId,
        CancellationToken ct
    )
    {
        return await _service.FindExportAsync(requestId, ct) is { } result ? Ok(result) : NotFound();
    }
    [HttpPost("generate")]
    [ResourcePermission(ReportCenterPermissions.Read)]
    [ResourcePermission(ReportCenterPermissions.Export)]
    [EnableRateLimiting(SATAxis.Api.Security.ReportRequestLimits.Direct)]
    public async Task<IActionResult> Generate(
        [FromBody] GenerateReportRequest request,
        CancellationToken ct
    )
    {
        try
        {
            return Ok(await _service.GenerateAsync(request, ct));
        }
        catch (ReportDefinitionExecutionBlockedException ex)
        {
            return Conflict(new
            {
                code = ex.Code,
                entity = ModelActionExecutionPolicies.ReportDefinitionEntityType,
                ex.DeletionTaskId,
                message = ex.Message
            });
        }
    }

    [HttpGet("runs")]
    [ResourcePermission(ReportRunPermissions.Read)]
    public async Task<IActionResult> Runs(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 100,
        [FromQuery] string? search = null,
        CancellationToken ct = default,
        [FromQuery] string? format = null,
        [FromQuery] string? status = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] string? sortDir = null,
        [FromQuery] string? entityType = null,
        [FromQuery] DateOnly? requestedFrom = null,
        [FromQuery] DateOnly? requestedTo = null,
        [FromQuery] DateOnly? completedFrom = null,
        [FromQuery] DateOnly? completedTo = null
    )
    {
        var result = await _service.SearchRunsAsync(
            page, pageSize, search, ct, format, status, sortBy, sortDir,
            entityType, requestedFrom, requestedTo, completedFrom, completedTo);
        var items = result.Items.Select(x =>
        {
            var presentation = ReportRunPresentationCatalog.Resolve(x.ReportCode);
            return new
            {
                id = x.PublicId,
                x.RunNumber,
                x.ReportCode,
                presentation.ReportName,
                presentation.EntityType,
                presentation.EntityLabel,
                x.Format,
                x.Status,
                x.ContentType,
                x.RequestedAt,
                x.CompletedAt,
                x.DateFrom,
                x.DateTo,
                x.FiltersJson,
                x.Error
            };
        });
        var entityOptions = ReportRunPresentationCatalog.EntityOptions.Select(item => new
        {
            value = item.EntityType,
            label = item.EntityLabel
        });
        return Ok(new { items, result.Total, result.Page, result.PageSize, entityOptions });
    }

    [ResourcePermission(ReportRunPermissions.Read)]
    [HttpGet("runs/{id}")] public async Task<IActionResult> Run(
        Guid id,
        CancellationToken ct
    )
    {
        var canReadContent = _permissions is not null
            && (await _permissions.ReadCurrentAsync(ct)).Contains(ReportRunPermissions.Download, StringComparer.Ordinal);
        var run = canReadContent ? await _service.GetRunAsync(id, ct) : await _service.GetRunMetadataAsync(id, ct);
        return run is not null ? Ok(ToPublicRun(run, canReadContent)) : NotFound();
    }
    [HttpGet("runs/{id}/workbook-preview")]
    [ResourcePermission(ReportRunPermissions.Read)]
    [ResourcePermission(ReportRunPermissions.Download)]
    public async Task<IActionResult> WorkbookPreview(
        Guid id,
        [FromQuery] int sheet = 0,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25,
        CancellationToken ct = default)
    {
        var run = await _service.GetRunAsync(id, ct);
        if (run is null) return NotFound();
        if (run.Status != "Completed") return Conflict(new { message = "La exportación no está completada." });
        if (run.Format?.ToUpperInvariant() is not ("EXCEL" or "XLS" or "XLSX"))
            return BadRequest(new { message = "La exportación no es un archivo Excel." });
        if (_workbookPreview is null)
            return Problem(statusCode: 500, title: "No se pudo abrir el archivo Excel", detail: "El lector de archivos no está disponible.");
        try
        {
            Response.Headers.CacheControl = "no-store";
            return Ok(await _workbookPreview.ReadAsync(run, sheet, page, pageSize, ct));
        }
        catch (ArgumentOutOfRangeException)
        {
            return BadRequest(new { message = "La hoja solicitada no existe." });
        }
        catch (FileNotFoundException exception)
        {
            return Problem(statusCode: 404, title: "No se pudo abrir el archivo Excel", detail: exception.Message);
        }
        catch (InvalidDataException exception)
        {
            return Problem(statusCode: 500, title: "No se pudo abrir el archivo Excel", detail: exception.Message);
        }
    }
    public sealed record DownloadLinkRequest(string FileName);

    [HttpPost("runs/{id}/download-link")]
    [ResourcePermission(ReportRunPermissions.Read)]
    [ResourcePermission(ReportRunPermissions.Download)]
    public async Task<IActionResult> DownloadLink(Guid id, [FromBody] DownloadLinkRequest request,
        [FromServices] ICurrentSysUserService actor, CancellationToken ct)
    {
        try { await _service.ValidateCurrentDownloadPermissionAsync(ct); }
        catch (UnauthorizedAccessException) { return Forbid(); }
        var run = await _service.GetRunAsync(id, ct);
        if (run is null) return NotFound();
        if (run.Status != "Completed") return Conflict(new { message = "La exportación no está completada." });
        if (_downloadLinks is null) return Problem(statusCode: 500, title: "No se pudo preparar la descarga.");
        var authorization = Request.Headers.Authorization.ToString();
        if (!authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
            || actor.SysUserPublicId is not Guid actorId) return Unauthorized();
        if (request.FileName is null || request.FileName.Length > 256) return BadRequest(new { message = "El nombre del archivo no es válido." });
        Response.Headers.CacheControl = "no-store";
        return Ok(_downloadLinks.Create(id, authorization[7..], request.FileName, actorId));
    }

    [HttpGet("runs/{id}/download-status/{deliveryId}")]
    [ResourcePermission(ReportRunPermissions.Read)]
    public async Task<IActionResult> DownloadStatus(Guid id, Guid deliveryId,
        [FromServices] ICurrentSysUserService actor, CancellationToken ct)
    {
        if (actor.SysUserPublicId is not Guid actorId) return Unauthorized();
        if (_downloadLinks is null) return NotFound();
        Response.Headers.CacheControl = "no-store";
        var status = await _downloadLinks.WaitForDeliveryAsync(id, deliveryId, actorId, ct);
        return status.HasValue ? Ok(new { status = status.Value }) : NotFound();
    }

    [HttpGet("runs/{id}/download")]
    [HttpPost("runs/{id}/download")]
    [ResourcePermission(ReportRunPermissions.Read)]
    [ResourcePermission(ReportRunPermissions.Download)]
    [RequestSizeLimit(32768)]
    [TypeFilter(typeof(SATAxis.Api.Security.DownloadPermissionFilter), Arguments = new object[] { SATAxis.Api.Security.DownloadSource.Report })]
    public async Task<IActionResult> Download(
        Guid id,
        CancellationToken ct
    )
    {
        try { await _service.ValidateCurrentDownloadPermissionAsync(ct); }
        catch (UnauthorizedAccessException) { return Forbid(); }
        var reportRun = await _service.GetRunAsync(id, ct);
        if (reportRun is null)
        {
            return NotFound();
        }
        if (reportRun.Status != "Completed")
            return Conflict(new { message = "La exportación no está completada y no se puede descargar." });
        const string base64Prefix = "base64:";
        var content = reportRun.Content ?? string.Empty;
        if (content.StartsWith("database:", StringComparison.Ordinal))
        {
            var stored = await _service.OpenRunContentAsync(id, ct);
            if (stored is null) return NotFound();
            var storedExtension = reportRun.ContentType == "application/pdf" ? "pdf" : reportRun.Format.ToUpperInvariant() switch
            { "EXCEL" or "XLSX" => "xlsx", "XLS" => "xls", "CSV" => "csv", "JSON" => "json", "TXT" => "txt", _ => "html" };
            Response.Headers.CacheControl = "no-store";
            return File(stored, reportRun.ContentType, _downloadLinks?.ReadFileName(Request) ?? $"sataxis-{reportRun.ReportCode}-{reportRun.RunNumber}.{storedExtension}");
        }
        if (content.StartsWith("artifact:", StringComparison.Ordinal))
        {
            if (_artifacts is null)
                return Problem(statusCode: 500, title: "No se pudo descargar el reporte", detail: "El almacenamiento de archivos no está disponible.");
            var artifact = await _artifacts.OpenReadAsync(content, ct);
            if (artifact is null)
                return Problem(statusCode: 500, title: "No se pudo descargar el reporte", detail: "El archivo generado ya no está disponible.");
            var artifactExtension = reportRun.Format?.ToUpperInvariant() switch
            {
                "CSV" => "csv",
                "JSON" => "json",
                "TXT" => "txt",
                "EXCEL" => "xlsx",
                "XLSX" => "xlsx",
                "XLS" => "xls",
                "PDF" when reportRun.ContentType == "application/pdf" => "pdf",
                "PDF" => "html",
                _ => "html"
            };
            var artifactName = $"sataxis-{reportRun.ReportCode}-{DateTimeOffset.UtcNow:yyyyMMddHHmmss}.{artifactExtension}";
            Response.Headers.CacheControl = "no-store";
            return File(artifact, reportRun.ContentType ?? "application/octet-stream", _downloadLinks?.ReadFileName(Request) ?? artifactName);
        }
        var isPdf = reportRun.ContentType == "application/pdf";
        if (isPdf && !content.StartsWith(base64Prefix, StringComparison.Ordinal))
            return Problem("El contenido PDF almacenado no es válido.", statusCode: 500);
        var isBinaryWorkbook = reportRun.Format?.ToUpperInvariant() is "EXCEL" or "XLS" or "XLSX"
            && content.StartsWith(base64Prefix, StringComparison.Ordinal);
        byte[] payload;
        try
        {
            payload = isBinaryWorkbook || isPdf
                ? Convert.FromBase64String(content[base64Prefix.Length..])
                : System.Text.Encoding.UTF8.GetBytes(content);
        }
        catch (FormatException)
        {
            return Problem(
                statusCode: StatusCodes.Status500InternalServerError,
                title: "No se pudo descargar el reporte",
                detail: "El contenido binario guardado para esta ejecución de reporte no es válido.");
        }
        if (isPdf && (payload.Length < 5 || !payload.AsSpan(0, 5).SequenceEqual("%PDF-"u8)))
            return Problem(statusCode: 500, title: "El contenido guardado no es un PDF válido.");
        var extension = isPdf ? "pdf" : reportRun.Format?.ToUpperInvariant() switch { "CSV" => "csv", "JSON" => "json", "TXT" => "txt", "EXCEL" when isBinaryWorkbook => "xlsx", "EXCEL" or "XLS" => "xls", "XLSX" => "xlsx", _ => "html" };
        var fileName = isPdf ? $"sataxis-certificacion-{reportRun.RunNumber}.pdf" : $"sataxis-{reportRun.ReportCode}-{DateTimeOffset.UtcNow:yyyyMMddHHmmss}.{extension}";
        Response.Headers.CacheControl = "no-store";
        return File(payload, reportRun.ContentType ?? "text/plain", _downloadLinks?.ReadFileName(Request) ?? fileName);
    }
    private static object ToPublicRun(
        ReportRun run,
        bool canReadContent
    )
    {
        var presentation = ReportRunPresentationCatalog.Resolve(run.ReportCode);
        return new
               {
                   id = run.PublicId,
                   run.RunNumber,
                   run.ReportCode,
                   presentation.ReportName,
                   presentation.EntityType,
                   presentation.EntityLabel,
                   run.Format,
                   run.Status,
                   run.ContentType,
                   run.RequestedAt,
                   run.CompletedAt,
                   run.DateFrom,
                   run.DateTo,
                   run.FiltersJson,
                   Content = !canReadContent || run.Content.StartsWith("artifact:", StringComparison.Ordinal) || run.Content.StartsWith("database:", StringComparison.Ordinal)
                       ? string.Empty : run.Content,
                   run.Error
               };
    }

    private ObjectResult ToActionResult(
        UseCaseResponse response
    )
    {
        return StatusCode((int)response.Status, response.Value);
    }
}
