namespace SATAxis.Infrastructure.AccountDiscovery;

/// <summary>Resultado de una lectura por ID; el DN de AD proviene de esa misma lectura.</summary>
internal sealed record AccountIdentityVerification(bool Verified, string? DistinguishedName = null);
