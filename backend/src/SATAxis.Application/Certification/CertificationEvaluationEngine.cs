namespace SATAxis.Application.Certification;

public sealed class CertificationEvaluationEngine
{
    public const string ResolveExternalAccountAndRecapture = nameof(ResolveExternalAccountAndRecapture);

    public IReadOnlyList<CertificationEvaluation> Evaluate(
        IEnumerable<CertificationAccessFact> facts,
        CertificationScope scope
    )
    {
        return OrderResults(PrepareCandidates(facts, scope)
            .Select(candidate => EvaluateOne(candidate.Fact, candidate.HasUnresolvedTarget)), scope);
    }

    public async Task<IReadOnlyList<CertificationEvaluation>> EvaluateAsync(
        IEnumerable<CertificationAccessFact> facts,
        CertificationScope scope,
        Func<int, int, CancellationToken, Task>? progressCallback = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var candidates = PrepareCandidates(facts, scope);
        var total = candidates.Count(candidate => IsTechnicalAccess(candidate.Fact));
        var processed = 0;
        var evaluations = new List<CertificationEvaluation>(candidates.Count);
        if (progressCallback is not null) await progressCallback(0, total, cancellationToken);
        foreach (var candidate in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            evaluations.Add(EvaluateOne(candidate.Fact, candidate.HasUnresolvedTarget));
            if (IsTechnicalAccess(candidate.Fact))
            {
                processed++;
                if (progressCallback is not null) await progressCallback(processed, total, cancellationToken);
            }
        }
        return OrderResults(evaluations, scope);
    }

    private static bool IsTechnicalAccess(CertificationAccessFact fact)
        => fact.AccessKind is CertificationAccessKinds.TechnicalRole or CertificationAccessKinds.TechnicalPermission;

    private static IReadOnlyList<(CertificationAccessFact Fact, bool HasUnresolvedTarget)> PrepareCandidates(
        IEnumerable<CertificationAccessFact> facts, CertificationScope scope)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(scope);

        var allFacts = facts.ToList();
        var scopedFacts = allFacts.Where(fact => InScope(fact, scope)).ToList();
        var unresolvedExpectedTargets = allFacts
            .Where(IsUnresolvedExpectedRecipient)
            .Select(AccessTargetKey)
            .ToHashSet();

