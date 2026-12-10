
using System.Data;
using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ExcelDataReader;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Access;
using SATAxis.Application.Certification;
using SATAxis.Application.Configuration;
using SATAxis.Application.Connectors;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using TechnicalAccessRuntimeCommand = SATAxis.Infrastructure.Services.AccessImpactService.TechnicalAccessRuntimeCommand;

namespace SATAxis.Infrastructure.Services;

public sealed class MatrixImportService : IMatrixImportService
{
    private const int MaxMatrixImportBytes = 20 * 1024 * 1024;
    private static readonly HashSet<string> AllowedMatrixExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".csv", ".txt", ".tsv", ".xlsx", ".xls"
    };

    private readonly SataxisDbContext _db;
    private readonly IAuditWriter _audit;
    private readonly ICurrentSysUserService _currentSysUser;

    public MatrixImportService(
        SataxisDbContext db,
        IAuditWriter audit,
        ICurrentSysUserService currentSysUser
    )
    {
        _db = db;
        _audit = audit;
        _currentSysUser = currentSysUser;
    }

    public Task<MatrixImportSummaryDto> UploadAsync(
        UploadMatrixImportRequest request,
        CancellationToken cancellationToken = default
    ) => SataxisEfTransaction.ExecuteAsync(_db, ct => UploadCoreAsync(request, ct),
        cancellationToken, IsolationLevel.Serializable);

    private async Task<MatrixImportSummaryDto> UploadCoreAsync(UploadMatrixImportRequest request,
        CancellationToken cancellationToken)
    {
        var upload = ValidateUpload(request);
        var reasonMode = await OperationReasonPolicyResolver.ResolveGeneralAsync(_db, cancellationToken);
        var reason = OperationReasonRules.NormalizeAndValidate(request.OperationReason, reasonMode);
        var matrix = await _db.SecurityMatrices.AsNoTracking()
            .Where(x => x.PublicId == request.MatrixId)
            .Select(x => new { x.Id, x.MatrixGroupId })
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new InvalidOperationException("Matriz inexistente.");
        var templateId = await PublicEntityIdResolver.ResolveIdAsync<MatrixTemplate>(_db, request.TemplateId, cancellationToken);
        var count = await _db.MatrixImportBatches.IgnoreQueryFilters().CountAsync(cancellationToken);
        var content = upload.ContentBase64;
        var batch = new MatrixImportBatch
        {
            ImportNumber = OperationalNumberGenerator.CreateFromCount("IMP", count),
            MatrixGroupId = matrix.MatrixGroupId,
            MatrixId = matrix.Id,
            TemplateId = templateId,
            FileName = upload.FileName,
            Delimiter = string.IsNullOrWhiteSpace(request.Delimiter) ? "," : request.Delimiter!,
            Status = MatrixImportStatuses.Uploaded,
            TotalRows = 0,
            ValidRows = 0,
            ErrorRows = 0,
            WarningRows = 0,
            Summary = "Archivo recibido para procesamiento."
        };
        _db.MatrixImportBatches.Add(batch);
        await _db.SaveChangesAsync(cancellationToken);

        _db.MatrixImportFiles.Add(new MatrixImportFile
        {
            BatchId = batch.Id,
            FileName = batch.FileName,
            ContentType = upload.ContentType,
            ContentBase64 = content,
            SizeBytes = upload.Bytes.Length,
            Sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(upload.Bytes)).ToLowerInvariant()
        });

        if (TryParseUploadedRows(content, batch.Delimiter, batch.FileName, upload.ContentType, out var parsedRows, out var parseMessage))
        {
            var rowNumber = 1;
            foreach (var row in parsedRows.Take(50000))
            {
                var json = JsonSerializer.Serialize(row);
                _db.MatrixImportRows.Add(new MatrixImportRow
                {
                    BatchId = batch.Id,
                    RowNumber = rowNumber++,
                    RawJson = json
                });
            }

            batch.TotalRows = parsedRows.Count;
            batch.ValidRows = parsedRows.Count;
            batch.ErrorRows = 0;
            batch.WarningRows = 0;
            batch.Status = MatrixImportStatuses.Parsed;
            batch.Summary = parsedRows.Count > 0
                ? $"Archivo recibido y parseado. {parsedRows.Count} filas disponibles para mapear y validar."
                : "Archivo recibido. No se detectaron filas de datos para mapear.";
        }
        else
        {
            batch.Summary = parseMessage;
            batch.WarningRows = string.IsNullOrWhiteSpace(parseMessage) ? 0 : 1;
            if (!string.IsNullOrWhiteSpace(parseMessage))
            {
                _db.MatrixImportWarnings.Add(new MatrixImportWarning
                {
                    BatchId = batch.Id,
                    Code = "IMPORT_PARSE_WARNING",
                    Message = parseMessage
                });
            }
        }

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteCapturedOperationReasonAsync("MatrixImportUploaded", nameof(MatrixImportBatch), batch.PublicId,
            newValues: batch, justification: reason ?? string.Empty, required: reasonMode == OperationReasonMode.Required,
            cancellationToken: cancellationToken, module: "Matrices de seguridad", category: "Importación");
        return ToSummary(batch);
    }

    public Task<MatrixImportBatch?> GetAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        return _db.MatrixImportBatches.AsNoTracking().FirstOrDefaultAsync(x => x.PublicId == id, cancellationToken);
    }

    public async Task<MatrixImportSummaryDto?> GetSummaryAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var batch = await _db.MatrixImportBatches.AsNoTracking().FirstOrDefaultAsync(x => x.PublicId == id, cancellationToken);
        if (batch is null)
        {
            return null;
        }
        var createdVersionId = batch.CreatedVersionId.HasValue
            ? await _db.SecurityMatrixVersions.AsNoTracking()
                .Where(version => version.Id == batch.CreatedVersionId.Value)
                .Select(version => (Guid?)version.PublicId)
                .FirstOrDefaultAsync(cancellationToken)
            : null;
        return ToSummary(batch, createdVersionId);
    }

    public async Task<MatrixImportPreviewDto?> PreviewAsync(
        Guid id,
        int page = 1,
        int pageSize = 50,
        string? sheet = null,
        CancellationToken cancellationToken = default
    )
    {
        var batch = await GetAsync(id, cancellationToken);
        if (batch is null)
        {
            return null;
        }
        var rows = await _db.MatrixImportRows.AsNoTracking()
            .Where(x => x.BatchId == batch.Id)
            .OrderBy(x => x.RowNumber)
            .Skip((Math.Max(page, 1) - 1) * Math.Max(pageSize, 1))
            .Take(Math.Clamp(pageSize, 1, 500))
            .ToListAsync(cancellationToken);

        var parsedRows = rows.Select(x => JsonSerializer.Deserialize<Dictionary<string, string>>(x.RawJson) ?? new Dictionary<string, string>()).Cast<IReadOnlyDictionary<string, string>>().ToList();
        var columns = parsedRows.SelectMany(x => x.Keys).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return new MatrixImportPreviewDto(batch.PublicId, batch.Status, columns, parsedRows, batch.TotalRows, batch.ErrorRows, batch.WarningRows, page, pageSize, sheet ?? string.Empty);
    }

    public Task<MatrixImportPreviewDto?> DetectColumnsAsync(
        Guid id,
        int page = 1,
        int pageSize = 50,
        string? sheet = null,
        CancellationToken cancellationToken = default
    )
    {
        return PreviewAsync(id, page, pageSize, sheet, cancellationToken);
    }

    public async Task<MatrixImportAnalysisDto?> AnalyzeAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var batch = await GetAsync(id, cancellationToken);
        if (batch is null)
        {
            return null;
        }

        var rawRows = await _db.MatrixImportRows.AsNoTracking()
            .Where(x => x.BatchId == batch.Id)
            .OrderBy(x => x.RowNumber)
            .Take(5000)
            .Select(x => x.RawJson)
            .ToListAsync(cancellationToken);

        var rows = rawRows
            .Select(raw => JsonSerializer.Deserialize<Dictionary<string, string>>(raw) ?? new Dictionary<string, string>())
            .Where(row => row.Count > 0)
            .ToList();

        var columnNames = rows
            .SelectMany(row => row.Keys)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var analyzedColumns = columnNames.Select(name =>
        {
            var values = rows
                .Select(row => row.TryGetValue(name, out var value) ? value?.Trim() ?? string.Empty : string.Empty)
                .ToList();
            var filled = values.Count(value => !string.IsNullOrWhiteSpace(value));
            var samples = values
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(4)
                .ToList();
            return new MatrixImportColumnAnalysisDto(
                name,
                HumanizeColumnName(name),
                filled,
                Math.Max(0, rows.Count - filled),
                IsLikelyRequiredColumn(name),
                IsTechnicalColumn(name),
                samples);
        }).ToList();

        var patterns = new List<string>();
        if (columnNames.Any(name => name.Contains("rol", StringComparison.OrdinalIgnoreCase) || name.Contains("role", StringComparison.OrdinalIgnoreCase)))
        {
            patterns.Add("Roles");
        }
        if (columnNames.Any(name => name.Contains("permiso", StringComparison.OrdinalIgnoreCase) || name.Contains("permission", StringComparison.OrdinalIgnoreCase) || name.Contains("privilegio", StringComparison.OrdinalIgnoreCase)))
        {
            patterns.Add("Permisos");
        }
        if (columnNames.Any(name => name.Contains("persona", StringComparison.OrdinalIgnoreCase) || name.Contains("legajo", StringComparison.OrdinalIgnoreCase) || name.Contains("employee", StringComparison.OrdinalIgnoreCase)))
        {
            patterns.Add("Personas");
        }
        if (columnNames.Any(name => name.Contains("plataforma_tecnica", StringComparison.OrdinalIgnoreCase) || name.Contains("plataforma", StringComparison.OrdinalIgnoreCase) || name.Contains("sistema", StringComparison.OrdinalIgnoreCase) || name.Contains("system", StringComparison.OrdinalIgnoreCase) || name.Contains("aplicacion", StringComparison.OrdinalIgnoreCase) || name.Contains("application", StringComparison.OrdinalIgnoreCase)))
        {
            patterns.Add("Plataformas Técnicas / aplicaciones");
        }
        if (patterns.Count == 0)
        {
            patterns.Add("General");
        }

        var sheets = new[]
        {
            new MatrixImportSheetAnalysisDto(
                "Principal",
                batch.TotalRows,
                columnNames.Count,
                patterns[0],
                patterns,
                columnNames)
        };

        var nextAction = rows.Count == 0
            ? "El archivo se recibió, pero no se detectaron filas. Revisá separador, hoja o formato antes de confirmar."
            : "Mapeá los campos detectados, revisá filas y confirmá para actualizar la matriz.";

        return new MatrixImportAnalysisDto(batch.PublicId, batch.Status, batch.TotalRows, batch.ValidRows, batch.ErrorRows, batch.WarningRows, 1, sheets, analyzedColumns, nextAction);
    }

    public async Task<MatrixImportSummaryDto?> MapFieldsAsync(
        Guid id,
        MapMatrixFieldsRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var batch = await _db.MatrixImportBatches.FirstOrDefaultAsync(x => x.PublicId == id, cancellationToken);
        if (batch is null)
        {
            return null;
        }
        EnsureBatchCanChange(batch, "mapear");
        batch.Status = MatrixImportStatuses.MappingPending;
        batch.Summary = "Campos mapeados.";
        await _db.SaveChangesAsync(cancellationToken);
        return ToSummary(batch);
    }

    public async Task<MatrixImportSummaryDto?> ValidateAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var batch = await _db.MatrixImportBatches.FirstOrDefaultAsync(x => x.PublicId == id, cancellationToken);
        if (batch is null)
        {
            return null;
        }
        EnsureBatchCanChange(batch, "validar");
        var rows = await _db.MatrixImportRows.AsNoTracking().Where(x => x.BatchId == batch.Id)
            .OrderBy(x => x.RowNumber).Take(50000).ToListAsync(cancellationToken);
        ValidateRowValidity(batch, rows);
        await _db.SaveChangesAsync(cancellationToken);
        return ToSummary(batch);
    }

    public async Task<IReadOnlyList<MatrixImportWarning>> GetWarningsAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var batchId = await _db.MatrixImportBatches.AsNoTracking().Where(x => x.PublicId == id).Select(x => (long?)x.Id).FirstOrDefaultAsync(cancellationToken);
        return batchId.HasValue ? await _db.MatrixImportWarnings.AsNoTracking().Where(x => x.BatchId == batchId.Value).OrderBy(x => x.Id).ToListAsync(cancellationToken) : Array.Empty<MatrixImportWarning>();
    }

    public async Task<IReadOnlyList<MatrixImportWarningPublicResponse>> GetPublicWarningsAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var batchId = await _db.MatrixImportBatches.AsNoTracking().Where(x => x.PublicId == id).Select(x => (long?)x.Id).FirstOrDefaultAsync(cancellationToken);
        if (!batchId.HasValue)
        {
            return Array.Empty<MatrixImportWarningPublicResponse>();
        }
        return await _db.MatrixImportWarnings.AsNoTracking()
            .Where(x => x.BatchId == batchId.Value)
            .OrderBy(x => x.Id)
            .Select(x => new MatrixImportWarningPublicResponse(id, x.Code, x.Message))
            .ToListAsync(cancellationToken);
    }

    public async Task<MatrixImportFile?> GetOriginalFileAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var batchId = await _db.MatrixImportBatches.AsNoTracking().Where(x => x.PublicId == id).Select(x => (long?)x.Id).FirstOrDefaultAsync(cancellationToken);
        return batchId.HasValue ? await _db.MatrixImportFiles.AsNoTracking().FirstOrDefaultAsync(x => x.BatchId == batchId.Value, cancellationToken) : null;
    }

    public async Task<IReadOnlyList<MatrixImportChange>> GetChangesAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var batchId = await _db.MatrixImportBatches.AsNoTracking().Where(x => x.PublicId == id).Select(x => (long?)x.Id).FirstOrDefaultAsync(cancellationToken);
        return batchId.HasValue ? await _db.MatrixImportChanges.AsNoTracking().Where(x => x.BatchId == batchId.Value).OrderBy(x => x.CreatedAt).ToListAsync(cancellationToken) : Array.Empty<MatrixImportChange>();
    }

    public async Task<IReadOnlyList<MatrixImportChangePublicResponse>> GetPublicChangesAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var batchId = await _db.MatrixImportBatches.AsNoTracking().Where(x => x.PublicId == id).Select(x => (long?)x.Id).FirstOrDefaultAsync(cancellationToken);
        if (!batchId.HasValue)
        {
            return Array.Empty<MatrixImportChangePublicResponse>();
        }
        return await _db.MatrixImportChanges.AsNoTracking()
            .Where(x => x.BatchId == batchId.Value)
            .OrderBy(x => x.CreatedAt)
            .Select(x => new MatrixImportChangePublicResponse(
                id,
                _db.SecurityMatrices.Where(matrix => matrix.Id == x.SecurityMatrixId).Select(matrix => matrix.PublicId).First(),
                x.PreviousVersionId.HasValue
                    ? _db.SecurityMatrixVersions.Where(version => version.Id == x.PreviousVersionId.Value).Select(version => (Guid?)version.PublicId).FirstOrDefault()
                    : null,
                _db.SecurityMatrixVersions.Where(version => version.Id == x.NewVersionId).Select(version => version.PublicId).First(),
                x.BusinessKey,
                x.NewValuesJson,
                x.CreatedAt))
            .ToListAsync(cancellationToken);
    }

    public Task<MatrixImportSummaryDto?> CommitAsync(Guid id, CancellationToken cancellationToken = default)
        => CommitAsync(id, null, cancellationToken);

    public async Task<MatrixImportSummaryDto?> CommitAsync(Guid id, string? operationReason,
        CancellationToken cancellationToken = default)
    {
        MatrixImportNotice.Attempt? attempt = null;
        try
        {
            return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
            {
                await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
                return await CommitCoreAsync(id, operationReason, value => attempt = value, ct);
            }, cancellationToken, IsolationLevel.Serializable);
        }
        catch when (attempt is not null && _db.Database.CurrentTransaction is null)
        {
            // La transacción ya revirtió la definición y limpió el seguimiento.
            await MatrixImportNotice.FailedAsync(_db, attempt, cancellationToken.IsCancellationRequested);
            throw;
        }
    }

    private async Task<MatrixImportSummaryDto?> CommitCoreAsync(Guid id, string? operationReason, Action<MatrixImportNotice.Attempt?> begun,
        CancellationToken cancellationToken)
    {
        var batch = await _db.MatrixImportBatches.FirstOrDefaultAsync(x => x.PublicId == id, cancellationToken);
        if (batch is null)
        {
            return null;
        }
        await _db.Entry(batch).ReloadAsync(cancellationToken);

        if (batch.CreatedVersionId.HasValue)
        {
            var existingVersion = await _db.SecurityMatrixVersions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == batch.CreatedVersionId.Value, cancellationToken);
            batch.Status = MatrixImportStatuses.Committed;
            batch.Summary = $"Importación ya confirmada. Versión {existingVersion?.VersionNumber ?? 0} disponible.";
            await _db.SaveChangesAsync(cancellationToken);
            return ToSummary(batch, existingVersion?.PublicId);
        }

        EnsureBatchCanChange(batch, "confirmar");
        var reasonMode = await OperationReasonPolicyResolver.ResolveGeneralAsync(_db, cancellationToken);
        var reason = OperationReasonRules.NormalizeAndValidate(operationReason, reasonMode);

        var matrix = await _db.SecurityMatrices.FirstOrDefaultAsync(x => x.Id == batch.MatrixId, cancellationToken);
        if (matrix is null)
        {
            return null;
        }
        await _db.Entry(matrix).ReloadAsync(cancellationToken);
        if (await GovernedCatalogCommand.PendingAsync(_db, nameof(SecurityMatrix), matrix.Id, cancellationToken)
            || await ModelChangeAdmissionGuard.OpenRequests(_db).AnyAsync(x => x.EntityType == nameof(SecurityMatrix)
                && x.EntityId == matrix.Id, cancellationToken))
            throw new InvalidOperationException("La Matriz tiene una propuesta pendiente. No se puede confirmar otra importación hasta que finalice o se cancele.");
        await ModelChangeAdmissionGuard.RequireWriteAsync(_db, nameof(SecurityMatrix), matrix.Id, cancellationToken);

        var importRows = await _db.MatrixImportRows
            .Where(x => x.BatchId == batch.Id)
            .OrderBy(x => x.RowNumber)
            .Take(50000)
            .ToListAsync(cancellationToken);

        if (importRows.Count == 0)
        {
            batch.Status = MatrixImportStatuses.ValidatedWithErrors;
            batch.ErrorRows = Math.Max(batch.ErrorRows, 1);
            batch.Summary = "No hay filas parseadas para confirmar. Volvé a subir el archivo o revisá separador/formato.";
            await _db.SaveChangesAsync(cancellationToken);
            return ToSummary(batch);
        }

        // Confirmar vuelve a validar dentro de su transacción: no confiar en una
        // validación anterior ni convertir una fecha inválida en un límite abierto.
        if (!ValidateRowValidity(batch, importRows))
        {
            await _db.SaveChangesAsync(cancellationToken);
            return ToSummary(batch);
        }

        var notice = await MatrixImportNotice.BeginAsync(_db, matrix, cancellationToken);
        begun(notice);
        var lastVersionNumber = await _db.SecurityMatrixVersions
            .Where(x => x.SecurityMatrixId == matrix.Id)
            .Select(x => (int?)x.VersionNumber)
            .MaxAsync(cancellationToken) ?? 0;

        var version = new SecurityMatrixVersion
        {
            SecurityMatrixId = matrix.Id,
            VersionNumber = lastVersionNumber + 1,
            Status = SecurityMatrixVersionStatuses.Loaded,
            CreatedFromVersionId = matrix.CurrentVersionId,
            ChangeSummary = $"Carga Matrices: {batch.FileName}",
            DefinitionJson = JsonSerializer.Serialize(await SecurityMatrixDefinitionProjection.CurrentAsync(_db, matrix, cancellationToken), GovernedCatalogCommand.Json),
            RowCount = importRows.Count,
            Hash = Sha256Hasher.ComputeUpperHex($"{batch.PublicId}:{batch.FileName}:{importRows.Count}:{DateTimeOffset.UtcNow:O}")
        };
        _db.SecurityMatrixVersions.Add(version);
        await _db.SaveChangesAsync(cancellationToken);

        foreach (var row in importRows)
        {
            _db.SecurityMatrixRows.Add(BuildSecurityMatrixRow(row, batch, version.Id));
        }

        matrix.CurrentVersionId = version.Id;
        matrix.Status = SecurityMatrixStatuses.Loaded;

        batch.CreatedVersionId = version.Id;
        batch.Status = MatrixImportStatuses.Committed;
        batch.CommittedAt = DateTimeOffset.UtcNow;
        batch.ValidRows = importRows.Count;
        batch.ErrorRows = 0;
        batch.Summary = $"Importación confirmada. Se creó la versión {version.VersionNumber} con {importRows.Count} filas.";

        _db.MatrixImportCommits.Add(new MatrixImportCommit
        {
            BatchId = batch.Id,
            SecurityMatrixId = matrix.Id,
            SecurityMatrixVersionId = version.Id,
            RowsCommitted = importRows.Count,
            ChangeSummary = batch.Summary
        });

        _db.MatrixImportChanges.Add(new MatrixImportChange
        {
            BatchId = batch.Id,
            SecurityMatrixId = matrix.Id,
            PreviousVersionId = version.CreatedFromVersionId,
            NewVersionId = version.Id,
            BusinessKey = matrix.Code,
            NewValuesJson = CompactJsonSerializer.Serialize(new { version.PublicId, version.VersionNumber, version.RowCount, batch.FileName })
        });

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteCapturedOperationReasonAsync("MatrixImportCommitted", nameof(MatrixImportBatch), batch.PublicId,
            newValues: new { Batch = batch, Version = version.PublicId }, justification: reason ?? string.Empty,
            required: reasonMode == OperationReasonMode.Required, cancellationToken: cancellationToken,
            module: "Matrices de seguridad", category: "Importación");
        if (notice is not null)
        {
            await MatrixImportNotice.FinishAsync(_db, notice, cancellationToken);
            await _db.SaveChangesAsync(cancellationToken);
        }
        return ToSummary(batch, version.PublicId);
    }

    public Task<bool> CancelAsync(
        Guid id,
        CancellationToken cancellationToken = default
    ) => CancelAsync(id, null, cancellationToken);

    public Task<bool> CancelAsync(Guid id, string? operationReason, CancellationToken cancellationToken = default)
        => SataxisEfTransaction.ExecuteAsync(_db, ct => CancelCoreAsync(id, operationReason, ct),
            cancellationToken, IsolationLevel.Serializable);

    private async Task<bool> CancelCoreAsync(Guid id, string? operationReason, CancellationToken cancellationToken)
    {
        var batch = await _db.MatrixImportBatches.FirstOrDefaultAsync(x => x.PublicId == id, cancellationToken);
        if (batch is null)
        {
            return false;
        }
        if (batch.Status == MatrixImportStatuses.Cancelled)
        {
            return true;
        }
        EnsureBatchCanChange(batch, "cancelar");
        var reasonMode = await OperationReasonPolicyResolver.ResolveGeneralAsync(_db, cancellationToken);
        var reason = OperationReasonRules.NormalizeAndValidate(operationReason, reasonMode);
        batch.Status = MatrixImportStatuses.Cancelled;
        batch.Summary = "Importación cancelada.";
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteCapturedOperationReasonAsync("MatrixImportCancelled", nameof(MatrixImportBatch), batch.PublicId,
            newValues: new { batch.Status, batch.Summary }, justification: reason ?? string.Empty,
            required: reasonMode == OperationReasonMode.Required, cancellationToken: cancellationToken,
            module: "Matrices de seguridad", category: "Importación");
        return true;
    }

    public async Task<string> DownloadTemplateAsync(
        Guid templateId,
        CancellationToken cancellationToken = default
    )
    {
        var template = await _db.MatrixTemplates.AsNoTracking().FirstOrDefaultAsync(x => x.PublicId == templateId, cancellationToken);
        if (template is null)
        {
            return "Campo;Tipo;Requerido";
        }
        var fields = await _db.MatrixTemplateFields.AsNoTracking().Where(x => x.MatrixTemplateId == template.Id).OrderBy(x => x.SortOrder).ToListAsync(cancellationToken);
        return string.Join(Environment.NewLine, new[] { "Campo;Tipo;Requerido" }.Concat(fields.Select(x => $"{x.DisplayName};{x.FieldType};{x.IsRequired}")));
    }

    private static void EnsureBatchCanChange(
        MatrixImportBatch batch,
        string operation
    )
    {
        if (batch.Status == MatrixImportStatuses.Committed)
        {
            throw new InvalidOperationException($"No se puede {operation} una importación confirmada.");
        }
        if (batch.Status == MatrixImportStatuses.Cancelled)
        {
            throw new InvalidOperationException($"No se puede {operation} una importación cancelada.");
        }
    }

    private static ValidatedMatrixUpload ValidateUpload(
        UploadMatrixImportRequest request
    )
    {
        if (string.IsNullOrWhiteSpace(request.FileName))
        {
            throw new ArgumentException("El nombre del archivo es obligatorio.", nameof(request));
        }
        if (string.IsNullOrWhiteSpace(request.Base64Content))
        {
            throw new ArgumentException("El archivo no contiene datos.", nameof(request));
        }

        var fileName = Path.GetFileName(request.FileName.Trim());
        fileName = fileName.Replace('\r', '-').Replace('\n', '-');
        foreach (var invalid in Path.GetInvalidFileNameChars())
        {
            fileName = fileName.Replace(invalid, '-');
        }
        fileName = fileName.Trim(' ', '.', '-');
        if (fileName.Length == 0 || fileName.Length > 180)
        {
            throw new ArgumentException("El nombre del archivo es inválido o demasiado largo.", nameof(request));
        }

        var extension = Path.GetExtension(fileName);
        if (!AllowedMatrixExtensions.Contains(extension))
        {
            throw new ArgumentException("Formato no permitido. Utilice CSV, TXT, TSV, XLSX o XLS.", nameof(request));
        }

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(request.Base64Content);

        }
        catch (FormatException)
        {
            if (extension is ".xlsx" or ".xls")
            {
                throw new ArgumentException("El contenido Excel debe enviarse codificado en Base64 válido.", nameof(request));
            }
            bytes = Encoding.UTF8.GetBytes(request.Base64Content);
        }

        if (bytes.Length == 0)
        {
            throw new ArgumentException("El archivo no contiene datos.", nameof(request));
        }
        if (bytes.Length > MaxMatrixImportBytes)
        {
            throw new ArgumentException($"El archivo supera el máximo permitido de {MaxMatrixImportBytes / 1024 / 1024} MB.", nameof(request));
        }

        if (extension == ".xlsx" && !(bytes.Length >= 4 && bytes[0] == 0x50 && bytes[1] == 0x4B))
        {
            throw new ArgumentException("El archivo no contiene una estructura XLSX válida.", nameof(request));
        }
        if (extension == ".xls" && !(bytes.Length >= 8 && bytes[0] == 0xD0 && bytes[1] == 0xCF))
        {
            throw new ArgumentException("El archivo no contiene una estructura XLS válida.", nameof(request));
        }

        var contentType = extension.ToLowerInvariant() switch
        {
            ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            ".xls" => "application/vnd.ms-excel",
            ".tsv" => "text/tab-separated-values",
            _ => "text/csv"
        };
        return new ValidatedMatrixUpload(fileName, contentType, Convert.ToBase64String(bytes), bytes);
    }

    private sealed record ValidatedMatrixUpload(
        string FileName,
        string ContentType,
        string ContentBase64,
        byte[] Bytes
    );

    private static bool TryParseUploadedRows(
        string base64Content,
        string delimiter,
        string fileName,
        string fileType,
        out List<Dictionary<string, string>> rows,
        out string message
    )
    {
        rows = new List<Dictionary<string, string>>();
        message = string.Empty;
        if (string.IsNullOrWhiteSpace(base64Content))
        {
            message = "Archivo recibido sin contenido.";
            return false;
        }

        byte[] bytes;
        try { bytes = Convert.FromBase64String(base64Content); }
        catch (FormatException)
        {
            bytes = Encoding.UTF8.GetBytes(base64Content);
        }

        if (bytes.Length == 0)
        {
            message = "Archivo recibido sin contenido.";
            return false;
        }

        if (IsProbablyExcel(fileName, fileType, bytes) && TryParseExcelRows(bytes, out rows, out message))
        {
            return true;
        }

        var text = DecodeText(bytes);
        if (string.IsNullOrWhiteSpace(text))
        {
            message = "El archivo no parece ser texto, CSV ni Excel legible.";
            return false;
        }

        if (text.IndexOf('\0') >= 0)
        {
            if (TryParseExcelRows(bytes, out rows, out message))
            {
                return true;
            }
            message = "El archivo parece binario. Usá CSV delimitado o Excel .xlsx/.xls válido.";
            return false;
        }

        return TryParseDelimitedText(text, delimiter, out rows, out message);
    }

    private static bool IsProbablyExcel(
        string fileName,
        string fileType,
        byte[] bytes
    )
    {
        var name = fileName ?? string.Empty;
        var type = fileType ?? string.Empty;
        return name.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)
               || name.EndsWith(".xls", StringComparison.OrdinalIgnoreCase)
               || type.Contains("excel", StringComparison.OrdinalIgnoreCase)
               || type.Contains("spreadsheet", StringComparison.OrdinalIgnoreCase)
               || (bytes.Length > 4 && bytes[0] == 0x50 && bytes[1] == 0x4B);
    }

    private static string DecodeText(
        byte[] bytes
    )
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        }
        return Encoding.UTF8.GetString(bytes);
    }

    private static bool TryParseExcelRows(
        byte[] bytes,
        out List<Dictionary<string, string>> rows,
        out string message
    )
    {
        rows = new List<Dictionary<string, string>>();
        message = string.Empty;
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            using var stream = new MemoryStream(bytes);
            using var reader = ExcelReaderFactory.CreateReader(stream);
            do
            {
                var headers = new List<string>();
                while (reader.Read())
                {
                    if (headers.Count == 0)
                    {
                        headers = ReadExcelValues(reader).Select((value, index) => NormalizeHeader(value, index)).ToList();
                        if (!MatrixImportValidity.ValidateColumns(headers, out message)) return false;
                        if (headers.All(string.IsNullOrWhiteSpace))
                        {
                            headers.Clear();
                        }
                        continue;
                    }

                    var values = ReadExcelValues(reader);
                    if (values.All(string.IsNullOrWhiteSpace))
                    {
                        continue;
                    }
                    rows.Add(BuildRow(headers, values));
                    if (rows.Count >= 50000)
                    {
                        break;
                    }
                }
                if (rows.Count > 0)
                {
                    break;
                }
            } while (reader.NextResult());

            message = rows.Count > 0 ? string.Empty : "El Excel se pudo abrir, pero no se detectaron filas de datos.";
            return rows.Count > 0;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or NotSupportedException or ArgumentException)
        {
            message = "No se pudo leer el archivo Excel. Guardalo como CSV o verificá que el archivo no esté dañado.";
            return false;
        }
    }

    private static List<string> ReadExcelValues(
        IExcelDataReader reader
    )
    {
        var values = new List<string>();
        for (var index = 0; index < reader.FieldCount; index++)
        {
            values.Add(Convert.ToString(reader.GetValue(index), System.Globalization.CultureInfo.InvariantCulture)?.Trim() ?? string.Empty);
        }
        return values;
    }

    private static string HumanizeColumnName(
        string value
    )
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "Campo";
        }
        var text = value.Replace("_", " ").Replace("-", " ").Trim();
        return string.Join(" ", text.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => part.Length <= 1 ? part.ToUpperInvariant() : char.ToUpperInvariant(part[0]) + part[1..]));
    }

    private static bool IsLikelyRequiredColumn(
        string value
    )
    {
        var key = value.Replace("_", string.Empty).Replace("-", string.Empty).ToLowerInvariant();
        return key is "code" or "codigo" or "name" or "nombre" or "technicalplatform" or "plataforma_tecnica" or "platform" or "plataforma" or "system" or "sistema" or "application" or "aplicacion" or "role" or "rol" or "permission" or "permiso";
    }

    private static bool IsTechnicalColumn(
        string value
    )
    {
        var key = value.Replace("_", string.Empty).Replace("-", string.Empty).ToLowerInvariant();
        return key.Contains("sourcefile", StringComparison.OrdinalIgnoreCase)
               || key.Contains("sourcerow", StringComparison.OrdinalIgnoreCase)
               || key.Contains("rawjson", StringComparison.OrdinalIgnoreCase)
               || key.Contains("hash", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryParseDelimitedText(
        string text,
        string delimiter,
        out List<Dictionary<string, string>> rows,
        out string message
    )
    {
        rows = new List<Dictionary<string, string>>();
        message = string.Empty;
        var records = SplitRecords(text).Where(line => !string.IsNullOrWhiteSpace(line)).ToList();
        if (records.Count == 0)
        {
            message = "El archivo no contiene filas para importar.";
            return false;
        }

        var delimiterChar = ResolveDelimiter(records[0], delimiter);
        var headers = SplitDelimitedRecord(records[0], delimiterChar).Select((value, index) => NormalizeHeader(value, index)).ToList();
        if (!MatrixImportValidity.ValidateColumns(headers, out message)) return false;
        if (headers.Count == 0 || headers.All(string.IsNullOrWhiteSpace))
        {
            message = "No se detectaron encabezados de columnas.";
            return false;
        }

        foreach (var record in records.Skip(1))
        {
            var values = SplitDelimitedRecord(record, delimiterChar);
            if (values.All(string.IsNullOrWhiteSpace))
            {
                continue;
            }
            rows.Add(BuildRow(headers, values));
            if (rows.Count >= 50000)
            {
                break;
            }
        }

        message = rows.Count > 0 ? string.Empty : "El archivo tiene encabezados, pero no se detectaron filas de datos.";
        return rows.Count > 0;
    }

    private static char ResolveDelimiter(
        string header,
        string delimiter
    )
    {
        var semicolons = header.Count(ch => ch == ';');
        var commas = header.Count(ch => ch == ',');
        var tabs = header.Count(ch => ch == '\t');
        if (tabs > semicolons && tabs > commas)
        {
            return '\t';
        }
        if (semicolons > commas)
        {
            return ';';
        }
        if (!string.IsNullOrWhiteSpace(delimiter))
        {
            return delimiter.Trim()[0];
        }
        return ',';
    }

    private static IReadOnlyList<string> SplitRecords(
        string text
    )
    {
        var records = new List<string>();
        var current = new StringBuilder();
        var inQuotes = false;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (ch == '"')
            {
                if (inQuotes && i + 1 < text.Length && text[i + 1] == '"')
                {
                    current.Append('"');
                    i++;
                    continue;
                }
                inQuotes = !inQuotes;
                current.Append(ch);
                continue;
            }

            if (!inQuotes && (ch == '\n' || ch == '\r'))
            {
                records.Add(current.ToString());
                current.Clear();
                if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }
                continue;
            }
            current.Append(ch);
        }
        if (current.Length > 0)
        {
            records.Add(current.ToString());
        }
        return records;
    }

    private static List<string> SplitDelimitedRecord(
        string record,
        char delimiter
    )
    {
        var values = new List<string>();
        var current = new StringBuilder();
        var inQuotes = false;
        for (var i = 0; i < record.Length; i++)
        {
            var ch = record[i];
            if (ch == '"')
            {
                if (inQuotes && i + 1 < record.Length && record[i + 1] == '"')
                {
                    current.Append('"');
                    i++;
                }
                else
                {
                    inQuotes = !inQuotes;
                }
                continue;
            }
            if (!inQuotes && ch == delimiter)
            {
                values.Add(current.ToString().Trim());
                current.Clear();
                continue;
            }
            current.Append(ch);
        }
        values.Add(current.ToString().Trim());
        return values;
    }

    private static string NormalizeHeader(
        string value,
        int index
    )
    {
        var clean = (value ?? string.Empty).Trim().Trim('\ufeff');
        return string.IsNullOrWhiteSpace(clean) ? $"Columna{index + 1}" : clean;
    }

    private static Dictionary<string, string> BuildRow(
        IReadOnlyList<string> headers,
        IReadOnlyList<string> values
    )
    {
        var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < headers.Count; index++)
        {
            var key = string.IsNullOrWhiteSpace(headers[index]) ? $"Columna{index + 1}" : headers[index];
            var value = index < values.Count ? values[index] : string.Empty;
            row[key] = value;
        }
        return row;
    }

    private static SecurityMatrixRow BuildSecurityMatrixRow(
        MatrixImportRow source,
        MatrixImportBatch batch,
        long versionId
    )
    {
        var values = DeserializeImportRow(source.RawJson);
        var validity = MatrixImportValidity.Read(values);
        return new SecurityMatrixRow
        {
            SecurityMatrixVersionId = versionId,
            RowNumber = source.RowNumber,
            PersonId = ReadLong(values, "PersonId", "PersonaId", "IdentityId", "IdentidadId"),
            AccountId = ReadLong(values, "AccountId", "CuentaId", "UsuarioId"),
            TechnicalPlatformId = ReadLong(values, "TechnicalPlatformId", "SistemaId", "PlatformId", "PlataformaId"),
            BusinessApplicationId = ReadLong(values, "BusinessApplicationId", "AplicacionId"),
            OrganizationUnitId = ReadLong(values, "OrganizationUnitId", "UnidadOrganizacionalId", "OrgUnitId"),
            PositionId = ReadLong(values, "PositionId", "PuestoId"),
            TechnicalAccessResourceId = ReadLong(values, "TechnicalAccessResourceId", "RecursoTecnicoId", "RecursoTecnicoAccesoId"),
            TechnicalRoleId = ReadLong(values, "TechnicalRoleId", "RolId"),
            TechnicalPermissionId = ReadLong(values, "TechnicalPermissionId", "PermisoId"),
            ExpectedAccessType = ReadText(values, "ExpectedAccessType", "TipoAcceso", "AccessType") ?? "Allowed",
            ValidFrom = validity.ValidFrom,
            ValidTo = validity.ValidTo,
            SourceFile = batch.FileName,
            SourceSheet = ReadText(values, "SourceSheet", "Hoja") ?? "Principal",
            MatrixPattern = ReadText(values, "MatrixPattern", "Patron") ?? "Imported",
            DynamicValuesJson = source.RawJson,
            Status = ReadText(values, "Status", "Estado") ?? "Active"
        };
    }

    private static bool ValidateRowValidity(MatrixImportBatch batch, IReadOnlyCollection<MatrixImportRow> rows)
    {
        var errors = new List<string>();
        foreach (var row in rows)
        {
            try { MatrixImportValidity.Read(DeserializeImportRow(row.RawJson)); }
            catch (InvalidOperationException error) { errors.Add($"Fila {row.RowNumber}: {error.Message}"); }
        }
        batch.ErrorRows = rows.Count == 0 ? 1 : errors.Count;
        batch.ValidRows = rows.Count - errors.Count;
        batch.Status = batch.ErrorRows == 0 ? MatrixImportStatuses.ReadyToCommit : MatrixImportStatuses.ValidatedWithErrors;
        batch.Summary = rows.Count == 0 ? "No hay filas parseadas para validar. Revisá el archivo y su separador."
            : errors.Count == 0 ? $"Se validaron {rows.Count} filas y sus vigencias."
            : $"Hay {errors.Count} filas con vigencias inválidas. {string.Join(" ", errors.Take(10))}";
        return batch.ErrorRows == 0;
    }

    private static Dictionary<string, string> DeserializeImportRow(
        string? json
    )
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static long? ReadLong(
        IReadOnlyDictionary<string, string> row,
        params string[] keys
    )
    {
        foreach (var key in keys)
        {
            if (!row.TryGetValue(key, out var value))
            {
                continue;
            }
            if (long.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var parsed) && parsed > 0)
            {
                return parsed;
            }
        }
        return null;
    }

    private static bool? ReadBool(
        IReadOnlyDictionary<string, string> row,
        params string[] keys
    )
    {
        foreach (var key in keys)
        {
            if (!row.TryGetValue(key, out var value) || string.IsNullOrWhiteSpace(value))
            {
                continue;
            }
            if (bool.TryParse(value, out var parsed))
            {
                return parsed;
            }
            var normalized = value.Trim().ToLowerInvariant();
            if (normalized is "1" or "si" or "sí" or "yes" or "y")
            {
                return true;
            }
            if (normalized is "0" or "no" or "n")
            {
                return false;
            }
        }
        return null;
    }

    private static string? ReadText(
        IReadOnlyDictionary<string, string> row,
        params string[] keys
    )
    {
        foreach (var key in keys)
        {
            if (row.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
            {
                return value.Trim();
            }
        }
        return null;
    }

    private static MatrixImportSummaryDto ToSummary(
        MatrixImportBatch batch,
        Guid? createdVersionId = null
    )
    {
        return new(batch.PublicId, batch.ImportNumber, batch.Status, batch.TotalRows, batch.ValidRows, batch.ErrorRows, batch.WarningRows, createdVersionId, batch.Summary);
    }
}
