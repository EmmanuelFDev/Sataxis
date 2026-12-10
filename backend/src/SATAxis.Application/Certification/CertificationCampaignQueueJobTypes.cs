using System.Text.Json;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Certification;

public static class CertificationCampaignQueueJobTypes
{
    public const string Execute = "CertificationCampaign.Execute";
    public const string RetryFailedSources = "CertificationCampaign.RetryFailedSources";
    public const string RemediateRun = "CertificationCampaign.RemediateRun";

    public static bool IsEvaluation(string jobType)
        => string.Equals(jobType, Execute, StringComparison.OrdinalIgnoreCase)
            || string.Equals(jobType, RetryFailedSources, StringComparison.OrdinalIgnoreCase);
}
