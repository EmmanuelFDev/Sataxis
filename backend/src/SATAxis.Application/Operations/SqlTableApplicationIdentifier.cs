using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SATAxis.Application.Operations;

/// <summary>Valor externo y discriminador físico del mecanismo de tabla SQL.</summary>
public static class SqlTableApplicationIdentifier
{
    public static string Normalize(string? value, string type, bool required = true)
    {
        var text = value?.Trim() ?? string.Empty;
        if (text.Length > 128) throw new InvalidOperationException("El identificador externo admite hasta 128 caracteres.");
        if (type is not ("Text" or "Int32" or "Int64"))
            throw new InvalidOperationException("El tipo del identificador externo no está admitido.");
        if (text.Length == 0)
            return required ? throw new InvalidOperationException("Configure el identificador externo de la Aplicación en su asociación con el Conector.") : text;
        return type switch
        {
            "Text" => text,
            "Int32" when int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)
                => number.ToString(CultureInfo.InvariantCulture),
            "Int64" when long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)
                => number.ToString(CultureInfo.InvariantCulture),
            _ => throw new InvalidOperationException("El identificador externo debe ser un número entero dentro del rango del tipo SQL configurado.")
        };
    }

    public static string Scope(ConnectorAccessMechanismConfiguration mechanism, string? value)
    {
        if (string.IsNullOrWhiteSpace(mechanism.ApplicationColumn)) return string.Empty;
        var identifier = Normalize(value, mechanism.ApplicationIdentifierType);
        // El discriminador pertenece al destino físico. No usa el ID lógico de la Aplicación ni del Conector.
        var parts = new[] { mechanism.Schema, mechanism.Table, mechanism.AccessColumn, mechanism.ApplicationColumn,
            mechanism.ApplicationIdentifierType, identifier };
        return "SQLTABLE:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(parts))));
    }
}
