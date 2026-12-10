using System.Security.Cryptography;
using System.Text;

namespace SATAxis.Application.Certification;

public static class CertificationPersonIncidentProjector
{
    public static bool IsAccess(string kind) => kind is CertificationAccessKinds.TechnicalRole
        or CertificationAccessKinds.TechnicalPermission;

    public static string? IncidentId(CertificationEvaluation evaluation,
        IReadOnlyList<CertificationEvaluation>? context = null)
    {
        if (!IsIncident(evaluation)) return null;
        evaluation = Root(evaluation, context);
        var connector = evaluation.RecipientResolution?.ConnectorId.ToString("N")
            ?? CoverageConnector(evaluation.AccessCode) ?? evaluation.ConnectorName;
        // Una selección receptora afecta al destino, aunque una fila esperada no
        // tenga Cuenta y otra observada sí. No son dos causas independientes.
        var recipientIssue = Reason(evaluation) is CertificationEvaluationReasonCodes.MissingRecipientAccount
            or CertificationEvaluationReasonCodes.AmbiguousRecipientAccount
            or CertificationEvaluationReasonCodes.MissingApplicationConnector;
        var target = recipientIssue && evaluation.PersonId.HasValue ? "recipient:" + evaluation.BusinessApplicationId
            : evaluation.AccountId?.ToString()
            ?? evaluation.RecipientResolution?.AccountId?.ToString("N")
            ?? (evaluation.AccessKind == CertificationAccessKinds.AccountDiscovery && evaluation.PersonId.HasValue
                ? "discovery" : evaluation.PersonId.HasValue
                    ? "recipient:" + evaluation.BusinessApplicationId : evaluation.CanonicalKey);
        var key = $"{evaluation.PersonId}|{target}|{connector}|{Reason(evaluation)}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))).ToLowerInvariant();
    }

    public static IReadOnlyList<CertificationPersonIncident> Project(IReadOnlyList<CertificationEvaluation> evaluations,
        IReadOnlyList<CertificationHierarchyTechnicalApplication>? scopeApplications = null)
        => evaluations.Where(IsIncident)
            .GroupBy(evaluation => IncidentId(evaluation, evaluations)!, StringComparer.Ordinal)
            .Select(group =>
            {
                var first = Root(group.OrderByDescending(item => item.Expected)
                    .ThenBy(item => item.CanonicalKey, StringComparer.Ordinal).First(), evaluations);
                return FromRoot(group.Key, first, group.Select(x => x.ApplicationName),
                    group.Where(x => IsAccess(x.AccessKind)).Select(x => x.CanonicalKey).Distinct().Count(), scopeApplications);
            }).OrderBy(x => x.ConnectorName).ThenBy(x => x.AccountName).ThenBy(x => x.Id).ToArray();

