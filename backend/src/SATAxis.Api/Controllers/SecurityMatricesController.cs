using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using System.IO;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.Extensions.Options;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[NonController]
[ApiController]
[Route("api/securitymatrices")]
[ResourcePermission(SecurityMatrixPermissions.Read)]
public sealed class SecurityMatricesController : DynamicEntityQueryController<SecurityMatrix, SecurityMatrixDynamicQueryDto>
{
    private readonly ICrudService<SecurityMatrix> _crud;
    private readonly ISecurityMatrixService _matrixService;
    private readonly ISecurityMatrixExportQueryService _exports;
    private readonly IMatrixPublicBoundaryService _boundary;
    private readonly JsonSerializerOptions _jsonOptions;

    public SecurityMatricesController(
        ICrudService<SecurityMatrix> crud,
        ISecurityMatrixService matrixService,
        ISecurityMatrixExportQueryService exports,
        IMatrixPublicBoundaryService boundary,
        IDynamicEntityQueryService<SecurityMatrix> dynamicQueries,
        IOptions<JsonOptions>? jsonOptions = null
    )
        : base(crud, dynamicQueries)
    {
        _crud = crud;
        _matrixService = matrixService;
        _exports = exports;
        _boundary = boundary;
        _jsonOptions = jsonOptions?.Value.JsonSerializerOptions ?? new(JsonSerializerDefaults.Web);
    }

