using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.Serialization;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Application.Operations;
using System.Text.Json;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[NonController]
[ApiController]
[Route("api/legacydisabled/matriximports")]
[ResourcePermission(MatrixImportPermissions.Read)]
public sealed class MatrixImportsController : ControllerBase
{
    private readonly IMatrixImportService _service;
    public MatrixImportsController(
        IMatrixImportService service
    )
    {
        _service = service;
    }

    [HttpPost("upload")]
    [ResourcePermission(MatrixImportPermissions.Prepare)]
    public async Task<IActionResult> Upload(
        [FromBody] UploadMatrixImportRequest request,
        CancellationToken ct
    )
    {
        return Ok(await _service.UploadAsync(request, ct));
    }
    [HttpGet("{id}")] public async Task<IActionResult> Get(
        Guid id,
        CancellationToken ct
    )
    {
        return (await _service.GetSummaryAsync(id, ct)) is { } x ? Ok(x) : NotFound();
    }
    [HttpGet("{id}/preview")] public async Task<IActionResult> Preview(
        Guid id,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        [FromQuery] string? sheet = null,
        CancellationToken ct = default
    )
    {
        return (await _service.PreviewAsync(id, page, pageSize, sheet, ct)) is { } x ? Ok(x) : NotFound();
    }
    [HttpGet("{id}/detectcolumns")]
    [ResourcePermission(MatrixImportPermissions.Prepare)]
    public async Task<IActionResult> Detect(
        Guid id,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        [FromQuery] string? sheet = null,
        CancellationToken ct = default
    )
    {
        return (await _service.DetectColumnsAsync(id, page, pageSize, sheet, ct)) is { } x ? Ok(x) : NotFound();
    }
    [HttpPost("{id}/detectcolumns")]
    [ResourcePermission(MatrixImportPermissions.Prepare)]
    public Task<IActionResult> DetectPost(
        Guid id,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        [FromQuery] string? sheet = null,
        CancellationToken ct = default
    )
    {
        return Detect(id, page, pageSize, sheet, ct);
    }
    [HttpGet("{id}/analyze")]
    [ResourcePermission(MatrixImportPermissions.Prepare)]
    public async Task<IActionResult> Analyze(
        Guid id,
        CancellationToken ct
    )
    {
        return (await _service.AnalyzeAsync(id, ct)) is { } x ? Ok(x) : NotFound();
    }
    [HttpGet("{id}/analysis")] public Task<IActionResult> Analysis(
        Guid id,
        CancellationToken ct
    )
    {
        return Analyze(id, ct);
    }
    [HttpPost("{id}/mapfields")]
    [ResourcePermission(MatrixImportPermissions.Prepare)]
    public async Task<IActionResult> Map(
        Guid id,
        [FromBody] MapMatrixFieldsRequest request,
        CancellationToken ct
    )
    {
        return (await _service.MapFieldsAsync(id, request, ct)) is { } x ? Ok(x) : NotFound();
    }
    [HttpPost("{id}/validate")]
    [ResourcePermission(MatrixImportPermissions.Prepare)]
    public async Task<IActionResult> Validate(
        Guid id,
        CancellationToken ct
    )
    {
        return (await _service.ValidateAsync(id, ct)) is { } x ? Ok(x) : NotFound();
    }
    [HttpGet("{id}/warnings")] public async Task<IActionResult> Warnings(
        Guid id,
        CancellationToken ct
    )
    {
        return Ok(await _service.GetPublicWarningsAsync(id, ct));
    }
    [HttpGet("{id}/changes")] public async Task<IActionResult> Changes(
        Guid id,
        CancellationToken ct
    )
    {
        return Ok(await _service.GetPublicChangesAsync(id, ct));
    }
    [HttpPost("{id}/commit")]
    [ResourcePermission(MatrixImportPermissions.Commit)]
    public async Task<IActionResult> Commit(
        Guid id,
        CancellationToken ct
    )
    {
        try
        {
            var reason = await OperationReasonCommandReader.ReadAsync(ControllerContext.HttpContext?.Request, ct);
            return (await _service.CommitAsync(id, reason, ct)) is { } x ? Ok(x) : NotFound();
        }
        catch (JsonException) { return BadRequest(new { error = "El cuerpo de la operación no es JSON válido." }); }
        catch (System.ComponentModel.DataAnnotations.ValidationException error) { return BadRequest(new { error = error.Message }); }
    }
    [HttpPost("{id}/cancel")]
    [ResourcePermission(MatrixImportPermissions.Cancel)]
    public async Task<IActionResult> Cancel(
        Guid id,
        CancellationToken ct
    )
    {
        try
        {
            var reason = await OperationReasonCommandReader.ReadAsync(ControllerContext.HttpContext?.Request, ct);
            return Ok(new { cancelled = await _service.CancelAsync(id, reason, ct) });
        }
        catch (JsonException) { return BadRequest(new { error = "El cuerpo de la operación no es JSON válido." }); }
        catch (System.ComponentModel.DataAnnotations.ValidationException error) { return BadRequest(new { error = error.Message }); }
    }
    [HttpGet("{id}/downloadfile")]
    [ResourcePermission(MatrixImportPermissions.DownloadSource)]
    public async Task<IActionResult> DownloadFile(
        Guid id,
        CancellationToken ct
    )
    {
        var file = await _service.GetOriginalFileAsync(id, ct);
        if (file is null)
        {
            return NotFound();
        }
        var bytes = DecodeFileContent(file.ContentBase64);
        if (bytes.Length == 0)
        {
            return NotFound();
        }
        var contentType = string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType;
        var fileName = SafeDownloadFileName(file.FileName, $"matriz-{id}.bin");
        return File(bytes, contentType, fileName);
    }

    [HttpGet("templates/{templateId}/download")]
    [ResourcePermission(MatrixImportPermissions.DownloadSource)]
    public async Task<IActionResult> DownloadTemplate(
        Guid templateId,
        CancellationToken ct
    )
    {
        return File(System.Text.Encoding.UTF8.GetBytes(await _service.DownloadTemplateAsync(templateId, ct)), "text/csv", "template.csv");
    }

    private static byte[] DecodeFileContent(
        string? content
    )
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return Array.Empty<byte>();
        }
        try { return Convert.FromBase64String(content); }
        catch (FormatException) { return System.Text.Encoding.UTF8.GetBytes(content); }
    }

    private static string SafeDownloadFileName(
        string? value,
        string fallback
    )
    {
        var clean = string.IsNullOrWhiteSpace(value) ? fallback : System.IO.Path.GetFileName(value.Trim());
        clean = clean.Replace('\r', '-').Replace('\n', '-');
        foreach (var ch in System.IO.Path.GetInvalidFileNameChars())
        {
            clean = clean.Replace(ch, '-');
        }
        clean = clean.Trim(' ', '.', '-');
        if (clean.Length == 0)
        {
            clean = fallback;
        }
        return clean.Length <= 180 ? clean : clean[..180];
    }
}
