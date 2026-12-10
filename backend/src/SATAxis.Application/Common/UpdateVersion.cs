using System.ComponentModel.DataAnnotations;

namespace SATAxis.Application.Common;

/// <summary>La versión original es obligatoria; nunca se sustituye por la vigente al guardar.</summary>
public static class UpdateVersion
{
    public static byte[] RequireMatch(string? expected, byte[] current)
    {
        byte[] version;
        try { version = Convert.FromBase64String(expected ?? string.Empty); }
        catch (FormatException) { throw new ValidationException("Debe indicar una versión válida del recurso."); }
        if (version.Length != 8) throw new ValidationException("Debe indicar la versión leída del recurso.");
        if (!version.AsSpan().SequenceEqual(current))
            throw new ResourceVersionConflictException("El registro cambió. Recargue los datos antes de guardar.");
        return version;
    }
}
