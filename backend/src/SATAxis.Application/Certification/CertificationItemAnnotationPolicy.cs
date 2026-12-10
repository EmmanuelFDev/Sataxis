namespace SATAxis.Application.Certification;

public static class CertificationItemAnnotationPolicy
{
    private static readonly HashSet<string> AllowedEvidenceExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".csv",
        ".docx",
        ".eml",
        ".jpeg",
        ".jpg",
        ".json",
        ".log",
        ".msg",
        ".pdf",
        ".png",
        ".txt",
        ".xlsx",
        ".xml",
        ".zip"
    };

    public static CertificationItemAnnotationContent Normalize(
        CertificationItemAnnotationRequest request,
        int maxFileBytes
    )
    {
        var comment = request.Comment?.Trim() ?? string.Empty;
        if (comment.Length > 4000)
        {
            throw new ArgumentException("El comentario no puede superar los 4000 caracteres.");
        }

        var hasFileData = !string.IsNullOrWhiteSpace(request.FileName)
                          || !string.IsNullOrWhiteSpace(request.ContentType)
                          || request.FileContent is
                          {
                              Length: > 0
                          };
        if (!hasFileData)
        {
            if (comment.Length == 0)
            {
                throw new ArgumentException("Ingrese un comentario o seleccione un archivo de evidencia.");
            }
            return new CertificationItemAnnotationContent(
                comment,
                string.Empty,
                string.Empty,
                Array.Empty<byte>()
            );
        }

        var fileName = SafeEvidenceFileName(request.FileName);
        var extension = Path.GetExtension(fileName);
        if (!AllowedEvidenceExtensions.Contains(extension))
        {
            throw new ArgumentException("El tipo de archivo no está permitido como evidencia. Use PDF, imagen, texto, datos, correo, documento de Office o ZIP.");
        }
        var fileContent = request.FileContent ?? Array.Empty<byte>();
        if (fileContent.Length == 0)
        {
            throw new ArgumentException("El archivo de evidencia está vacío.");
        }
        if (fileContent.Length > maxFileBytes)
        {
            throw new ArgumentException($"El archivo de evidencia supera el máximo permitido de {maxFileBytes / (1024 * 1024)} MB.");
        }
        var contentType = (request.ContentType?.Trim() ?? string.Empty).ToLowerInvariant();
        if (contentType.Length == 0
            || contentType.Length > 150
            || contentType.Contains('\r')
            || contentType.Contains('\n'))
        {
            contentType = "application/octet-stream";
        }
        return new CertificationItemAnnotationContent(
            comment,
            fileName,
            contentType,
            fileContent
        );
    }

    private static string SafeEvidenceFileName(
        string? value
    )
    {
        var candidate = (value ?? string.Empty).Replace(
            '\\',
            '/'
        );
        candidate = candidate[(candidate.LastIndexOf('/') + 1)..];
        candidate = new string(
                candidate.Where(character => !char.IsControl(character)).ToArray()
            )
            .Trim();
        if (candidate.Length == 0)
        {
            throw new ArgumentException("El archivo de evidencia debe tener un nombre.");
        }
        if (candidate.Length > 255)
        {
            throw new ArgumentException("El nombre del archivo de evidencia no puede superar los 255 caracteres.");
        }
        return candidate;
    }
}