    [HttpGet]
    public async Task<ActionResult<PagedResult<SecurityMatrixResponse>>> List(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        [FromQuery] string? search = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] string? sortDir = null,
        CancellationToken cancellationToken = default
    )
    {
        var result = await _crud.ListAsync(new PagedRequest(page, pageSize, search, sortBy, sortDir), cancellationToken);
        await _matrixService.DecorateMatrixDeletionStateAsync(result.Items, cancellationToken);
        var items = await _boundary.ToMatrixResponsesAsync(result.Items, cancellationToken);
        return Ok(new PagedResult<SecurityMatrixResponse>(items, result.Total, result.Page, result.PageSize));
    }

    [HttpGet("{id}")]
    public async Task<ActionResult<SecurityMatrixResponse>> Get(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        var entity = await _crud.GetByPublicIdAsync(id, cancellationToken);
        if (entity is null)
        {
            return NotFound();
        }
        await _matrixService.DecorateMatrixDeletionStateAsync(new[] { entity }, cancellationToken);
        return Ok(await _boundary.ToMatrixResponseAsync(entity, cancellationToken));
    }

    [HttpPost]
    [ResourcePermission(SecurityMatrixPermissions.Create)]
    public async Task<ActionResult<SecurityMatrixResponse>> Create(
        [FromBody] SaveSecurityMatrixRequest request,
        CancellationToken cancellationToken
    )
    {
        var resolved = await _matrixService.CreateDefinitionAsync(request, cancellationToken);
        if (resolved.Status != OperationStatus.Success)
        {
            return this.ToOkOrErrorActionResult(resolved);
        }
        var response = resolved.Value!;
        return CreatedAtAction(nameof(Get), new { id = response.Id }, response);
    }

    [HttpPut("{id}")]
    [ResourcePermission(SecurityMatrixPermissions.UpdateAttributes)]
    public async Task<ActionResult<SecurityMatrixResponse>> Update(
        Guid id,
        [FromBody] PutSecurityMatrixRequest request,
        CancellationToken cancellationToken
    )
    {
        var result = await _matrixService.UpdateDefinitionAsync(id, request, cancellationToken);
        return this.ToOkOrErrorActionResult(result);
    }

    [HttpPatch("{id}")]
    [ResourcePermission(SecurityMatrixPermissions.UpdateAttributes)]
    public async Task<ActionResult<SecurityMatrixResponse>> Patch(Guid id, [FromBody] PatchRequest<PutSecurityMatrixRequest> request, CancellationToken cancellationToken)
    {
        var current = await _crud.GetByPublicIdAsync(id, cancellationToken);
        if (current is null) return NotFound();
        if (!current.RowVersion.SequenceEqual(request.RowVersion))
            return Conflict(new { error = "La Matriz cambió. Recargue y revise la edición." });
        PutSecurityMatrixRequest replacement;
        try
        {
            replacement = PartialUpdateContract<PutSecurityMatrixRequest>.Apply(
                PutSecurityMatrixRequest.From(await _boundary.ToMatrixResponseAsync(current, cancellationToken)), request, _jsonOptions);
        }
        catch (Exception error) when (error is JsonException or ValidationException)
        { return BadRequest(new { error = "Los cambios de la Matriz no son válidos." }); }
        return await Update(id, replacement, cancellationToken);
    }

    [HttpDelete("{id}")]
    [ResourcePermission(SecurityMatrixPermissions.Delete)]
    public async Task<IActionResult> Delete(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var reason = await OperationReasonCommandReader.ReadAsync(ControllerContext.HttpContext?.Request, cancellationToken);
            var response = await _matrixService.DeleteMatrixAsync(id, cancellationToken, reason);
            return StatusCode((int)response.Status, response.Value);
        }
        catch (JsonException) { return BadRequest(new { error = "El cuerpo de la operación no es JSON válido." }); }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [HttpPost("{id}/versions")]
    [ResourcePermission(SecurityMatrixPermissions.CreateVersion)]
    public async Task<ActionResult<SecurityMatrixVersionResponse>> CreateVersion(
        Guid id,
        [FromBody] CreateMatrixVersionRequest request,
        CancellationToken cancellationToken
    )
    {
        return Ok(await _matrixService.CreateVersionAsync(id, request.ChangeSummary, cancellationToken));
    }

    [HttpPost("{id}/submitapproval")]
    [ResourcePermission(SecurityMatrixPermissions.SubmitVersion)]
    public async Task<IActionResult> SubmitApproval(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var reason = await OperationReasonCommandReader.ReadAsync(ControllerContext.HttpContext?.Request, cancellationToken);
            var response = await _matrixService.SubmitForApprovalAsync(id, cancellationToken, reason);
            return StatusCode((int)response.Status, response.Value);
        }
        catch (JsonException) { return BadRequest(new { error = "El cuerpo de la operación no es JSON válido." }); }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [HttpPost("{id}/approve")]
    [ResourcePermission(SecurityMatrixPermissions.DecideVersion)]
    public async Task<IActionResult> Approve(
        Guid id,
        [FromBody] MatrixDecisionRequest request,
        CancellationToken cancellationToken
    )
    {
        var response = await _matrixService.ApproveAsync(id, request.Comment, cancellationToken);
        return StatusCode((int)response.Status, response.Value);
    }

    [HttpPost("{id}/reject")]
    [ResourcePermission(SecurityMatrixPermissions.DecideVersion)]
    public async Task<IActionResult> Reject(
        Guid id,
        [FromBody] MatrixDecisionRequest request,
        CancellationToken cancellationToken
    )
    {
        var response = await _matrixService.RejectAsync(id, request.Comment, cancellationToken);
        return StatusCode((int)response.Status, response.Value);
    }

    [HttpPost("{id}/publish")]
    [ResourcePermission(SecurityMatrixPermissions.PublishVersion)]
    public async Task<IActionResult> Publish(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        var response = await _matrixService.PublishAsync(id, cancellationToken);
        return StatusCode((int)response.Status, response.Value);
    }

    [HttpGet("{id}/compareversions")]
    public async Task<IActionResult> Compare(
        Guid id,
        [FromQuery] Guid? fromVersionId,
        [FromQuery] Guid? toVersionId,
        CancellationToken cancellationToken
    )
    {
        return Ok(await _matrixService.CompareVersionsAsync(id, fromVersionId, toVersionId, cancellationToken));
    }

    [HttpGet("{id}/exportcsv")]
    [ResourcePermission(SecurityMatrixPermissions.ExportCsv)]
    public async Task<IActionResult> ExportCsv(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        var data = await _exports.GetAsync(id, false, cancellationToken);
        if (data is null)
        {
            return NotFound();
        }
        var matrix = await _boundary.ToMatrixResponseAsync(data.Matrix, cancellationToken);
        var rows = await _boundary.ToRowResponsesAsync(data.Rows, cancellationToken);
        return File(WithUtf8Bom(BuildMatrixCsv(matrix, rows)), "text/csv; charset=utf-8", $"{SafeFileName(data.Matrix.Code)}.csv");
    }

    [HttpGet("{id}/downloadoriginal")]
    [ResourcePermission(SecurityMatrixPermissions.DownloadOriginal)]
    public async Task<IActionResult> DownloadOriginal(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        var data = await _exports.GetAsync(id, true, cancellationToken);
        if (data is null)
        {
            return NotFound();
        }
        if (data.OriginalFile is not null)
        {
            return File(data.OriginalFile.Content, data.OriginalFile.ContentType, string.IsNullOrWhiteSpace(data.OriginalFile.FileName) ? $"{SafeFileName(data.Matrix.Code)}-original.bin" : SafeFileName(data.OriginalFile.FileName));
        }
        var matrix = await _boundary.ToMatrixResponseAsync(data.Matrix, cancellationToken);
        var rows = await _boundary.ToRowResponsesAsync(data.Rows, cancellationToken);
        return File(WithUtf8Bom(BuildMatrixCsv(matrix, rows)), "text/csv; charset=utf-8", $"{SafeFileName(data.Matrix.Code)}.csv");
    }

    private static string BuildMatrixCsv(
        SecurityMatrixResponse matrix,
        IReadOnlyCollection<SecurityMatrixRowResponse> rows
    )
    {
        var header = new[]
        {
            "MatrixCode", "MatrixName", "RowNumber", "PersonId", "AccountId", "TechnicalPlatformId", "BusinessApplicationId", "OrganizationUnitId", "PositionId", "TechnicalAccessResourceId", "TechnicalRoleId", "TechnicalPermissionId", "ExpectedAccessType", "ValidFrom", "ValidTo", "SourceFile", "SourceSheet", "MatrixPattern", "DynamicValuesJson", "Status"
        };
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(';', header));

        if (rows.Count == 0)
        {
            var emptyRow = new string[header.Length];
            emptyRow[0] = Csv(matrix.Code);
            emptyRow[1] = Csv(matrix.Name);
            emptyRow[^2] = "{}";
            emptyRow[^1] = Csv(matrix.Status);
            sb.AppendLine(string.Join(';', emptyRow));
            return sb.ToString();
        }

        foreach (var row in rows)
        {
            sb.AppendLine(string.Join(';', new[]
            {
                Csv(matrix.Code), Csv(matrix.Name), row.RowNumber.ToString(), Csv(row.PersonId), Csv(row.AccountId), Csv(row.TechnicalPlatformId), Csv(row.BusinessApplicationId), Csv(row.OrganizationUnitId), Csv(row.PositionId), Csv(row.TechnicalAccessResourceId), Csv(row.TechnicalRoleId), Csv(row.TechnicalPermissionId), Csv(row.ExpectedAccessType), Csv(row.ValidFrom), Csv(row.ValidTo), Csv(row.SourceFile), Csv(row.SourceSheet), Csv(row.MatrixPattern), Csv(row.DynamicValuesJson), Csv(row.Status)
            }));
        }
        return sb.ToString();
    }

    private static string Csv(
        object? value
    )
    {
        var text = value switch
        {
            null => string.Empty,
            DateTimeOffset dto => dto.ToString("O"),
            DateTime dt => dt.ToString("O"),
            bool b => b ? "true" : "false",
            _ => Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty
        };
        var normalized = text.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ');
        return normalized.Contains(';') || normalized.Contains('"') ? $"\"{normalized.Replace("\"", "\"\"")}\"" : normalized;
    }

    private static byte[] WithUtf8Bom(
        string text
    )
    {
        var bom = Encoding.UTF8.GetPreamble();
        var data = Encoding.UTF8.GetBytes(text);
        var result = new byte[bom.Length + data.Length];
        Buffer.BlockCopy(bom, 0, result, 0, bom.Length);
        Buffer.BlockCopy(data, 0, result, bom.Length, data.Length);
        return result;
    }

    private static string SafeFileName(
        string? value
    )
    {
        var clean = string.IsNullOrWhiteSpace(value) ? "matriz" : Path.GetFileName(value.Trim());
        clean = clean.Replace('\r', '-').Replace('\n', '-');
        foreach (var ch in Path.GetInvalidFileNameChars())
        {
            clean = clean.Replace(ch, '-');
        }
        clean = clean.Trim(' ', '.', '-');
        if (clean.Length == 0)
        {
            clean = "matriz";
        }
        return clean.Length <= 180 ? clean : clean[..180];
    }
}
