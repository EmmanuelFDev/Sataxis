using System.Text.Json;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal static class CertificationWorkbenchCampaignControlReader
{
    internal static string ReasonSuffix(string? reason) => string.IsNullOrWhiteSpace(reason)
        ? "." : $" Motivo: {reason.Trim()}.";

    internal static CertificationWorkbenchCampaignControlRequest ReadCampaignControlRequest(
        JsonElement payload,
        string missingRowVersionMessage
    )
    {
        var reason = CertificationWorkbenchPayloadReader.StringProp(
            payload,
            "reason"
        )?.Trim();
        var expectedRowVersion = CertificationWorkbenchPayloadReader.StringProp(
            payload,
            "rowVersion"
        );

        if (expectedRowVersion is null)
        {
            return new CertificationWorkbenchCampaignControlRequest(
                null,
                null,
                UseCaseResponse.BadRequest(missingRowVersionMessage)
            );
        }

        return new CertificationWorkbenchCampaignControlRequest(
            reason,
            expectedRowVersion,
            null
        );
    }

    internal static bool MatchesExpectedRowVersion(
        CertificationCampaign campaign,
        string expectedRowVersion
    )
    {
        return string.Equals(
            expectedRowVersion,
            Convert.ToBase64String(campaign.RowVersion),
            StringComparison.Ordinal
        );
    }
}
