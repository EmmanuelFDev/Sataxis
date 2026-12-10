using System.Text;
using Microsoft.Extensions.Configuration;
using SATAxis.Application.Abstractions;

namespace SATAxis.Infrastructure.Services;

public sealed class ReportArtifactStore : IReportArtifactStore
{
    private const string Prefix = "artifact:";
    private readonly string _root;

    public ReportArtifactStore(IConfiguration configuration)
    {
        var configured = configuration["SATAxis:ReportExports:Path"];
        _root = Path.GetFullPath(string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "SATAxis",
                "ReportExports")
            : configured);
    }

    public async Task<string> WriteAsync(
        Guid reportId,
        string format,
        string content,
        CancellationToken cancellationToken = default)
    {
        return await WriteFileAsync(reportId, Extension(format, content), async (stream, token) =>
        {
            var payload = DecodeContent(content);
            await stream.WriteAsync(payload, token);
        }, cancellationToken);
    }

    public Task<string> WriteAsync(
        Guid reportId,
        string format,
        Func<Stream, CancellationToken, Task> write,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(write);
        var extension = format.Trim().ToUpperInvariant() switch
        {
            "CSV" => "csv", "EXCEL" => "xlsx", "PDF" => "pdf", "JSON" => "json",
            "TXT" => "txt", "HTML" => "html",
            _ => throw new ArgumentException("El formato del archivo de reporte no es válido.", nameof(format))
        };
        return WriteFileAsync(reportId, extension, write, cancellationToken);
    }

    private async Task<string> WriteFileAsync(
        Guid reportId,
        string extension,
        Func<Stream, CancellationToken, Task> write,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var relative = Path.Combine(
            now.ToString("yyyy"),
            now.ToString("MM"),
            $"{reportId:N}-{Guid.NewGuid():N}.{extension}");
        var path = Resolve(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        var temporary = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            await using (var stream = new FileStream(
                temporary,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                81920,
                FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                await write(stream, cancellationToken);
                await stream.FlushAsync(cancellationToken);
            }
            cancellationToken.ThrowIfCancellationRequested();
            // Cada intento escribe su archivo. Un intento tardío no puede reemplazar
            // el archivo ya publicado por la versión vigente del ReportRun.
            File.Move(temporary, path);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }

        return Prefix + relative.Replace(Path.DirectorySeparatorChar, '/');
    }

    public Task<Stream?> OpenReadAsync(
        string reference,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(reference)
            || !reference.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return Task.FromResult<Stream?>(null);
        }

        var path = Resolve(reference[Prefix.Length..].Replace('/', Path.DirectorySeparatorChar));
        Stream? stream = File.Exists(path)
            ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920,
                FileOptions.Asynchronous | FileOptions.SequentialScan)
            : null;
        return Task.FromResult(stream);
    }

    public Task DeleteAsync(string reference, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!reference.StartsWith(Prefix, StringComparison.Ordinal))
            throw new InvalidOperationException("La referencia del archivo de reporte no es válida.");
        var path = Resolve(reference[Prefix.Length..].Replace('/', Path.DirectorySeparatorChar));
        File.Delete(path);
        return Task.CompletedTask;
    }

    private string Resolve(string relative)
    {
        if (Path.IsPathRooted(relative))
            throw new InvalidOperationException("La referencia del archivo de reporte no es válida.");
        var path = Path.GetFullPath(Path.Combine(_root, relative));
        var rootPrefix = _root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        if (!path.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("La referencia del archivo de reporte sale del almacenamiento permitido.");
        return path;
    }

    private static byte[] DecodeContent(string content)
    {
        const string base64Prefix = "base64:";
        return content.StartsWith(base64Prefix, StringComparison.Ordinal)
            ? Convert.FromBase64String(content[base64Prefix.Length..])
            : Encoding.UTF8.GetBytes(content);
    }

    private static string Extension(string format, string content)
    {
        var normalized = (format ?? string.Empty).Trim().ToUpperInvariant();
        return normalized switch
        {
            "CSV" => "csv",
            "JSON" => "json",
            "TXT" => "txt",
            "EXCEL" => "xlsx",
            "PDF" when content.StartsWith("base64:JVBER", StringComparison.Ordinal) => "pdf",
            "PDF" => "html",
            _ => "html"
        };
    }
}
