namespace SATAxis.Application.AccountDiscovery;

/// <summary>Una expresión completa, compartida por las Aplicaciones del Conector.</summary>
public sealed record AccountNamePolicy(string Expression, bool CaseSensitive = false);
