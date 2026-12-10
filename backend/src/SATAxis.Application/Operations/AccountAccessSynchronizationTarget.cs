namespace SATAxis.Application.Operations;

/// <summary>Destino exacto de una sincronización o consulta de cierre; no crea una Cuenta receptora ni autoriza escrituras por sí solo.</summary>
public sealed record AccountAccessSynchronizationTarget(
    long AccountId,
    long AccountTechnicalConnectionId,
    long TechnicalConnectionId,
    long ConnectorId,
    long BusinessApplicationId,
    long? ApplicationConnectorAccountRecipientId);
