using System.Data;
using System.Data.Common;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Application.Operations;
using SATAxis.Application.Configuration;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private async IAsyncEnumerable<Dictionary<string, string>> ReadPlatformChangeEvidenceAsync(
        IReadOnlyDictionary<string, string> filters, DateTimeOffset? from, DateTimeOffset? to,
        [EnumeratorCancellation] CancellationToken cancellationToken, int? offset = null, int? take = null)
    {
        var parameters = PlatformChangeEvidenceParameters(filters, from, to,
            TryGuidFilter(filters, "person_public_id"), TryGuidFilter(filters, "account_public_id"));
        var connection = _db.Database.GetDbConnection();
        var opened = connection.State != ConnectionState.Open;
        if (opened) await _db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = PlatformChangeEvidenceRowsSql(filters, paged: take.HasValue);
            command.CommandTimeout = _db.Database.GetCommandTimeout() ?? 120;
            command.Transaction = _db.Database.CurrentTransaction?.GetDbTransaction();
            foreach (var pair in parameters)
            {
                var parameter = command.CreateParameter();
                parameter.ParameterName = pair.Key;
                parameter.Value = pair.Value ?? DBNull.Value;
                parameter.DbType = pair.Key is "@dateFrom" or "@dateTo" ? DbType.DateTimeOffset : DbType.String;
                command.Parameters.Add(parameter);
            }
            if (take.HasValue)
            {
                var skip = command.CreateParameter();
                skip.ParameterName = "@offset"; skip.DbType = DbType.Int32; skip.Value = offset ?? 0;
                command.Parameters.Add(skip);
                var size = command.CreateParameter();
                size.ParameterName = "@pageSize"; size.DbType = DbType.Int32; size.Value = take.Value;
                command.Parameters.Add(size);
            }
            await using var reader = await command.ExecuteReaderAsync(CommandBehavior.SequentialAccess, cancellationToken);
            var schema = reader.GetColumnSchema();
            var textColumns = Enumerable.Range(0, reader.FieldCount).Select(index => reader.GetFieldType(index) == typeof(string)).ToArray();
            var boundedColumns = schema.Select(column => column.ColumnSize is > 0 and <= 8192).ToArray();
            long pageCharacters = 0;
            var buffer = new char[8192];
            while (await reader.ReadAsync(cancellationToken))
            {
                var record = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                long characters = 0;
                for (var index = 0; index < reader.FieldCount; index++)
                {
                    if (reader.IsDBNull(index))
                    {
                        record.Add(reader.GetName(index), null);
                        continue;
                    }
                    if (textColumns[index] && boundedColumns[index])
                    {
                        var value = reader.GetString(index);
                        characters += value.Length;
                        if (characters > 4_194_304 || take.HasValue && pageCharacters + characters > 1_048_576)
                            throw new InvalidOperationException("El registro o la página supera la capacidad de lectura del reporte. Reduzca el tamaño de página o revise su evidencia.");
                        record.Add(reader.GetName(index), value);
                        continue;
                    }
                    if (textColumns[index])
                    {
                        using var text = reader.GetTextReader(index);
                        var value = new StringBuilder();
                        var chunkSize = 256;
                        int read;
                        while ((read = await text.ReadAsync(buffer.AsMemory(0, chunkSize), cancellationToken)) > 0)
                        {
                            characters += read;
                            if (characters > 4_194_304)
                                throw new InvalidOperationException("Un registro del reporte supera el límite de 4.194.304 caracteres. Reduzca el alcance o revise su evidencia.");
                            if (take.HasValue && pageCharacters + characters > 1_048_576)
                                throw new InvalidOperationException("La página supera el límite de 1.048.576 caracteres. Reduzca su tamaño o solicite la exportación completa.");
                            value.Append(buffer, 0, read);
                            if (read == chunkSize) chunkSize = Math.Min(buffer.Length, chunkSize * 2);
                        }
                        record.Add(reader.GetName(index), value.ToString());
                        continue;
                    }
                    record.Add(reader.GetName(index), reader.GetValue(index));
                }
                pageCharacters += characters;
                yield return MapPlatformChangeEvidenceRow(record);
            }
        }
        finally
        {
            if (opened) await _db.Database.CloseConnectionAsync();
        }
    }

    private async Task<string> ExportPlatformChangeEvidenceAsync(ReportRun report, string title,
        IReadOnlyDictionary<string, string> filters, CancellationToken cancellationToken)
    {
        if (_db.Database.CurrentTransaction is { } existing && existing.GetDbTransaction().IsolationLevel != IsolationLevel.Snapshot)
            throw new InvalidOperationException("La exportación requiere una transacción de lectura Snapshot para conservar el mismo corte en sus hojas e indicadores.");
        if (report.Format is not ("CSV" or "EXCEL"))
            return await WritePlatformChangeEvidenceAsync(report, title, filters, cancellationToken);
        return await SataxisEfTransaction.ExecuteReadOnlyAsync(_db,
            ct => WritePlatformChangeEvidenceAsync(report, title, filters, ct),
            cancellationToken, IsolationLevel.Snapshot, retryOperation: false);
    }

    private async Task<string> WritePlatformChangeEvidenceAsync(ReportRun report, string title,
        IReadOnlyDictionary<string, string> filters, CancellationToken cancellationToken)
    {
        if (report.Format is not ("CSV" or "EXCEL"))
        {
            var document = await ReadPlatformDocumentAsync(report.ReportCode, report.Format, filters,
                report.DateFrom, report.DateTo, cancellationToken);
            return await WriteDocumentArtifactAsync(report, title, document, cancellationToken);
        }
        var summary = await QueryPlatformChangeEvidencePageAsync(filters, report.DateFrom, report.DateTo, 1, 1, cancellationToken);
        var columns = ResolveReportColumns(report.ReportCode, summary.Rows, ReadSelectedColumns(filters));
        async IAsyncEnumerable<Dictionary<string, string>> Rows([EnumeratorCancellation] CancellationToken ct)
        {
            if (summary.Total == 0) yield break;
            await foreach (var row in ReadPlatformChangeEvidenceAsync(filters, report.DateFrom, report.DateTo, ct))
                yield return row;
        }
        return await WriteBulkArtifactAsync(report, title, columns, summary.Kpis, Rows(cancellationToken), cancellationToken);
    }

    private async Task<string> WriteBulkArtifactAsync(ReportRun report, string title,
        IReadOnlyList<string> columns, IReadOnlyDictionary<string, string> kpis,
        IAsyncEnumerable<Dictionary<string, string>> rows, CancellationToken cancellationToken,
        ReportWorkbookBuilder.CertificationDetailsStreams? certificationDetails = null)
    {
        var zone = RequiredReportTimeZone();
        var artifact = await _artifactStore!.WriteAsync(report.PublicId, report.Format, async (output, ct) =>
        {
            if (report.Format == "EXCEL")
            {
                await ReportWorkbookBuilder.WriteSimpleAsync(output, report.ReportCode, title, rows, columns,
                    kpis, report.DateFrom, report.DateTo,
                    column => _valuePresenter.Column(report.ReportCode, column).Label,
                    (column, value) => _valuePresenter.Present(report.ReportCode, column, value, zone), zone, ct, certificationDetails);
                return;
            }
            await using var writer = new StreamWriter(output, new UTF8Encoding(false), 65536, leaveOpen: true);
            await writer.WriteLineAsync(string.Join(';', columns.Select(column => Csv(_valuePresenter.Column(report.ReportCode, column).Label))).AsMemory(), ct);
            await foreach (var row in rows.WithCancellation(ct))
            {
                var presented = _valuePresenter.PresentRow(report.ReportCode, row, columns, zone);
                await writer.WriteLineAsync(string.Join(';', columns.Select(column => Csv(presented[column]))).AsMemory(), ct);
            }
            await writer.FlushAsync(ct);
        }, cancellationToken);
        return artifact;
    }

    private async Task<string> WriteDocumentArtifactAsync(ReportRun report, string title,
        BoundedReportDocument document, CancellationToken cancellationToken)
    {
        var content = BuildReportContent(report.ReportCode, title, report.Format, document.Rows, document.Columns,
            document.Kpis, report.DateFrom, report.DateTo);
        if (report.Format == "PDF")
        {
            if (_htmlPdfRenderer is null) throw new InvalidOperationException("El Worker no dispone del motor PDF.");
            var pdf = await _htmlPdfRenderer.RenderAsync(content, SystemTimeZoneConversion.ToIanaId(RequiredReportTimeZone()), cancellationToken);
            if (pdf.Length < 5 || !pdf.AsSpan(0, 5).SequenceEqual("%PDF-"u8))
                throw new InvalidOperationException("El motor no produjo un PDF válido.");
            report.ContentType = "application/pdf";
            return await _artifactStore!.WriteAsync(report.PublicId, report.Format,
                (output, token) => output.WriteAsync(pdf.AsMemory(), token).AsTask(), cancellationToken);
        }
        return await _artifactStore!.WriteAsync(report.PublicId, report.Format, content, cancellationToken);
    }

    private sealed record BoundedReportDocument(List<Dictionary<string, string>> Rows, IReadOnlyList<string> Columns,
        IReadOnlyDictionary<string, string> Kpis);

    private Task<BoundedReportDocument> ReadPlatformDocumentAsync(string code, string format,
        IReadOnlyDictionary<string, string> filters, DateTimeOffset? from, DateTimeOffset? to, CancellationToken cancellationToken)
    {
        async Task<BoundedReportDocument> Read(CancellationToken ct)
        {
            var summary = await QueryPlatformChangeEvidencePageAsync(filters, from, to, 1, 1, ct);
            var columns = ResolveReportColumns(code, summary.Rows, ReadSelectedColumns(filters));
            ReportExportCapacity.EnsureAvailable(format, summary.Total, columns.Count);
            var rows = new List<Dictionary<string, string>>(Math.Min(summary.Total, ReportExportCapacity.MaximumDocumentRows));
            if (summary.Total > 0)
                await foreach (var row in ReadPlatformChangeEvidenceAsync(filters, from, to, ct, 0, ReportExportCapacity.MaximumDocumentRows + 1)) rows.Add(row);
            ReportExportCapacity.EnsureAvailable(format, rows.Count, columns.Count);
            return new BoundedReportDocument(rows, columns, summary.Kpis);
        }
        return _db.Database.IsSqlServer()
            ? SataxisEfTransaction.ExecuteReadOnlyAsync(_db, Read, cancellationToken, IsolationLevel.Snapshot)
            : Read(cancellationToken);
    }
}
