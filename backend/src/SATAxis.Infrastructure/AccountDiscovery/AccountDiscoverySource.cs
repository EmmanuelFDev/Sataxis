using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.AccountDiscovery;

internal sealed record AccountDiscoverySource(Connector Connector, ConnectorAccountIdentification Identification,
    IReadOnlyDictionary<string, string> Configuration, string Revision)
{
    // La verificación de una clave natural no acredita continuidad de la instancia SAP.
    internal string VerifiedResolutionStatus => Identification.ExternalAccountIdType == "SapClientUserName"
        ? AccountTechnicalConnectionResolutionStatuses.NaturalKeyVerified
        : AccountTechnicalConnectionResolutionStatuses.Verified;
}
