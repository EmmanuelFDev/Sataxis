namespace SATAxis.Application.AccountDiscovery;

/// <summary>Incluye Personas ajenas a la campaña para detectar colisiones sin certificar sus accesos.</summary>
public sealed record AccountPolicyOwnerEvaluation(Guid PersonId, bool Matches, string? ErrorCode = null);