    /// <summary>Presenta una causa ya consolidada; los conteos y sus accesos pueden consultarse por página.</summary>
    public static CertificationPersonIncident FromRoot(string id, CertificationEvaluation first,
        IEnumerable<string> applications, int affectedAccessCount,
        IReadOnlyList<CertificationHierarchyTechnicalApplication>? scopeApplications = null)
    {
        var reason = Reason(first);
        var connectorId = first.RecipientResolution?.ConnectorId
            ?? (Guid.TryParse(CoverageConnector(first.AccessCode), out var parsedConnector) ? parsedConnector : (Guid?)null);
        if (first.AccessKind == CertificationAccessKinds.AccountDiscovery && connectorId.HasValue)
            applications = applications.Concat((scopeApplications ?? [])
                .Where(application => application.ConnectorIds?.Contains(connectorId.Value) == true
                    && (!first.BusinessApplicationId.HasValue || application.BusinessApplicationId == first.BusinessApplicationId))
                .Select(application => application.ApplicationName));
        return new CertificationPersonIncident(id, reason, Title(reason),
            reason == CertificationEvaluationReasonCodes.ExternalAccountAbsent
                ? "La captura confirmó que la Cuenta externa receptora exacta no existe. Resolver o restablecer la Cuenta y volver a consultar antes de asignar permisos."
                : first.EvaluationExplanation,
            EvaluationSeverity(first), true,
            first.RecipientResolution?.AccountName ?? first.AccountName,
            first.RecipientResolution?.ConnectorName ?? first.ConnectorName,
            applications.Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase).Order().ToArray(),
            affectedAccessCount,
            connectorId) { Diagnostic = first.Diagnostic };
    }

    private static string EvaluationSeverity(CertificationEvaluation evaluation)
        => evaluation.EvaluationReasonCode == CertificationEvaluationReasonCodes.ExternalAccountAbsent
            || evaluation.AccessComparisonResult == CertificationAccessComparisonResults.NotEvaluable
                ? "Error"
                : "Desvío";

    public static CertificationEvaluation Root(CertificationEvaluation evaluation,
        IReadOnlyList<CertificationEvaluation>? context)
    {
        if (context is not null && MissingExternalAccountDiscoveryConnector(evaluation) is string missingConnector)
        {
            // El ID de Conector ya identifica la Plataforma. La fila de descubrimiento
            // puede recibir esa Plataforma después, al enriquecer el detalle histórico.
            var expected = context.Where(candidate => candidate.PersonId == evaluation.PersonId
                && candidate.Expected
                && candidate.RecipientResolution?.ConnectorId.ToString("N") == missingConnector).ToArray();
            if (expected.Length > 0 && expected.All(candidate =>
                candidate.EvaluationReasonCode == CertificationEvaluationReasonCodes.ExternalAccountAbsent))
                return expected.OrderBy(candidate => candidate.AccountId).First();
        }
        // Una falla de descubrimiento puede dejar varios permisos sin evidencia.
        // Todos conservan la misma incidencia causal de Persona y Conector.
        if (context is null || MissingEvidenceDiscoveryConnector(evaluation) is not Guid connectorId) return evaluation;
        return context.FirstOrDefault(candidate => candidate.PersonId == evaluation.PersonId
            && candidate.AccessKind == CertificationAccessKinds.AccountDiscovery
            && candidate.AccessComparisonResult == CertificationAccessComparisonResults.NotEvaluable
            && CoverageConnector(candidate.AccessCode) == connectorId.ToString("N")) ?? evaluation;
    }

    // Permiten seleccionar en SQL el contexto causal mínimo, sin volver a definir
    // sus reglas ni reunir todos los accesos de una Persona en aplicación.
    public static string? MissingExternalAccountDiscoveryConnector(CertificationEvaluation evaluation)
        => evaluation.AccessKind == CertificationAccessKinds.AccountDiscovery
            && evaluation.EvaluationReasonCode == "AccountDiscoveryMissingExternalAccount"
            ? CoverageConnector(evaluation.AccessCode) : null;

    public static Guid? MissingEvidenceDiscoveryConnector(CertificationEvaluation evaluation)
        => IsAccess(evaluation.AccessKind)
            && evaluation.AccessComparisonResult == CertificationAccessComparisonResults.NotEvaluable
            && Reason(evaluation) is (CertificationEvaluationReasonCodes.MissingSourceEvidence
                or CertificationEvaluationReasonCodes.ExternalAccountNotIdentified)
            && evaluation.RecipientResolution?.ConnectorId is Guid connectorId && connectorId != Guid.Empty
            ? connectorId : null;

    public static bool IsIncident(CertificationEvaluation evaluation)
        => evaluation.AccessComparisonResult == CertificationAccessComparisonResults.NotEvaluable
            // La ausencia del receptor impide completar la evaluación de sus accesos.
            // Un hallazgo confirmado sobre la Cuenta pertenece a Desvíos, no a Incidencias.
            || IsAccess(evaluation.AccessKind)
                && evaluation.EvaluationReasonCode == CertificationEvaluationReasonCodes.ExternalAccountAbsent
            || !IsAccess(evaluation.AccessKind) && evaluation.AccessComparisonResult
                is not (CertificationAccessComparisonResults.Compliant or CertificationAccessComparisonResults.NotApplicable)
                && !CertificationPersonResultSemantics.IsFinding(evaluation.AccessComparisonResult);

    private static string Reason(CertificationEvaluation evaluation)
        => string.IsNullOrWhiteSpace(evaluation.EvaluationReasonCode)
            ? !IsAccess(evaluation.AccessKind) && CertificationPersonResultSemantics.IsFinding(evaluation.AccessComparisonResult)
                ? $"{evaluation.AccessKind}:{evaluation.AccessComparisonResult}"
                : CertificationEvaluationReasonCodes.MissingSourceEvidence
            : evaluation.EvaluationReasonCode;

    public static string? CoverageConnector(string code)
    {
        foreach (var prefix in new[] { "DISCOVERY_", "EVIDENCE_", "EXTERNAL_ACCOUNT_" })
            if (code.StartsWith(prefix, StringComparison.Ordinal) && code.Length >= prefix.Length + 32
                && Guid.TryParseExact(code.Substring(prefix.Length, 32), "N", out var id)) return id.ToString("N");
        return null;
    }

    private static string Title(string reason)
    {
        return reason switch
        {
            CertificationEvaluationReasonCodes.ExternalAccountAbsent => "Cuenta externa ausente",
            CertificationEvaluationReasonCodes.MissingRecipientAccount => "Cuenta receptora sin definir",
            CertificationEvaluationReasonCodes.AmbiguousRecipientAccount => "Varias Cuentas receptoras",
            CertificationEvaluationReasonCodes.MissingApplicationConnector => "Conector sin vinculación",
            CertificationEvaluationReasonCodes.UnverifiedExternalIdentity => "Identidad externa no verificada",
            CertificationEvaluationReasonCodes.ExternalAccountNotIdentified => "Cuenta externa no identificada",
            _ when reason.StartsWith("AccountDiscovery", StringComparison.Ordinal) => "Incidencia de descubrimiento de Cuentas",
            _ => "Evidencia del Conector incompleta"
        };
    }
}
