using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using SATAxis.Api.Diagnostics;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auditing;
using SATAxis.Application.DynamicQueries;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/auditlogs")]
[ResourcePermission(AuditLogPermissions.Read)]
public sealed class AuditLogsController : ControllerBase
{
    private const string ChangeReferencePurpose = "SATAxis.AuditLog.Changes.v1";
    private readonly IAuditLogApplicationService _audit;
    private readonly IDynamicEntityQueryService<AuditLog> _dynamicQueries;
    private readonly IResourcePermissionEvaluator? _permissions;
    public AuditLogsController(
        IAuditLogApplicationService audit,
        IDynamicEntityQueryService<AuditLog> dynamicQueries,
        IResourcePermissionEvaluator? permissions = null
    )
    {
        _audit = audit;
        _dynamicQueries = dynamicQueries;
        _permissions = permissions;
    }

    [HttpPost("search")]
    [ResourcePermission(AuditLogPermissions.ReadTechnical)]
    [ResourcePermission(AuditLogPermissions.ReadDetails)]
    [SATAxis.Api.Middleware.CancellableQuery]
    [DynamicEntityQueryModelStateFilter]
    public async Task<ActionResult<System.Text.Json.JsonElement>> Search(
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] EntityGetManyDto? request, CancellationToken ct) =>
        Ok(await DynamicEntityQueryExecution.SearchAsync<AuditLog, AuditLogDynamicQueryDto>(_dynamicQueries, request, ct));

    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        [FromQuery] string? search = null,
        [FromQuery] string? category = null,
        [FromQuery] string? result = null,
        [FromQuery] string? module = null,
        [FromQuery] string? severity = null,
        [FromQuery] string? correlationId = null,
        [FromQuery] DateTimeOffset? from = null,
        [FromQuery] DateTimeOffset? to = null,
        [FromQuery] bool includeTechnical = false,
        CancellationToken cancellationToken = default,
        [FromQuery] string? sortBy = null,
        [FromQuery] string? sortDir = null,
        [FromServices] IDataProtectionProvider? dataProtection = null
    )
    {
        if (includeTechnical && _permissions is not null)
            await _permissions.RequireAsync([AuditLogPermissions.ReadTechnical], cancellationToken);
        var grants = _permissions is null ? null : await _permissions.ReadCurrentAsync(cancellationToken);
        var canReadDetails = grants is null || grants.Contains(AuditLogPermissions.ReadDetails, StringComparer.Ordinal);
        var data = await _audit.SearchAsync(new AuditLogSearchRequest(page, pageSize, search, category, result, module, severity, correlationId, from, to, includeTechnical, sortBy, sortDir), cancellationToken);
        var reasons = await _audit.ReadReasonPresentationsAsync(data.Items, cancellationToken);
        var reservations = await _audit.ReadPersonCreationReservationIdsAsync(data.Items, cancellationToken);
        var changeSummaries = _audit.ReadChangeSummaries(data.Items);
        var protector = dataProtection?.CreateProtector(ChangeReferencePurpose);
        var items = data.Items.Select(x => new
        {
            x.Timestamp,
            x.Username,
            x.Action,
            x.TargetEntityType,
            x.TargetEntityPublicId,
            x.Result,
            x.IpAddress,
            x.CorrelationId,
            x.EventCode,
            x.Module,
            x.Category,
            x.Severity,
            x.EventType,
            x.Message,
            x.Source,
            x.RequestPath,
            x.HttpMethod,
            x.ErrorCode,
            x.Justification,
            ReasonPresentation = reasons.GetValueOrDefault(x.Id),
            ChangeSummary = canReadDetails ? changeSummaries.GetValueOrDefault(x.Id)?.Text : null,
            ChangeCount = changeSummaries.GetValueOrDefault(x.Id)?.ChangeCount ?? 0,
            IsDataChange = AuditActionCatalog.IsDataChange(x),
            IsPersonCreationReservation = reservations.Contains(x.Id),
            ChangeReference = canReadDetails ? protector?.Protect((includeTechnical ? "T:" : "B:")
                + x.Id.ToString(CultureInfo.InvariantCulture)) : null,
            OldValuesJson = canReadDetails ? x.OldValuesJson : null,
            NewValuesJson = canReadDetails ? x.NewValuesJson : null
        });
        return Ok(new { items, data.Total, data.Page, data.PageSize });
    }

    [HttpGet("changes")]
    [ResourcePermission(AuditLogPermissions.ReadDetails)]
    public async Task<IActionResult> Changes(
        [FromQuery] string reference, [FromServices] IDataProtectionProvider dataProtection, CancellationToken cancellationToken)
    {
        string idText;
        try
        {
            idText = dataProtection.CreateProtector(ChangeReferencePurpose).Unprotect(reference);
        }
        catch (CryptographicException)
        {
            return NotFound();
        }
        if (idText.StartsWith("T:", StringComparison.Ordinal))
        {
            if (_permissions is not null)
                await _permissions.RequireAsync([AuditLogPermissions.ReadTechnical], cancellationToken);
        }
        else if (!idText.StartsWith("B:", StringComparison.Ordinal)) return NotFound();
        if (!long.TryParse(idText.AsSpan(2), NumberStyles.None, CultureInfo.InvariantCulture, out var id)) return NotFound();

        var changes = await _audit.ReadChangesAsync(id, cancellationToken);
        return changes is null ? NotFound() : Ok(changes);
    }

    [HttpGet("categories")]
    public IActionResult Categories()
    {
        return Ok(new[] { "Conexion", "Actividad", "CambioDatos", "CargaInformacion", "Certificacion", "Remediacion", "Reporte" });
    }

    [HttpGet("export.csv")]
    [TypeFilter(typeof(DownloadPermissionFilter), Arguments = new object[] { DownloadSource.Audit })]
    [ResourcePermission(AuditLogPermissions.Export)]
    [ResourcePermission(AuditLogPermissions.ReadDetails)]
    public async Task<FileContentResult> ExportCsv(
        [FromQuery] bool includeTechnical = false,
        [FromQuery] string? search = null, [FromQuery] string? category = null,
        [FromQuery] string? result = null, [FromQuery] string? module = null,
        [FromQuery] string? severity = null, [FromQuery] string? correlationId = null,
        [FromQuery] DateTimeOffset? from = null, [FromQuery] DateTimeOffset? to = null,
        [FromQuery] string? sortBy = null, [FromQuery] string? sortDir = null,
        CancellationToken cancellationToken = default
    )
    {
        return await Export("csv", includeTechnical, cancellationToken, search, category, result,
            module, severity, correlationId, from, to, sortBy, sortDir);
    }

    [HttpGet("export")]
    [TypeFilter(typeof(DownloadPermissionFilter), Arguments = new object[] { DownloadSource.Audit })]
    [ResourcePermission(AuditLogPermissions.Export)]
    [ResourcePermission(AuditLogPermissions.ReadDetails)]
    public async Task<FileContentResult> Export(
        [FromQuery] string format = "csv",
        [FromQuery] bool includeTechnical = false,
        CancellationToken cancellationToken = default,
        [FromQuery] string? search = null, [FromQuery] string? category = null,
        [FromQuery] string? result = null, [FromQuery] string? module = null,
        [FromQuery] string? severity = null, [FromQuery] string? correlationId = null,
        [FromQuery] DateTimeOffset? from = null, [FromQuery] DateTimeOffset? to = null,
        [FromQuery] string? sortBy = null, [FromQuery] string? sortDir = null
    )
    {
        if (includeTechnical && _permissions is not null)
            await _permissions.RequireAsync([AuditLogPermissions.ReadTechnical], cancellationToken);
        var request = new AuditLogSearchRequest(1, 5000, search, category, result, module, severity, correlationId, from, to, includeTechnical, sortBy, sortDir);
        var rows = await _audit.ExportAsync(includeTechnical, cancellationToken: cancellationToken, request: request);
        var reasons = await _audit.ReadReasonPresentationsAsync(rows, cancellationToken);
        var changeSummaries = _audit.ReadChangeSummaries(rows);
        var normalizedFormat = string.IsNullOrWhiteSpace(format) ? "csv" : format.Trim().ToLowerInvariant();
        if (normalizedFormat == "json")
        {
            var json = System.Text.Json.JsonSerializer.Serialize(rows.Select(x => new
            {
                x.Timestamp, x.Username, x.Action, x.TargetEntityType, x.TargetEntityPublicId,
                ChangeSummary = changeSummaries.GetValueOrDefault(x.Id)?.Text,
                x.Result, x.Module, x.Category, x.Severity, x.Message, x.EventCode, x.ErrorCode,
                x.Source, x.HttpMethod, x.RequestPath, x.CorrelationId, x.Justification,
                ReasonPresentation = reasons.GetValueOrDefault(x.Id)
            }), new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
            return File(Encoding.UTF8.GetBytes(json), "application/json", "sataxis-audit.json");
        }
        var sb = new StringBuilder();
        sb.AppendLine("Fecha;Usuario;Accion;Entidad;Registro;Cambio;Resultado;Modulo;Categoria;Severidad;CodigoEvento;CodigoError;Mensaje;Motivo;ProcedenciaMotivo;Iniciador;AutorMotivo;TareaOrigen;Metodo;Ruta;Fuente;Correlacion");
        foreach (var x in rows)
        {
            var reason = reasons.GetValueOrDefault(x.Id);
            var fields = new string?[]
            {
                x.Timestamp.ToString("O"), x.Username, x.Action, x.TargetEntityType, x.TargetEntityPublicId?.ToString(),
                changeSummaries.GetValueOrDefault(x.Id)?.Text, x.Result,
                x.Module, x.Category, x.Severity, x.EventCode, x.ErrorCode, x.Message,
                x.Justification, reason?.Origin, reason?.Initiator, reason?.Author,
                reason?.OriginTaskId?.ToString(), x.HttpMethod, x.RequestPath, x.Source, x.CorrelationId
            };
            sb.AppendLine(string.Join(";", fields.Select(EscapeCsvField)));
        }
        return File(Encoding.UTF8.GetBytes(sb.ToString()), "text/csv", "sataxis-audit.csv");
    }

    private static string EscapeCsvField(string? value)
    {
        var text = value ?? string.Empty;
        return text.IndexOfAny([';', '"', '\r', '\n']) < 0
            ? text
            : $"\"{text.Replace("\"", "\"\"")}\"";
    }
}
