using SATAxis.Domain.Entities;

namespace SATAxis.Application.Access;

public sealed record TechnicalAccessAssignmentSourceContext(
    string SourceCategory,
    string SourceType,
    string SourceReference,
    string SourceName,
    string Reason = "",
    DateTimeOffset? ValidUntil = null,
    Guid? CorrelationId = null,
    string EvidenceReference = "",
    string SourceRouteKey = "",
    long? RequestedTechnicalRoleId = null,
    string ResolutionFingerprint = "",
    string ResolutionPathsJson = ""
)
{
    public static TechnicalAccessAssignmentSourceContext Justification(
        string sourceType,
        string sourceReference,
        string sourceName,
        string reason = "",
        DateTimeOffset? validUntil = null,
        Guid? correlationId = null,
        string evidenceReference = "",
        string sourceRouteKey = "",
        long? requestedTechnicalRoleId = null,
        string resolutionFingerprint = "",
        string resolutionPathsJson = ""
    )
    {
        return new(
            TechnicalAccessAssignmentSourceCategories.Justification,
            sourceType,
            sourceReference,
            sourceName,
            reason,
            validUntil,
            correlationId,
            evidenceReference,
            sourceRouteKey,
            requestedTechnicalRoleId,
            resolutionFingerprint,
            resolutionPathsJson
        );
    }

    public static TechnicalAccessAssignmentSourceContext Observation(
        string sourceType,
        string sourceReference,
        string sourceName,
        string reason = "",
        Guid? correlationId = null,
        string evidenceReference = ""
    )
    {
        return new(
            TechnicalAccessAssignmentSourceCategories.Observation,
            sourceType,
            sourceReference,
            sourceName,
            reason,
            null,
            correlationId,
            evidenceReference
        );
    }
}
