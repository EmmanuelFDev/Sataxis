namespace SATAxis.Application.Certification;

public sealed record CertificationHierarchyBranch(
    string PlatformPath, string PlatformKey, long? TechnicalPlatformId, string TechnicalPlatformCode, string TechnicalPlatformName,
    string ApplicationPath, string ApplicationKey, long? BusinessApplicationId, string ApplicationCode, string ApplicationName);

public sealed record CertificationHierarchyTarget(CertificationHierarchyBranch Branch, bool SharedDiscovery);

public sealed record CertificationHierarchyPlacementNode(
    string Path, string ParentPath, string Type, long? EntityId, string Code, string Name, bool Additional, bool HasChildren);

public static partial class CertificationHierarchyProjection
{
    public static IReadOnlyList<CertificationHierarchyBranch> DescribeBranches(
        IReadOnlyList<CertificationHierarchyTechnicalApplication> scope)
        => GroupEvaluations([], scope).Values.SelectMany(platform => platform.Applications.Values.Select(application =>
            new CertificationHierarchyBranch(platform.Identity, StableKey(platform.Identity), platform.EntityId, platform.Code, platform.Name,
                platform.Identity + "/" + application.Identity, StableKey(platform.Identity + "/" + application.Identity),
                application.EntityId, application.Code, application.Name))).ToArray();

    // Misma selección que el árbol canónico. Un consumidor por ventanas puede
    // diferir la supresión de descubrimientos hasta disponer de sus hechos globales.
    public static IReadOnlyList<CertificationHierarchyTarget> EvaluationTargets(
        CertificationEvaluation evaluation, IReadOnlyList<CertificationHierarchyTechnicalApplication> scope,
        IReadOnlySet<(long? PersonId, long? TechnicalPlatformId, long BusinessApplicationId, Guid ConnectorId)>? accessErrors = null)
    {
        if (!InTechnicalScope([evaluation], scope).Any()) return [];
        var shared = scope.Where(application => IsSharedConnectorAccountForScope(evaluation, application)
                || IsSharedDiscoveryForScope(evaluation, application)
                    && (accessErrors is null || !HasAccessLineForDiscoveryError(evaluation, application, accessErrors)))
            .Select(application => new CertificationHierarchyTarget(DescribeBranch(application.TechnicalPlatformId,
                    application.TechnicalPlatformName, application.BusinessApplicationId, application.ApplicationName),
                IsSharedDiscoveryForScope(evaluation, application))).ToArray();
        if (shared.Length > 0) return shared;
        if (evaluation.AccessKind == CertificationAccessKinds.AccountDiscovery && !evaluation.BusinessApplicationId.HasValue && scope.Count > 0)
            return [];
        return [new(DescribeBranch(evaluation.TechnicalPlatformId, evaluation.TechnicalPlatformName,
            evaluation.BusinessApplicationId, evaluation.ApplicationName), false)];
    }

    private static CertificationHierarchyBranch DescribeBranch(long? platformId, string platformName, long? applicationId, string applicationName)
    {
        platformName = ValueOrFallback(platformName, "Plataforma no identificada");
        applicationName = ValueOrFallback(applicationName, "Aplicación no identificada");
        var platformPath = EntityIdentity("technical-platform", platformId, platformName);
        var applicationPath = platformPath + "/" + EntityIdentity("application", applicationId, applicationName);
        return new(platformPath, StableKey(platformPath), platformId, "", platformName,
            applicationPath, StableKey(applicationPath), applicationId, "", applicationName);
    }

    // Sufijos independientes de la Aplicación. No crear el producto
    // Aplicaciones x Personas en una colección de .NET.
    public static IEnumerable<CertificationHierarchyPlacementNode> DescribePlacementNodes(CertificationPersonContextSnapshot person)
    {
        foreach (var placement in BuildPlacements(person))
        {
            var parent = "";
            foreach (var segment in placement.OrganizationPath)
            {
                var path = parent.Length == 0 ? segment.Identity : parent + "/" + segment.Identity;
                yield return new(path, parent, CertificationHierarchyNodeTypes.OrganizationUnit, segment.EntityId,
                    segment.Code, segment.Name, segment.Additional, true);
                parent = path;
            }
            var position = parent + "/" + placement.Position.Identity;
            yield return new(position, parent, CertificationHierarchyNodeTypes.Position, placement.Position.EntityId,
                placement.Position.Code, placement.Position.Name, placement.Position.Additional, true);
            var role = position + "/" + placement.LaborRole.Identity;
            yield return new(role, position, CertificationHierarchyNodeTypes.LaborRole, placement.LaborRole.EntityId,
                placement.LaborRole.Code, placement.LaborRole.Name, placement.LaborRole.Additional, true);
            yield return new(role + "/person:" + person.PersonId, role, CertificationHierarchyNodeTypes.Person, person.PersonId,
                person.EmployeeNumber, ValueOrFallback(person.PersonName, "Identidad sin nombre"), false, false);
        }
    }

    public static string NodeKey(string path) => StableKey(path);

    public static bool MatchesPersonBranch(CertificationEvaluation evaluation,CertificationHierarchyBranch branch,
        IReadOnlyList<CertificationHierarchyTechnicalApplication> scope)
        => InTechnicalScope([evaluation],scope).Any()
            && (!branch.TechnicalPlatformId.HasValue || evaluation.TechnicalPlatformId==branch.TechnicalPlatformId)
            && (!branch.BusinessApplicationId.HasValue || evaluation.BusinessApplicationId==branch.BusinessApplicationId
                || scope.Any(application=>application.BusinessApplicationId==branch.BusinessApplicationId
                    && (IsSharedConnectorAccountForScope(evaluation,application)||IsSharedDiscoveryForScope(evaluation,application))));

    public static int EvaluationStateRank(CertificationEvaluation evaluation)
    {
        var metrics = CertificationPersonResultSemantics.Consolidate(
            [new CertificationPersonAccessOutcome(evaluation.AccessComparisonResult, evaluation.EvaluationReasonCode, evaluation.AccessKind)]);
        return metrics.Status switch
        {
            CertificationPersonResultStatuses.CoverageIncomplete => 3,
            CertificationPersonResultStatuses.WithFindings => 2,
            CertificationPersonResultStatuses.NoApplicableAccess => 0,
            _ => 1
        };
    }

    public static (string Key, string Outcome) AccessContribution(CertificationEvaluation evaluation, string fallback)
        => (EvaluationKey(evaluation, fallback), EvaluationOutcome(evaluation));

    public static CertificationHierarchyStatistics StatisticsFromCounts(int people, int ok, int deviation, int incomplete,
        int noApplicable, int accesses, int compliant, int findings, int notEvaluable)
        => new(people, ok, deviation, incomplete, Percentage(ok, people), Percentage(deviation, people),
            Percentage(incomplete, people), accesses, accesses - notEvaluable, compliant, findings, notEvaluable,
            noApplicable, Percentage(noApplicable, people));
}
