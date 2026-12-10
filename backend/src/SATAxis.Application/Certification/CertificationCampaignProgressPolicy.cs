namespace SATAxis.Application.Certification;

public static class CertificationCampaignProgressPolicy
{
    public const int NotStarted = 0;
    public const int ScopeDefinitionResolved = 2;
    public const int ScopeFrozen = 5;
    public const int AccountDiscoveryCompleted = 65;
    public const int EvidenceCaptured = 85;
    public const int EvaluationCompleted = 90;
    public const int ItemsPrepared = 93;
    public const int EvidenceSealed = 96;
    public const int ResultCommitted = 97;
    public const int ResultAudited = 98;
    public const int ViewPrepared = 99;
    public const int FinalizationSteps = 5;

    private const int AccessCalculationLastPercent = EvaluationCompleted - 1;

    public static int CalculateDiscoveryProgress(int processed, int total)
        => Math.Min(AccountDiscoveryCompleted - 1,
            CalculateProgress(processed, total, ScopeFrozen, AccountDiscoveryCompleted));

    public static int CalculateCaptureProgress(int processed, int total)
        => Math.Min(EvidenceCaptured - 1,
            CalculateProgress(processed, total, AccountDiscoveryCompleted, EvidenceCaptured));

    public static int CalculateAccessProgress(
        int processed,
        int total
    )
        => Math.Min(AccessCalculationLastPercent,
            CalculateProgress(processed, total, EvidenceCaptured, EvaluationCompleted));

    private static int CalculateProgress(int processed, int total, int start, int end)
        => processed <= 0 || total <= 0 ? start
            : start + (int)Math.Floor(Math.Min(processed, total) * (double)(end - start) / total);
}
