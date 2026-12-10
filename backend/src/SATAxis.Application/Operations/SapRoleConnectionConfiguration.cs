using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

/// <summary>Contrato de destino RFC para roles ABAP, independiente de la base de datos SAP.</summary>
public static class SapRoleConnectionConfiguration
{
    public static bool AppliesTo(string type) => type is TechnicalConnectionTypes.SapRoles or TechnicalConnectionTypes.SapHana;

    public static IEnumerable<ValidationResult> Validate(JsonElement configuration)
    {
        if (configuration.ValueKind != JsonValueKind.Object)
        {
            yield return new("La configuración SAP debe ser un objeto JSON.");
            yield break;
        }

        string Text(string key) => configuration.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()!.Trim() : "";
        string First(params string[] keys) => keys.Select(Text).FirstOrDefault(value => value.Length > 0) ?? "";
        var mode = Text("sapConnectionMode");
        if (mode.Length == 0) mode = "Direct";
        if (mode is not ("Direct" or "LoadBalanced"))
            yield return new("El modo RFC SAP debe ser Direct o LoadBalanced.");

        if (new[] { "client", "mandante" }.Select(Text).Where(x => x.Length > 0).Distinct().Count() > 1)
            yield return new("Los valores de mandante SAP son contradictorios.");
        if (!Digits(First("client", "mandante"), 3))
            yield return new("El mandante SAP debe contener exactamente tres dígitos.");
        var language = First("language", "sapLanguage");
        if (language.Length is < 1 or > 2 || language.Any(c => !char.IsAsciiLetter(c)))
            yield return new("El idioma SAP debe contener una o dos letras.");
        if (new[] { "language", "sapLanguage" }.Select(Text).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1)
            yield return new("Los valores de idioma SAP son contradictorios.");

        if (mode == "Direct")
        {
            var hosts = new[] { "host", "destination", "sapDestination" }.Select(Text).Where(x => x.Length > 0).ToArray();
            if (hosts.Length == 0) yield return new("El servidor de aplicaciones SAP es obligatorio.");
            if (hosts.Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1)
                yield return new("Los valores del servidor SAP son contradictorios.");
            if (!Digits(Text("systemNumber"), 2))
                yield return new("El número de sistema SAP debe contener exactamente dos dígitos.");
            if (First("sapMessageServer", "sapMessageServerService", "sapSystemId", "sapLogonGroup").Length > 0)
                yield return new("La conexión SAP directa no admite parámetros de balanceo.");
        }
        else if (mode == "LoadBalanced")
        {
            if (Text("sapMessageServer").Length == 0) yield return new("El servidor de mensajes SAP es obligatorio.");
            var service = Text("sapMessageServerService");
            if (!ValidMessageService(service))
                yield return new("El servicio de mensajes SAP debe ser un puerto entre 1 y 65535 o un nombre de hasta 64 caracteres, comenzando con una letra y usando letras, números, guion o guion bajo.");
            var sid = Text("sapSystemId");
            if (sid.Length != 3 || !char.IsAsciiLetter(sid[0]) || sid.Any(c => !char.IsAsciiLetterOrDigit(c)))
                yield return new("El identificador del sistema SAP debe tener tres caracteres alfanuméricos y comenzar con una letra.");
            if (Text("sapLogonGroup").Length == 0) yield return new("El grupo de acceso SAP es obligatorio.");
            if (First("host", "destination", "sapDestination", "systemNumber").Length > 0)
                yield return new("La conexión SAP balanceada no admite servidor de aplicaciones ni número de sistema.");
        }
        if (Text("credentialSource") is not ("" or "Manual"))
            yield return new("La conexión SAP requiere una cuenta técnica con credencial protegida; PAM no está habilitado para RFC.");
    }

    private static bool Digits(string value, int length) => value.Length == length && value.All(char.IsAsciiDigit);

    private static bool ValidMessageService(string value) => value.Length == 0
        || (value.Length <= 5 && value.All(char.IsAsciiDigit) && int.TryParse(value, out var port) && port is >= 1 and <= 65535)
        || (value.Length <= 64 && char.IsAsciiLetter(value[0]) && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'));
}
