using System.Text.Json;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Certification;

public static class CertificationEvidenceCoverage
{
    public static bool IsAvailable(
        CertificationAccessFact fact,
        long? connectorId,
        IReadOnlySet<(long AccountId, long ConnectorId)> completeAccountConnectors
    )
    {
        if (fact.ObservedSources.Count > 0)
        {
            return true;
        }
        return fact.AccountId is > 0 && connectorId is > 0
               && completeAccountConnectors.Contains((fact.AccountId.Value, connectorId.Value));
    }
}