        return scopedFacts
            .GroupBy(fact => fact.CanonicalKey, StringComparer.OrdinalIgnoreCase)
            .Select(Merge)
            .Select(fact => (fact, unresolvedExpectedTargets.Contains(AccessTargetKey(fact))))
            .ToArray();
    }

    private static IReadOnlyList<CertificationEvaluation> OrderResults(
        IEnumerable<CertificationEvaluation> evaluations, CertificationScope scope)
        => evaluations
            .Where(item => item.AccessComparisonResult != CertificationAccessComparisonResults.NotApplicable)
            .Where(item => IncludeResult(item.AccessComparisonResult, scope))
            .OrderByDescending(item => CriticalityWeight(item.Criticality))
            .ThenBy(item => item.BusinessApplicationId)
            .ThenBy(item => item.PersonId)
            .ThenBy(item => item.AccessKind)
            .ThenBy(item => item.AccessCode, StringComparer.OrdinalIgnoreCase)
            .ToList();


    private static CertificationAccessFact Merge(
        IGrouping<string, CertificationAccessFact> group
    )
    {
        var first = group.First();
        return first with
        {
            ExpectedSources = group.SelectMany(x => x.ExpectedSources)
                .DistinctBy(x => $"{x.SourceType}|{x.SourceId}|{x.SourceCode}|{x.ExpectedState}", StringComparer.OrdinalIgnoreCase)
                .ToList(),
            ObservedSources = group.SelectMany(x => x.ObservedSources)
                .DistinctBy(x => $"{x.SourceType}|{x.ConnectorRunId}|{x.ExternalReference}", StringComparer.OrdinalIgnoreCase)
                .ToList(),
            IsOrphan = group.Any(x => x.IsOrphan),
            ObservedIdentityVerified = group.All(x => x.ObservedSources.Count == 0 || x.ObservedIdentityVerified),
            EvidenceAvailable = group.Any(x => x.EvidenceAvailable),
            EvidenceInformation = string.Join(" ", group.Select(x => x.EvidenceInformation).Where(x => x.Length > 0).Distinct()),
            ExternalAccountAbsenceConfirmed = group.All(x => x.ExternalAccountAbsenceConfirmed),
            Criticality = MaxCriticality(group.Select(x => x.Criticality)),
            FulfillmentTarget = group.Select(x => x.FulfillmentTarget).FirstOrDefault(x => x is not null),
            EffectiveCapabilities = group
                .SelectMany(x => x.EffectiveCapabilities ?? Array.Empty<CertificationEffectiveCapabilitySnapshot>())
                .GroupBy(x => x.TechnicalPermissionId)
                .Select(MergeCapability)
                .OrderBy(x => x.Code, StringComparer.OrdinalIgnoreCase)
                .ToArray(),
            TechnicalRoleResolutions = group
                .SelectMany(x => x.TechnicalRoleResolutions ?? Array.Empty<CertificationTechnicalRoleResolutionSnapshot>())
                .DistinctBy(x => $"{x.RootTechnicalRoleId}|{x.TargetKind}|{x.TargetId}|{x.ResolutionFingerprint}", StringComparer.Ordinal)
                .OrderBy(x => x.RootRoleCode, StringComparer.OrdinalIgnoreCase)
                .ToArray()
        };
    }

    private static CertificationEffectiveCapabilitySnapshot MergeCapability(
        IGrouping<long, CertificationEffectiveCapabilitySnapshot> group)
    {
        var first = group.First();
        return first with
        {
            Criticality = MaxCriticality(group.Select(x => x.Criticality)),
            Paths = group.SelectMany(x => x.Paths)
                .DistinctBy(
                    path => string.Join("/", path.Select(step => $"{step.TechnicalRoleId}:{step.RelationKindToNext}")),
                    StringComparer.Ordinal)
                .ToArray()
        };
    }

    private static (long? PersonId, long? BusinessApplicationId, long? TechnicalPlatformId,
        string AccessKind, long? AccessId, string AccessCode) AccessTargetKey(CertificationAccessFact fact)
        => (fact.PersonId, fact.BusinessApplicationId, fact.TechnicalPlatformId,
            fact.AccessKind.Trim().ToUpperInvariant(), fact.AccessId,
            fact.AccessId.HasValue ? string.Empty : fact.AccessCode.Trim().ToUpperInvariant());

    private static CertificationEvaluation EvaluateOne(
        CertificationAccessFact fact,
        bool hasUnresolvedExpectedTarget
    )
    {
        var expected = fact.ExpectedSources.Any(x => !string.Equals(x.ExpectedState, CertificationExpectedStates.Forbidden, StringComparison.OrdinalIgnoreCase));
        var forbidden = fact.ExpectedSources.Any(x => string.Equals(x.ExpectedState, CertificationExpectedStates.Forbidden, StringComparison.OrdinalIgnoreCase));
        var observed = fact.ObservedSources.Count > 0;
        var confirmedAbsent = fact.ExternalAccountAbsenceConfirmed && fact.AccountId.HasValue
            && fact.RecipientResolution?.Status == CertificationRecipientResolutionStatuses.Resolved;
        var conflictingAccountEvidence = confirmedAbsent && observed;
        var observedIdentityUnverified = observed && !fact.IsOrphan && !fact.ObservedIdentityVerified;
        var recipientResolutionIncomplete = fact.RecipientResolution is not null
                                            && !fact.RecipientResolution.Status.Equals(
                                                CertificationRecipientResolutionStatuses.Resolved,
                                                StringComparison.OrdinalIgnoreCase)
                                            && (expected || hasUnresolvedExpectedTarget
                                                || !forbidden && (fact.RecipientResolution.Status.Equals(
                                                    CertificationRecipientResolutionStatuses.Ambiguous,
                                                    StringComparison.OrdinalIgnoreCase)
                                                || fact.RecipientResolution.Status.Equals(
                                                    CertificationRecipientResolutionStatuses.ConfigurationMissing,
                                                    StringComparison.OrdinalIgnoreCase)));

        var result = observedIdentityUnverified || recipientResolutionIncomplete || conflictingAccountEvidence
            ? CertificationAccessComparisonResults.NotEvaluable
            : !observed && fact.ExpectedSources.Count > 0 && !fact.EvidenceAvailable
                && !confirmedAbsent
            ? CertificationAccessComparisonResults.NotEvaluable
            : fact.IsOrphan && observed
            ? CertificationAccessComparisonResults.Orphan
            : !observed && fact.ExpectedSources.Count == 0 && fact.EvidenceInformation.Length > 0
                ? CertificationAccessComparisonResults.NotApplicable
            : forbidden && observed
                ? CertificationAccessComparisonResults.Forbidden
                : forbidden && !observed
                    ? CertificationAccessComparisonResults.NotApplicable
                : expected && observed
                    ? CertificationAccessComparisonResults.Compliant
                    : expected
                        ? CertificationAccessComparisonResults.Missing
                        : observed
                            ? CertificationAccessComparisonResults.Excess
                            : CertificationAccessComparisonResults.Unmapped;

        var recommendation = result switch
        {
            CertificationAccessComparisonResults.Compliant => "Maintain",
            CertificationAccessComparisonResults.Missing when confirmedAbsent => ResolveExternalAccountAndRecapture,
            CertificationAccessComparisonResults.Missing => "GrantOrValidate",
            CertificationAccessComparisonResults.Excess => "RevokeOrJustify",
            CertificationAccessComparisonResults.Forbidden => "Revoke",
            CertificationAccessComparisonResults.Orphan => "DisableAccount",
            CertificationAccessComparisonResults.NotEvaluable when observedIdentityUnverified => "ResolveExternalIdentity",
            CertificationAccessComparisonResults.NotEvaluable when recipientResolutionIncomplete => "ResolveRecipientAccount",
            CertificationAccessComparisonResults.NotEvaluable when fact.EvaluationReasonCode == CertificationEvaluationReasonCodes.ExternalAccountNotIdentified => "ResolveExternalIdentity",
            CertificationAccessComparisonResults.NotEvaluable => "WaitForEvidence",
            _ => "Investigate"
        };

        var evaluationReasonCode = result == CertificationAccessComparisonResults.NotEvaluable
            ? conflictingAccountEvidence
                ? CertificationEvaluationReasonCodes.ConflictingAccountEvidence
                : observedIdentityUnverified
                ? CertificationEvaluationReasonCodes.UnverifiedExternalIdentity
                : !string.IsNullOrWhiteSpace(fact.EvaluationReasonCode)
                ? fact.EvaluationReasonCode
                : CertificationEvaluationReasonCodes.MissingSourceEvidence
            : result == CertificationAccessComparisonResults.Missing
                ? confirmedAbsent
                    ? CertificationEvaluationReasonCodes.ExternalAccountAbsent
                    : CertificationEvaluationReasonCodes.PermissionNotObserved
                : string.Empty;
        var evaluationExplanation = conflictingAccountEvidence
            ? "La captura contiene accesos observados y una ausencia confirmada para la misma Cuenta. Revisar la identidad y repetir la captura antes de evaluar."
            : BuildEvaluationExplanation(fact, result, evaluationReasonCode);
        if (fact.EvidenceInformation.Length > 0) evaluationExplanation += " " + fact.EvidenceInformation;
        return new CertificationEvaluation(
            fact.CanonicalKey,
            fact.PersonId,
            fact.AccountId,
            fact.TechnicalPlatformId,
            fact.BusinessApplicationId,
            fact.AccessKind,
            fact.AccessId,
            fact.AccessCode,
            fact.AccessDisplayName,
            result,
            expected,
            observed,
            fact.Criticality,
            recommendation,
            evaluationExplanation,
            fact.ExpectedSources,
            fact.ObservedSources,
            !conflictingAccountEvidence && (fact.EvidenceAvailable || confirmedAbsent),
            FulfillmentTarget: fact.FulfillmentTarget,
            EffectiveCapabilities: fact.EffectiveCapabilities,
            TechnicalRoleResolutions: fact.TechnicalRoleResolutions,
            EvaluationReasonCode: evaluationReasonCode,
            RecipientResolution: fact.RecipientResolution);
    }

    private static string BuildEvaluationExplanation(
        CertificationAccessFact fact,
        string result,
        string evaluationReasonCode
    )
    {
        var access = CertificationAccessLabel.Format(fact.AccessDisplayName,
            fact.AccessKind == CertificationAccessKinds.PlatformAccount ? null : fact.AccessCode);
        var expectedReasons = fact.ExpectedSources.Count == 0
            ? "sin asignación esperada registrada"
            : string.Join("; ", fact.ExpectedSources.Select(x => $"{SourceTypeLabel(x.SourceType)}: {x.SourceName} ({x.Reason})"));
        var observedReasons = fact.ObservedSources.Count == 0
            ? "sin evidencia en plataforma"
            : string.Join("; ", fact.ObservedSources.Select(x => $"{SourceTypeLabel(x.SourceType)}: {x.SourceName}"
                + (string.IsNullOrWhiteSpace(x.ExternalReference) ? string.Empty : $" (referencia externa: {x.ExternalReference})")));

        return result switch
        {
            CertificationAccessComparisonResults.Compliant => $"El acceso {access} coincide con lo esperado. Requerido por {expectedReasons}; encontrado mediante {observedReasons}.",
            CertificationAccessComparisonResults.Missing when evaluationReasonCode == CertificationEvaluationReasonCodes.ExternalAccountAbsent =>
                $"Cuenta externa ausente. El acceso {access} está requerido por {expectedReasons}, pero la captura confirmó que la Cuenta receptora exacta no existe. Primero debe resolverse la Cuenta y realizarse una nueva consulta; no corresponde otorgar permisos a una Cuenta inexistente.",
            CertificationAccessComparisonResults.Missing => $"El acceso {access} está requerido por {expectedReasons}, pero no se encontró en la evidencia de la plataforma.",
            CertificationAccessComparisonResults.Excess => $"El acceso {access} se encontró en la plataforma mediante {observedReasons}, pero no está autorizado por las asignaciones ni las excepciones vigentes.",
            CertificationAccessComparisonResults.Forbidden => $"El acceso {access} se encontró en la plataforma mediante {observedReasons} y una política lo marca como prohibido: {expectedReasons}.",
            CertificationAccessComparisonResults.Orphan => $"La cuenta no tiene una identidad activa asociada y conserva el acceso {access}, encontrado mediante {observedReasons}.",
            CertificationAccessComparisonResults.NotEvaluable
                when evaluationReasonCode == CertificationEvaluationReasonCodes.UnverifiedExternalIdentity =>
                $"El acceso {access} se encontró en la plataforma mediante {observedReasons}, pero no pudo vincularse a una identidad externa verificada para esta Cuenta y Conector.",
            CertificationAccessComparisonResults.NotEvaluable
                when evaluationReasonCode == CertificationEvaluationReasonCodes.ExternalAccountNotIdentified =>
                $"El acceso {access} está definido por {expectedReasons}, pero no pudo evaluarse. {fact.EvidenceFailureExplanation}",
            CertificationAccessComparisonResults.NotEvaluable
                when evaluationReasonCode == CertificationEvaluationReasonCodes.MissingRecipientAccount =>
                $"El acceso {access} está definido por {expectedReasons}, pero no pudo evaluarse porque la Identidad no tiene una Cuenta receptora activa para la Aplicación {fact.RecipientResolution?.BusinessApplicationName ?? "seleccionada"} y el Conector {fact.RecipientResolution?.ConnectorName ?? "seleccionado"}. Debe definirse la Cuenta que recibe este acceso en esa Aplicación y Conector.",
            CertificationAccessComparisonResults.NotEvaluable
                when evaluationReasonCode == CertificationEvaluationReasonCodes.AmbiguousRecipientAccount =>
                $"El acceso {access} está definido por {expectedReasons}, pero no pudo evaluarse porque existen {fact.RecipientResolution?.CandidateCount ?? 0} Cuentas receptoras para la Aplicación {fact.RecipientResolution?.BusinessApplicationName ?? "seleccionada"} y el Conector {fact.RecipientResolution?.ConnectorName ?? "seleccionado"}. Debe seleccionarse una única Cuenta receptora.",
            CertificationAccessComparisonResults.NotEvaluable
                when evaluationReasonCode == CertificationEvaluationReasonCodes.MissingApplicationConnector =>
                $"El acceso {access} está definido por {expectedReasons}, pero no pudo evaluarse porque no existe una vinculación activa entre la Aplicación {fact.RecipientResolution?.BusinessApplicationName ?? "seleccionada"} y el Conector {fact.RecipientResolution?.ConnectorName ?? "seleccionado"}.",
            CertificationAccessComparisonResults.NotEvaluable => string.IsNullOrWhiteSpace(fact.EvidenceFailureExplanation)
                ? $"El acceso {access} está definido por {expectedReasons}, pero no pudo evaluarse porque la fuente requerida no aportó evidencia disponible en esta ejecución."
                : $"El acceso {access} está definido por {expectedReasons}, pero no pudo evaluarse. {fact.EvidenceFailureExplanation}",
            _ => $"No fue posible comparar el acceso {access}. Política: {expectedReasons}. Evidencia: {observedReasons}."
        };
    }

    private static string SourceTypeLabel(
        string sourceType
    )
    {
        return sourceType switch
        {
            "FormalPositionRole" => "posición y rol laboral",
            "FormalContextualRole" => "rol laboral contextual",
            "FormalAdditionalRole" => "rol laboral adicional",
            "PersonAgileRoleAssignment" => "asignación de Rol Agile",
            "AuthorizedException" => "excepción autorizada",
            "ObservedRoleAssignment" => "asignación de rol observada",
            "ObservedPermissionAssignment" => "asignación de permiso observada",
            "DirectAssignment" => "asignación directa",
            "PlatformConnector" => "conector de plataforma",
            "PlatformAccount" => "cuenta de plataforma",
            "LaborRole" => "rol laboral",
            "AgileRole" => "rol Agile",
            "Position" => "posición laboral",
            "TechnicalRole" => "rol técnico",
            "TechnicalPermission" => "permiso técnico",
            "SecurityMatrix" => "matriz de seguridad",
            _ => "origen registrado"
        };
    }

    private static bool InScope(
        CertificationAccessFact fact,
        CertificationScope scope
    )
    {
        if (scope.AccessKinds.Count > 0 && !scope.AccessKinds.Contains(fact.AccessKind))
        {
            return false;
        }
        // Una Cuenta sin titular incluida explícitamente en el alcance conserva
        // su evaluación huérfana aunque también haya Personas congeladas.
        var scopedOrphan = scope.IncludeOrphans && fact.IsOrphan && !fact.PersonId.HasValue
            && fact.AccountId.HasValue && scope.AccountIds.Contains(fact.AccountId.Value);
        if (!Matches(scope.PersonIds, fact.PersonId) && !scopedOrphan)
        {
            return false;
        }
        if (!Matches(scope.AccountIds, fact.AccountId)
            && !IsUnresolvedExpectedRecipient(fact))
        {
            return false;
        }
        if (!Matches(scope.OrganizationUnitIds, fact.OrganizationUnitId))
        {
            return false;
        }
        if (!Matches(scope.PositionIds, fact.PositionId))
        {
            return false;
        }
        if (!Matches(scope.LaborRoleIds, fact.LaborRoleId))
        {
            return false;
        }
        if (!Matches(scope.TechnicalPlatformIds, fact.TechnicalPlatformId))
        {
            return false;
        }
        if (!Matches(scope.BusinessApplicationIds, fact.BusinessApplicationId))
        {
            return false;
        }
        if (scope.Criticalities.Count > 0 && !scope.Criticalities.Contains(fact.Criticality))
        {
            return false;
        }
        if (fact.AccessKind.Equals(CertificationAccessKinds.TechnicalRole, StringComparison.OrdinalIgnoreCase) && !Matches(scope.RoleIds, fact.AccessId))
        {
            return false;
        }
        if (fact.AccessKind.Equals(CertificationAccessKinds.TechnicalPermission, StringComparison.OrdinalIgnoreCase) && !Matches(scope.PermissionIds, fact.AccessId))
        {
            return false;
        }
        return true;
    }

    private static bool IsUnresolvedExpectedRecipient(
        CertificationAccessFact fact
    )
    {
        return fact.AccountId is null
               && fact.ExpectedSources.Count > 0
               && fact.RecipientResolution is not null
               && !string.Equals(
                   fact.RecipientResolution.Status,
                   CertificationRecipientResolutionStatuses.Resolved,
                   StringComparison.OrdinalIgnoreCase);
    }

    private static bool Matches(
        IReadOnlySet<long> filter,
        long? value
    )
    {
        return filter.Count == 0 || (value.HasValue && filter.Contains(value.Value));
    }

    private static bool IncludeResult(
        string result,
        CertificationScope scope
    )
    {
        return result switch
        {
            CertificationAccessComparisonResults.Compliant => scope.IncludeCompliant,
            CertificationAccessComparisonResults.Missing => scope.IncludeMissing,
            CertificationAccessComparisonResults.Excess or CertificationAccessComparisonResults.Forbidden => scope.IncludeExcess,
            CertificationAccessComparisonResults.Orphan => scope.IncludeOrphans,
            _ => true
        };
    }

    private static string MaxCriticality(
        IEnumerable<string> criticalities
    )
    {
        return criticalities.OrderByDescending(CriticalityWeight).FirstOrDefault() ?? "Medium";
    }

    private static int CriticalityWeight(
        string? value
    )
    {
        return value?.Trim().ToLowerInvariant() switch
        {
            "critical" or "crítica" or "critico" or "crítico" => 400,
            "high" or "alta" or "alto" => 300,
            "medium" or "media" or "medio" => 200,
            "low" or "baja" or "bajo" => 100,
            _ => 150
        };
    }
}
