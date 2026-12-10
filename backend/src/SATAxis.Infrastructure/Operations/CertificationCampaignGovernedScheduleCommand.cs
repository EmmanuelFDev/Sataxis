namespace SATAxis.Infrastructure.Operations;

/// <summary>Intención congelada de agenda; no contiene credenciales ni configuración técnica del Conector.</summary>
internal sealed record CertificationCampaignGovernedScheduleCommand(string Action, string RequestJson, string BeforeDefinitionJson);
