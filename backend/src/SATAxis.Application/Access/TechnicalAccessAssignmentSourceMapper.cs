using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Access;

public static class TechnicalAccessAssignmentSourceMapper
{
    public static IReadOnlyCollection<TechnicalAccessAssignmentSourceContext> FromEffectiveOrigins(
        IEnumerable<EffectiveAccessOrigin> origins,
        string? fallbackReason = null,
        string sourceRouteKey = "",
        long? requestedTechnicalRoleId = null,
        string resolutionFingerprint = "",
        string resolutionPathsJson = ""
    )
    {
        return origins
            .Where(origin => origin.SourceId > 0 && origin.SourceType != "TechnicalAssignmentSource")
            .Select(origin => new
            {
                Origin = origin,
                SourceType = origin.PersonAdditionalLaborRoleAssignmentId.HasValue
                    ? TechnicalAccessAssignmentSourceTypes.PersonAdditionalLaborRoleAssignment
                    : origin.PersonAgileRoleAssignmentId.HasValue
                        ? TechnicalAccessAssignmentSourceTypes.PersonAgileRoleAssignment
                        : origin.PersonOrganizationalAssignmentId.HasValue
                            ? TechnicalAccessAssignmentSourceTypes.PersonOrganizationalAssignment
                            : TechnicalAccessAssignmentSourceTypes.EffectiveAccessOrigin,
                SourceReference = origin.PersonAdditionalLaborRoleAssignmentId
                    ?? origin.PersonAgileRoleAssignmentId
                    ?? origin.PersonOrganizationalAssignmentId
                    ?? origin.SourceId
            })
            .GroupBy(
                item => $"{item.SourceType}:{item.SourceReference}",
                StringComparer.Ordinal
            )
            // La misma asignación puede justificar un destino por varios Roles.
            // Su fuente termina cuando finaliza el último origen, no el primero enumerado.
            .Select(group => group.OrderByDescending(item => !item.Origin.ValidTo.HasValue)
                .ThenByDescending(item => item.Origin.ValidTo).First())
            .Select(item => TechnicalAccessAssignmentSourceContext.Justification(
                item.SourceType,
                item.SourceReference.ToString(),
                string.IsNullOrWhiteSpace(item.Origin.SourceName)
                    ? item.Origin.SourceType
                    : item.Origin.SourceName,
                string.IsNullOrWhiteSpace(item.Origin.Reason)
                    ? fallbackReason ?? string.Empty
                    : item.Origin.Reason,
                item.Origin.ValidTo,
                sourceRouteKey: sourceRouteKey,
                requestedTechnicalRoleId: requestedTechnicalRoleId,
                resolutionFingerprint: resolutionFingerprint,
                resolutionPathsJson: resolutionPathsJson
            ))
            .ToArray();
    }
}
