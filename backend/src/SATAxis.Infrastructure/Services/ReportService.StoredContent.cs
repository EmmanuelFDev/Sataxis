using SATAxis.Application.Auth;
using SATAxis.Infrastructure.Operations;
using System.Data;
using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    public async Task ValidateCurrentDownloadPermissionAsync(CancellationToken cancellationToken = default)
    {
        if (_reportActor is null) throw new UnauthorizedAccessException("No se identificó al usuario de la descarga.");
        await new ResourcePermissionEvaluator(_db, _reportActor).RequireAsync(
            [ReportRunPermissions.Read, ReportRunPermissions.Download], cancellationToken);
    }

    public async Task<bool> CanContinueDownloadAsync(Guid id, CancellationToken cancellationToken = default)
    {
        if (_reportActor is null) return false;
        var grants = await new ResourcePermissionEvaluator(_db, _reportActor).ReadCurrentAsync(cancellationToken);
        if (!grants.Contains(ReportRunPermissions.Read) || !grants.Contains(ReportRunPermissions.Download)) return false;

        var run = _db.ReportRuns.AsNoTracking().Where(report => report.PublicId == id && report.Status == "Completed");
        var readable = await CertificationPdfReportAccess.FilterAsync(run, _db, _reportActor, cancellationToken, _directoryAuthorization, grants);
        return await readable.AnyAsync(cancellationToken);
    }

    public async Task<Stream?> OpenRunContentAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var run = await GetRunAsync(id, cancellationToken);
        if (run is null) return null;
        if (run.Content.StartsWith("artifact:", StringComparison.Ordinal))
            return _artifactStore is null ? null : await _artifactStore.OpenReadAsync(run.Content, cancellationToken);
        var binary = run.Format.ToUpperInvariant() is "EXCEL" or "XLS" or "XLSX" || run.ContentType == "application/pdf";
        if (!_db.Database.IsSqlServer())
        {
            if (run.Content.StartsWith("database:", StringComparison.Ordinal))
                throw new InvalidOperationException("La lectura secuencial de contenido histórico requiere SQL Server.");
            return new MemoryStream(binary && run.Content.StartsWith("base64:", StringComparison.Ordinal)
                ? Convert.FromBase64String(run.Content[7..]) : Encoding.UTF8.GetBytes(run.Content), false);
        }
        await _db.Database.OpenConnectionAsync(cancellationToken);
        DbCommand? command = null; DbDataReader? reader = null;
        try
        {
            command = _db.Database.GetDbConnection().CreateCommand();
            command.Transaction = _db.Database.CurrentTransaction?.GetDbTransaction();
            command.CommandText = $"""
                SELECT format.IsBase64,
                       CASE WHEN format.IsBase64 = 1 THEN DATALENGTH(base64.Data) / 8 * 3 -
                           CASE WHEN RIGHT(base64.Data,2)=N'==' THEN 2 WHEN RIGHT(base64.Data,1)=N'=' THEN 1 ELSE 0 END
                           ELSE DATALENGTH(CONVERT(varchar(max),r.Content COLLATE Latin1_General_100_BIN2_UTF8)) END,
                       CONVERT(varbinary(max),payload.Data)
                FROM {ReportSqlTable<ReportRun>("r")}
                CROSS APPLY (VALUES (CONVERT(bit, CASE WHEN @binary=1 AND LEFT(r.Content,7)=N'base64:' THEN 1 ELSE 0 END))) format(IsBase64)
                CROSS APPLY (VALUES (CASE WHEN format.IsBase64=1 THEN SUBSTRING(r.Content,8,2147483647) ELSE r.Content END)) payload(Data)
                CROSS APPLY (VALUES (CASE WHEN format.IsBase64=1 THEN REPLACE(TRANSLATE(payload.Data, NCHAR(9)+NCHAR(10)+NCHAR(11)+NCHAR(12)+NCHAR(13), N'     '), N' ', N'') END)) base64(Data)
                WHERE r.PublicId=@id AND r.IsDeleted=0;
                """;
            foreach (var (name, value) in new (string, object)[] { ("@id", id), ("@binary", binary) })
            { var parameter = command.CreateParameter(); parameter.ParameterName = name; parameter.Value = value; command.Parameters.Add(parameter); }
            command.CommandTimeout = _db.Database.GetCommandTimeout() ?? 120;
            reader = await command.ExecuteReaderAsync(CommandBehavior.SequentialAccess | CommandBehavior.SingleRow, cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            { await reader.DisposeAsync(); await command.DisposeAsync(); await _db.Database.CloseConnectionAsync(); return null; }
            var base64 = reader.GetBoolean(0);
            var contentLength = reader.GetInt64(1);
            Stream content = Encoding.CreateTranscodingStream(reader.GetStream(2), Encoding.Unicode, Encoding.UTF8, leaveOpen: false);
            if (base64) content = new CryptoStream(content, new FromBase64Transform(), CryptoStreamMode.Read);
            return new StoredReportStream(content, contentLength, reader, command, () => _db.Database.CloseConnection());
        }
        catch
        {
            if (reader is not null) await reader.DisposeAsync();
            if (command is not null) await command.DisposeAsync();
            await _db.Database.CloseConnectionAsync(); throw;
        }
    }

    private sealed class StoredReportStream(Stream inner, long contentLength, DbDataReader reader, DbCommand command, Action closeConnection) : Stream
    {
        private bool _disposed;
        public override bool CanRead => !_disposed && inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => contentLength;
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => inner.ReadAsync(buffer, ct);
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => inner.ReadAsync(buffer, offset, count, ct);
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing && !_disposed)
            {
                _disposed = true;
                try { inner.Dispose(); }
                finally { try { reader.Dispose(); } finally { try { command.Dispose(); } finally { closeConnection(); } } }
            }
            base.Dispose(disposing);
        }
        public override async ValueTask DisposeAsync()
        {
            if (_disposed) return; _disposed = true;
            try { await inner.DisposeAsync(); }
            finally { try { await reader.DisposeAsync(); } finally { try { await command.DisposeAsync(); } finally { closeConnection(); } } }
            GC.SuppressFinalize(this);
        }
    }
}
