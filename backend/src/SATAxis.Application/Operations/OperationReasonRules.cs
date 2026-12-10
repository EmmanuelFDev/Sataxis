using System.ComponentModel.DataAnnotations;
using System.Text.Json;

namespace SATAxis.Application.Operations;

/// <summary>Resuelve y valida el motivo sin modificar las políticas que lo originan.</summary>
public static class OperationReasonRules
{
    public const int MaximumLength = 4000;

    public static string? ReadMetadata(JsonElement payload)
    {
        if (payload.ValueKind != JsonValueKind.Object)
            throw new ValidationException("La solicitud debe ser un objeto.");
        var values = payload.EnumerateObject().Where(property =>
            property.Name.Equals("operationReason", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (values.Length > 1)
            throw new ValidationException("El Motivo no puede indicarse más de una vez.");
        if (values.Length == 0 || values[0].Value.ValueKind == JsonValueKind.Null) return null;
        if (values[0].Value.ValueKind != JsonValueKind.String)
            throw new ValidationException("El Motivo debe ser texto o nulo.");
        return values[0].Value.GetString();
    }

    public static OperationReasonMode ParseGeneralMode(string? value)
    {
        var configured = value ?? nameof(OperationReasonMode.Optional);
        if (!Enum.TryParse<OperationReasonMode>(configured, true, out var mode)
            || !Enum.IsDefined(mode)
            || !mode.ToString().Equals(configured, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("El modo general de motivo no es válido.");
        return mode;
    }

    public static OperationReasonResolution Resolve(
        OperationReasonMode generalMode,
        ActionOperationReasonMode actionMode,
        bool requiresApproval,
        bool operationRequiresReason)
    {
        if (!Enum.IsDefined(generalMode))
            throw new ArgumentOutOfRangeException(nameof(generalMode), "El modo general de motivo no es válido.");

        var baseMode = actionMode switch
        {
            ActionOperationReasonMode.Inherit => generalMode,
            ActionOperationReasonMode.Hidden => OperationReasonMode.Hidden,
            ActionOperationReasonMode.Optional => OperationReasonMode.Optional,
            ActionOperationReasonMode.Required => OperationReasonMode.Required,
            _ => throw new ArgumentOutOfRangeException(nameof(actionMode), "El modo de motivo de la política no es válido.")
        };
        var effective = requiresApproval || operationRequiresReason ? OperationReasonMode.Required : baseMode;
        return new(baseMode, effective, requiresApproval, operationRequiresReason);
    }

    public static string? NormalizeAndValidate(string? reason, OperationReasonMode mode)
    {
        if (!Enum.IsDefined(mode))
            throw new ArgumentOutOfRangeException(nameof(mode), "El modo de motivo no es válido.");
        if (reason?.Length > MaximumLength)
            throw new ValidationException("El motivo no puede superar los 4000 caracteres.");
        var normalized = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (normalized is null && mode == OperationReasonMode.Required)
            throw new ValidationException("Debe indicar un motivo.");
        return normalized;
    }

    public static OperationReasonMode MostDemanding(IEnumerable<OperationReasonResolution> resolutions)
    {
        ArgumentNullException.ThrowIfNull(resolutions);
        var modes = resolutions.Select(value => value.EffectiveMode).ToArray();
        if (modes.Length == 0 || modes.Any(mode => !Enum.IsDefined(mode)))
            throw new ArgumentException("Debe indicar al menos una regla de motivo válida.", nameof(resolutions));
        return modes.Max();
    }
}
