using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;

namespace SATAxis.Api.Security;

internal enum DownloadSource { Report, Audit }

internal sealed class DownloadPermissionFilter(IServiceScopeFactory scopes, DownloadSource source) : IAsyncResultFilter
{
    public async Task OnResultExecutionAsync(ResultExecutingContext context, ResultExecutionDelegate next)
    {
        if (context.Result is FileResult file)
        {
            var reportId = source == DownloadSource.Report ? Guid.Parse(context.RouteData.Values["id"]!.ToString()!) : Guid.Empty;
            var includeTechnical = bool.TryParse(context.HttpContext.Request.Query["includeTechnical"].FirstOrDefault(), out var requested) && requested;
            var content = file switch
            {
                FileStreamResult streamed => streamed.FileStream,
                FileContentResult buffered => new MemoryStream(buffered.FileContents, writable: false),
                _ => throw new InvalidOperationException("El formato de respuesta no permite revalidar la descarga.")
            };
            context.HttpContext.Response.Headers.CacheControl = "no-store";
            // IIS puede cerrar una respuesta sin tramas pendientes y el cliente necesita detectar la entrega incompleta.
            // MVC obtiene la longitud automáticamente sólo de streams que admiten búsqueda.
            if (!content.CanSeek) context.HttpContext.Response.ContentLength = content.Length;
            context.Result = new FileStreamResult(new AuthorizedDownloadStream(content, ct => ValidateAsync(reportId, includeTechnical, ct)), file.ContentType)
            {
                FileDownloadName = file.FileDownloadName,
                EnableRangeProcessing = file.EnableRangeProcessing,
                EntityTag = file.EntityTag,
                LastModified = file.LastModified,
            };
        }

        await next();
    }

    private async Task ValidateAsync(Guid reportId, bool includeTechnical, CancellationToken ct)
    {
        // Los reportes históricos pueden mantener un lector abierto en la conexión de la acción MVC.
        await using var scope = scopes.CreateAsyncScope();
        try
        {
            if (source == DownloadSource.Audit)
            {
                var permissions = scope.ServiceProvider.GetRequiredService<IResourcePermissionEvaluator>();
                string[] required = [AuditLogPermissions.Read, AuditLogPermissions.ReadDetails, AuditLogPermissions.Export];
                if (includeTechnical) required = [.. required, AuditLogPermissions.ReadTechnical];
                await permissions.RequireAsync(required, ct);
                return;
            }

            var reports = scope.ServiceProvider.GetRequiredService<IReportService>();
            if (await reports.CanContinueDownloadAsync(reportId, ct)) return;
        }
        catch (UnauthorizedAccessException) { }

        throw new DownloadAuthorizationLostException();
    }
}

internal sealed class DownloadAuthorizationLostException()
    : UnauthorizedAccessException("La descarga se interrumpió porque el usuario ya no tiene acceso al archivo.")
{ }

internal sealed class AuthorizedDownloadStream(
    Stream content, Func<CancellationToken, Task> validate, TimeProvider? timeProvider = null) : Stream
{
    internal const int BytesPerValidation = 4 * 1024 * 1024;
    internal static readonly TimeSpan ValidationInterval = TimeSpan.FromSeconds(2);
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private long? _lastValidation;
    private int _bytesSinceValidation;

    public override bool CanRead => content.CanRead;
    public override bool CanSeek => content.CanSeek;
    public override bool CanWrite => false;
    public override long Length => content.Length;
    public override long Position { get => content.Position; set => content.Position = value; }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (_lastValidation is not long last || _timeProvider.GetElapsedTime(last) >= ValidationInterval
            || _bytesSinceValidation >= BytesPerValidation)
        {
            await validate(cancellationToken);
            _lastValidation = _timeProvider.GetTimestamp();
            _bytesSinceValidation = 0;
        }

        var available = Math.Min(BytesPerValidation - _bytesSinceValidation, buffer.Length);
        var read = await content.ReadAsync(buffer[..available], cancellationToken);
        _bytesSinceValidation += read;
        return read;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => content.Seek(offset, origin);
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override void Flush() => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing) content.Dispose();
        base.Dispose(disposing);
    }

    public override async ValueTask DisposeAsync()
    {
        await content.DisposeAsync();
        GC.SuppressFinalize(this);
    }
}
