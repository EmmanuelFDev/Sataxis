using System.Data;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationRunPdfExportService
{
    private static readonly SemaphoreSlim PreparingSlot = new(1, 1);
    // Permitir un intento recuperado mientras se detiene el anterior. El límite
    // sigue siendo finito aunque aumente la concurrencia general de reportes.
    private static readonly SemaphoreSlim GenerationSlot = new(2, 2);

    private IQueryable<ReportRun> PdfMetadataQuery() => ReportRunMetadataQuery.Select(db.ReportRuns.AsNoTracking());

    private void TrackPdfMetadata(ReportRun report)
    {
        var local = db.ReportRuns.Local.FirstOrDefault(row => row.Id == report.Id);
        if (local is not null)
        {
            if (db.Entry(local).State != EntityState.Unchanged)
                throw new InvalidOperationException("La exportación PDF no puede sustituir cambios pendientes del reporte en el contexto.");
            db.Entry(local).State = EntityState.Detached;
        }
        db.Attach(report);
    }

    private async Task<CertificationRunPdfDocument?> ReadPdfSnapshotAsync(Guid id, CancellationToken ct)
    {
        if (!db.Database.IsSqlServer())
        {
            var json = await db.ReportRuns.AsNoTracking().Where(row => row.PublicId == id)
                .Select(row => row.PdfSnapshotJson.Length <= MaximumSnapshotBytes ? row.PdfSnapshotJson : null).SingleAsync(ct);
            if (json is null || Encoding.UTF8.GetByteCount(json) > MaximumSnapshotBytes) throw SnapshotCapacity();
            return JsonSerializer.Deserialize<CertificationRunPdfDocument>(json, JsonOptions);
        }
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            var entity = db.Model.FindEntityType(typeof(ReportRun))!;
            static string Quote(string name) => "[" + name.Replace("]", "]]", StringComparison.Ordinal) + "]";
            var table = (entity.GetSchema() is { } schema ? Quote(schema) + "." : "") + Quote(entity.GetTableName()!);
            await using var command = db.Database.GetDbConnection().CreateCommand();
            command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction(); command.CommandTimeout = db.Database.GetCommandTimeout() ?? 120;
            command.CommandText = "SELECT DATALENGTH(PdfSnapshotJson),CONVERT(varbinary(max),PdfSnapshotJson) FROM " + table + " WHERE PublicId=@id AND IsDeleted=0;";
            var parameter = command.CreateParameter(); parameter.ParameterName = "@id"; parameter.Value = id; command.Parameters.Add(parameter);
            await using var reader = await command.ExecuteReaderAsync(CommandBehavior.SequentialAccess | CommandBehavior.SingleRow, ct);
            try
            {
                if (!await reader.ReadAsync(ct)) throw new InvalidOperationException("No se encontró la fotografía de la exportación PDF.");
                if (reader.GetInt64(0) > MaximumSnapshotBytes * 2L) throw SnapshotCapacity();
                await using var utf8 = Encoding.CreateTranscodingStream(reader.GetStream(1), Encoding.Unicode, Encoding.UTF8, false);
                await using var limited = new SnapshotReadStream(utf8);
                return await JsonSerializer.DeserializeAsync<CertificationRunPdfDocument>(limited, JsonOptions, ct);
            }
            catch
            {
                try { command.Cancel(); }
                catch (Exception error) when (error is System.Data.Common.DbException or InvalidOperationException) { }
                throw;
            }
        }
        finally { await db.Database.CloseConnectionAsync(); }
    }

    private static InvalidOperationException SnapshotCapacity() => new("La fotografía supera la capacidad de exportación PDF. No se generó un documento parcial.");

    private sealed class SnapshotReadStream(Stream source) : Stream
    {
        private long _bytes;
        private int Charge(int count) { if ((_bytes += count) > MaximumSnapshotBytes) throw SnapshotCapacity(); return count; }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => Charge(source.Read(buffer, offset, count));
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => Charge(await source.ReadAsync(buffer, ct));
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
