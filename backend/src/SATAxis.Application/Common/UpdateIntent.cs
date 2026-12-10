namespace SATAxis.Application.Common;

/// <summary>Nombres públicos solicitados y cambios efectivos; no contiene valores sensibles.</summary>
public sealed record UpdateIntent(
    IReadOnlyList<string> RequestedProperties,
    IReadOnlyList<string> ChangedProperties);
