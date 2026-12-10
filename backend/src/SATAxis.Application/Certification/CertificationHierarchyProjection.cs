using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using SATAxis.Application.Common;

namespace SATAxis.Application.Certification;

public static partial class CertificationHierarchyProjection
{
    private const string CompliantOutcome = "compliant";
    private const string FindingOutcome = "finding";
    private const string NotEvaluableOutcome = "notEvaluable";
    private const string NeutralOutcome = "neutral";
    private static readonly StringComparer SpanishComparer = StringComparer.Create(
        CultureInfo.GetCultureInfo("es-AR"),
        ignoreCase: true);

    public static CertificationHierarchyNodePage BuildNodePage(
        Guid runId,
        CertificationHierarchyQuery query,
        IReadOnlyList<CertificationEvaluation> evaluations,
        IReadOnlyList<CertificationPersonResult> personResults,
        IReadOnlyList<CertificationHierarchyTechnicalApplication> technicalScopeApplications,
        IReadOnlyList<CertificationEvidenceSourceView> evidenceSources
    )
    {
        var roots = BuildHierarchy(evaluations, personResults, technicalScopeApplications, evidenceSources);
        IReadOnlyList<ProjectionNode>? requestedNodes;
        var parentKey = query.ParentKey?.Trim() ?? string.Empty;
        if (parentKey.Length == 0)
        {
            requestedNodes = roots;
        }
        else
        {
            requestedNodes = FindNode(roots, parentKey)?.Children;
        }

        var pageSize = Math.Clamp(query.PageSize, 1, 100);
        if (requestedNodes is null)
        {
            return new CertificationHierarchyNodePage(
                runId,
                parentKey,
                1,
                pageSize,
                0,
                false,
                Array.Empty<CertificationHierarchyNodeView>());
        }

        var totalPages = Math.Max(1, (int)Math.Ceiling(requestedNodes.Count / (double)pageSize));
        var page = Math.Min(Math.Max(1, query.Page), totalPages);
        return new CertificationHierarchyNodePage(
            runId,
            parentKey,
            page,
            pageSize,
            requestedNodes.Count,
            true,
            requestedNodes
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(ToView)
                .ToList());
    }

    public static IReadOnlyList<CertificationHierarchyPdfRow> BuildPdfRows(
        IReadOnlyList<CertificationEvaluation> evaluations,
        IReadOnlyList<CertificationPersonResult> people,
        IReadOnlyList<CertificationHierarchyTechnicalApplication> applications,
        IReadOnlyList<CertificationEvidenceSourceView> sources)
    {
        var rows = new List<CertificationHierarchyPdfRow>();
        void Append(ProjectionNode node, int depth, string parentPath)
        {
            var path = parentPath.Length == 0 ? node.Name : $"{parentPath} > {node.Name}";
            rows.Add(new CertificationHierarchyPdfRow(depth, path, ToView(node)));
            foreach (var child in node.Children) Append(child, depth + 1, path);
        }
        foreach (var root in BuildHierarchy(evaluations, people, applications, sources)) Append(root, 0, string.Empty);
        return rows;
    }

    public static CertificationHierarchyOrphanAccountPage BuildOrphanAccountPage(
        Guid runId,
        int requestedPage,
        int requestedPageSize,
        IReadOnlyList<CertificationEvaluation> evaluations,
        IReadOnlyList<CertificationHierarchyTechnicalApplication> technicalScopeApplications,
        string? sortBy = null,
        string? sortDir = null
    )
    {
        var groups = new Dictionary<string, OrphanGroup>(StringComparer.OrdinalIgnoreCase);
        foreach (var contribution in OrphanAccountContributions(evaluations, technicalScopeApplications))
        {
            if (!groups.TryGetValue(contribution.GroupIdentity, out var group))
            {
                group = new OrphanGroup(
                    contribution.Key,
                    contribution.TechnicalPlatformName,
                    contribution.ApplicationName,
                    contribution.AccountName);
                groups.Add(contribution.GroupIdentity, group);
            }
            group.Outcomes[contribution.OutcomeIdentity] = contribution.Outcome;
        }

        var rows = groups.Values
            .Select(group =>
            {
                var outcomes = group.Outcomes.Values.ToList();
                return new CertificationHierarchyOrphanAccountView(
                    group.Key,
                    group.TechnicalPlatformName,
                    group.ApplicationName,
                    group.AccountName,
                    StateFor(outcomes),
                    outcomes.Count,
                    outcomes.Count(outcome => outcome == FindingOutcome),
                    outcomes.Count(outcome => outcome == NotEvaluableOutcome));
            })
            .OrderBy(row => row.TechnicalPlatformName, SpanishComparer)
            .ThenBy(row => row.ApplicationName, SpanishComparer)
            .ThenBy(row => row.AccountName, SpanishComparer)
            .ThenBy(row => row.Key, StringComparer.Ordinal)
            .ToList();
        Func<CertificationHierarchyOrphanAccountView, string>? value = sortBy?.ToLowerInvariant() switch
        {
            "platform" => row => row.TechnicalPlatformName == "Plataforma no identificada" ? "" : row.TechnicalPlatformName,
            "application" => row => row.ApplicationName == "Aplicación no identificada" ? "" : row.ApplicationName,
            "account" => row => row.AccountName == "Cuenta no identificada" ? "" : row.AccountName,
            "state" => row => row.State == CertificationHierarchyPersonStates.Deviation ? "Con desvíos"
                : row.State == CertificationHierarchyPersonStates.CoverageIncomplete ? "Error" : "Sin desvíos",
            _ => null
        };
        if (value is not null)
        {
            var present = rows.OrderBy(row => string.IsNullOrWhiteSpace(value(row)));
            var textComparer = Comparer<string>.Create((a, b) => CultureInfo.GetCultureInfo("es-AR").CompareInfo
                .Compare(a, b, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace));
            rows = (string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase)
                    ? present.ThenByDescending(value, textComparer) : present.ThenBy(value, textComparer))
                .ThenBy(row => row.Key, StringComparer.Ordinal).ToList();
        }
        var pageSize = Math.Clamp(requestedPageSize, 1, 100);
        var totalPages = Math.Max(1, (int)Math.Ceiling(rows.Count / (double)pageSize));
        var page = Math.Min(Math.Max(1, requestedPage), totalPages);
        return new CertificationHierarchyOrphanAccountPage(
            runId,
            page,
            pageSize,
            rows.Count,
            rows.Skip((page - 1) * pageSize).Take(pageSize).ToList());
    }

    public static CertificationHierarchyPersonAccessDetail? BuildPersonAccessDetail(
        Guid runId,
        string nodeKey,
        Guid personPublicId,
        IReadOnlyList<CertificationEvaluation> evaluations,
        IReadOnlyList<CertificationPersonResult> personResults,
        IReadOnlyList<CertificationHierarchyTechnicalApplication> technicalScopeApplications,
        IReadOnlyList<CertificationEvidenceSourceView> evidenceSources,
        IReadOnlyList<CertificationAccessDeviationView>? accessDeviations = null
    )
    {
        var normalizedNodeKey = nodeKey?.Trim() ?? string.Empty;
        if (normalizedNodeKey.Length == 0 || personPublicId == Guid.Empty)
        {
            return null;
        }
        var roots = BuildHierarchy(evaluations, personResults, technicalScopeApplications, evidenceSources);
        var match = FindNodeWithBranch(roots, normalizedNodeKey);
        var personNode = match?.Node.Person;
        if (match is null
            || match.Node.Type != CertificationHierarchyNodeTypes.Person
            || personNode is null
            || personNode.Id != personPublicId)
        {
            return null;
        }
        var personResult = personResults.FirstOrDefault(result => result.Person.PersonPublicId == personPublicId);
        if (personResult is null)
        {
            return null;
        }

        var personEvaluations = evaluations.Where(evaluation =>
            evaluation.PersonId == personResult.Person.PersonId).ToArray();
        var branchEvaluations = InTechnicalScope(personEvaluations, technicalScopeApplications)
            .Where(evaluation => !match.TechnicalPlatformId.HasValue
                || evaluation.TechnicalPlatformId == match.TechnicalPlatformId)
            .Where(evaluation => !match.BusinessApplicationId.HasValue
                || evaluation.BusinessApplicationId == match.BusinessApplicationId
                || technicalScopeApplications.Any(scope => scope.BusinessApplicationId == match.BusinessApplicationId
                    && (IsSharedConnectorAccountForScope(evaluation, scope)
                        || IsSharedDiscoveryForScope(evaluation, scope))))
            .OrderBy(evaluation => ComparisonRank(evaluation.AccessComparisonResult))
            .ThenBy(evaluation => evaluation.AccessDisplayName, SpanishComparer)
            .ThenBy(evaluation => evaluation.AccountName, SpanishComparer)
            .ToList();
        var metrics = branchEvaluations.Count > 0
            ? CertificationPersonResultSemantics.Consolidate(branchEvaluations.Select(evaluation =>
                new CertificationPersonAccessOutcome(
                    evaluation.AccessComparisonResult,
                    evaluation.EvaluationReasonCode, evaluation.AccessKind)))
            : personNode.State == CertificationHierarchyPersonStates.CoverageIncomplete
                ? CertificationPersonResultSemantics.Consolidate(
                    new[]
                    {
                        new CertificationPersonAccessOutcome(
                            CertificationAccessComparisonResults.NotEvaluable,
                            CertificationEvaluationReasonCodes.MissingSourceEvidence,
                            CertificationAccessKinds.EvidenceCoverage)
                    })
                : CertificationPersonResultSemantics.Consolidate(Array.Empty<string>());
        var accesses = branchEvaluations.Where(evaluation => CertificationPersonIncidentProjector.IsAccess(evaluation.AccessKind))
            .Select(evaluation => new CertificationHierarchyAccessView(
            StableKey($"access|{runId:D}|{normalizedNodeKey}|{evaluation.CanonicalKey}"),
            evaluation.AccountName,
            evaluation.AccessKind,
            evaluation.AccessCode,
            evaluation.AccessDisplayName,
            evaluation.AccessComparisonResult,
            evaluation.Expected,
            evaluation.Observed,
            evaluation.Criticality,
            evaluation.Recommendation,
            match.BusinessApplicationId.HasValue
                ? ExplainWithDiscovery(evaluation, technicalScopeApplications, personEvaluations)
                : evaluation.EvaluationExplanation,
            evaluation.EvidenceAvailable,
            evaluation.CertificationItemId,
            evaluation.FulfillmentTarget,
            evaluation.EffectiveCapabilities,
            evaluation.TechnicalRoleResolutions,
            evaluation.EvaluationReasonCode,
            evaluation.RecipientResolution,
            evaluation.ConnectorName, CertificationPersonIncidentProjector.IncidentId(evaluation, branchEvaluations))).ToList();
        var findingItemIds = branchEvaluations
            .Where(evaluation => CertificationPersonResultSemantics.IsFinding(evaluation.AccessComparisonResult))
            .Where(evaluation => evaluation.CertificationItemId.HasValue)
            .Select(evaluation => evaluation.CertificationItemId!.Value).ToHashSet();
        return new CertificationHierarchyPersonAccessDetail(
            runId,
            normalizedNodeKey,
            personPublicId,
            personResult.Person.PersonName,
            personResult.Person.EmployeeNumber,
            match.TechnicalPlatformName,
            match.ApplicationName,
            metrics,
            accesses,
            Incidents: CertificationPersonIncidentProjector.Project(branchEvaluations, technicalScopeApplications),
            TechnicalPlatformId: match.TechnicalPlatformId,
            BusinessApplicationId: match.BusinessApplicationId)
        {
            Evaluations = branchEvaluations,
            // La pertenencia viene del ítem histórico y de la rama, no del titular actual de la Cuenta.
            AccessDeviations = (accessDeviations ?? [])
                .Where(deviation => findingItemIds.Contains(deviation.ItemId)).ToArray()
        };
    }

    public static CertificationHierarchyPersonSearchPage SearchPersonRoutes(
        Guid runId,
        string query,
        int requestedPage,
        int requestedPageSize,
        IReadOnlyList<CertificationEvaluation> evaluations,
        IReadOnlyList<CertificationPersonResult> personResults,
        IReadOnlyList<CertificationHierarchyTechnicalApplication> technicalScopeApplications,
        IReadOnlyList<CertificationEvidenceSourceView> evidenceSources
    )
    {
        var searchQuery = query?.Trim() ?? string.Empty;
        var pageSize = Math.Clamp(requestedPageSize, 1, 50);
        if (searchQuery.Length == 0)
        {
            return new CertificationHierarchyPersonSearchPage(
                runId,
                searchQuery,
                1,
                pageSize,
                0,
                Array.Empty<CertificationHierarchyPersonRouteView>());
        }

        var routes = new List<CertificationHierarchyPersonRouteView>();
        CollectPersonRoutes(
            BuildHierarchy(evaluations, personResults, technicalScopeApplications, evidenceSources),
            new List<ProjectionNode>(),
            searchQuery,
            routes);
        var orderedRoutes = routes
            .OrderBy(route => route.PersonName, SpanishComparer)
            .ThenBy(route => route.EmployeeNumber, SpanishComparer)
            .ThenBy(route => string.Join(" > ", route.Path.Select(node => node.Name)), SpanishComparer)
            .ToList();
        var totalPages = Math.Max(1, (int)Math.Ceiling(orderedRoutes.Count / (double)pageSize));
        var page = Math.Min(Math.Max(1, requestedPage), totalPages);
        return new CertificationHierarchyPersonSearchPage(
            runId,
            searchQuery,
            page,
            pageSize,
            orderedRoutes.Count,
            orderedRoutes
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToList());
    }

    private static IReadOnlyList<ProjectionNode> BuildHierarchy(
        IReadOnlyList<CertificationEvaluation> evaluations,
        IReadOnlyList<CertificationPersonResult> personResults,
        IReadOnlyList<CertificationHierarchyTechnicalApplication> technicalScopeApplications,
        IReadOnlyList<CertificationEvidenceSourceView> evidenceSources
    )
    {
        var peopleById = personResults
            .GroupBy(result => result.Person.PersonId)
            .ToDictionary(group => group.Key, group => group.First().Person);
        var platforms = GroupEvaluations(evaluations, technicalScopeApplications);
        foreach (var application in platforms.Values.SelectMany(platform => platform.Applications.Values))
        {
            foreach (var personId in peopleById.Keys)
            {
                application.People.TryAdd(personId, new PersonEvaluationGroup(personId));
            }
        }

        var rootNodes = new Dictionary<string, MutableNode>(StringComparer.OrdinalIgnoreCase);
        foreach (var platform in platforms.Values)
        {
            var platformNode = GetOrAddNode(
                rootNodes,
                string.Empty,
                platform.Identity,
                CertificationHierarchyNodeTypes.TechnicalPlatform,
                platform.EntityId,
                platform.Code,
                platform.Name);
            foreach (var application in platform.Applications.Values)
            {
                var applicationNode = GetOrAddNode(
                    platformNode.Children,
                    platformNode.Path,
                    application.Identity,
                    CertificationHierarchyNodeTypes.Application,
                    application.EntityId,
                    application.Code,
                    application.Name);
                foreach (var personGroup in application.People.Values)
                {
                    if (!peopleById.TryGetValue(personGroup.PersonId, out var person))
                    {
                        continue;
                    }
                    var metrics = CertificationPersonResultSemantics.Consolidate(personGroup.Evaluations.Select(entry =>
                        new CertificationPersonAccessOutcome(entry.Evaluation.AccessComparisonResult,
                            entry.Evaluation.EvaluationReasonCode, entry.Evaluation.AccessKind)));
                    var state = metrics.Status switch
                    {
                        CertificationPersonResultStatuses.CoverageIncomplete => CertificationHierarchyPersonStates.CoverageIncomplete,
                        CertificationPersonResultStatuses.WithFindings => CertificationHierarchyPersonStates.Deviation,
                        CertificationPersonResultStatuses.NoApplicableAccess => CertificationHierarchyPersonStates.NoApplicableAccess,
                        _ => CertificationHierarchyPersonStates.Ok
                    };
                    var personKey = $"person:{personGroup.PersonId}";
                    Observe(platformNode, personKey, state, personGroup.Evaluations);
                    Observe(applicationNode, personKey, state, personGroup.Evaluations);
                    var accounts = personGroup.Evaluations
                        .Select(entry => entry.Evaluation.AccountName?.Trim() ?? string.Empty)
                        .Where(value => value.Length > 0)
                        .Distinct(SpanishComparer)
                        .OrderBy(value => value, SpanishComparer)
                        .ToList();

                    foreach (var placement in BuildPlacements(person))
                    {
                        var parent = applicationNode;
                        foreach (var segment in placement.OrganizationPath)
                        {
                            parent = GetOrAddNode(
                                parent.Children,
                                parent.Path,
                                segment.Identity,
                                CertificationHierarchyNodeTypes.OrganizationUnit,
                                segment.EntityId,
                                segment.Code,
                                segment.Name,
                                segment.Additional);
                            Observe(parent, personKey, state, personGroup.Evaluations);
                        }

                        var positionNode = GetOrAddNode(
                            parent.Children,
                            parent.Path,
                            placement.Position.Identity,
                            CertificationHierarchyNodeTypes.Position,
                            placement.Position.EntityId,
                            placement.Position.Code,
                            placement.Position.Name,
                            placement.Position.Additional);
                        Observe(positionNode, personKey, state, personGroup.Evaluations);
                        var roleNode = GetOrAddNode(
                            positionNode.Children,
                            positionNode.Path,
                            placement.LaborRole.Identity,
                            CertificationHierarchyNodeTypes.LaborRole,
                            placement.LaborRole.EntityId,
                            placement.LaborRole.Code,
                            placement.LaborRole.Name,
                            placement.LaborRole.Additional);
                        Observe(roleNode, personKey, state, personGroup.Evaluations);
                        var personNode = GetOrAddNode(
                            roleNode.Children,
                            roleNode.Path,
                            personKey,
                            CertificationHierarchyNodeTypes.Person,
                            person.PersonId,
                            person.EmployeeNumber,
                            ValueOrFallback(person.PersonName, "Identidad sin nombre"),
                            person: new CertificationHierarchyPersonView(
                                person.PersonPublicId,
                                person.EmployeeNumber,
                                accounts,
                                state));
                        Observe(personNode, personKey, state, personGroup.Evaluations);
                    }
                }
            }
        }

        return rootNodes.Values
            .Select(FinalizeNode)
            .OrderBy(node => node.IsAdditionalLaborRoleGroup)
            .ThenBy(node => node.Name, SpanishComparer)
            .ToList();
    }

    private static Dictionary<string, PlatformGroup> GroupEvaluations(
        IReadOnlyList<CertificationEvaluation> evaluations,
        IReadOnlyList<CertificationHierarchyTechnicalApplication> technicalScopeApplications
    )
    {
        var platforms = new Dictionary<string, PlatformGroup>(StringComparer.OrdinalIgnoreCase);
        foreach (var scopeApplication in technicalScopeApplications)
        {
            var platformName = ValueOrFallback(scopeApplication.TechnicalPlatformName, "Plataforma no identificada");
            var platformIdentity = EntityIdentity("technical-platform", scopeApplication.TechnicalPlatformId, platformName);
            if (!platforms.TryGetValue(platformIdentity, out var platform))
            {
                platform = new PlatformGroup(
                    platformIdentity,
                    scopeApplication.TechnicalPlatformId,
                    scopeApplication.TechnicalPlatformCode ?? string.Empty,
                    platformName);
                platforms.Add(platformIdentity, platform);
            }

            var applicationName = ValueOrFallback(scopeApplication.ApplicationName, "Aplicación no identificada");
            var applicationIdentity = EntityIdentity("application", scopeApplication.BusinessApplicationId, applicationName);
            if (!platform.Applications.TryGetValue(applicationIdentity, out var application))
            {
                application = new ApplicationGroup(
                    applicationIdentity,
                    scopeApplication.BusinessApplicationId,
                    scopeApplication.ApplicationCode ?? string.Empty,
                    applicationName);
                platform.Applications.Add(applicationIdentity, application);
            }
            foreach (var connectorId in scopeApplication.ConnectorIds ?? Array.Empty<Guid>())
            {
                application.ConnectorIds.Add(connectorId);
            }
        }

        var scopedEvaluations = InTechnicalScope(evaluations, technicalScopeApplications).ToList();
        var accessErrorScopes = AccessErrorScopes(scopedEvaluations);
        for (var index = 0; index < scopedEvaluations.Count; index++)
        {
            var evaluation = scopedEvaluations[index];
            foreach (var contribution in EvaluationTargets(evaluation, technicalScopeApplications, accessErrorScopes))
            {
                var target = contribution.Branch;
                var platformName = ValueOrFallback(target.TechnicalPlatformName, "Plataforma no identificada");
                var platformIdentity = EntityIdentity("technical-platform", target.TechnicalPlatformId, platformName);
                if (!platforms.TryGetValue(platformIdentity, out var platform))
                {
                    platform = new PlatformGroup(platformIdentity, target.TechnicalPlatformId, string.Empty, platformName);
                    platforms.Add(platformIdentity, platform);
                }

                var applicationName = ValueOrFallback(target.ApplicationName, "Aplicación no identificada");
                var applicationIdentity = EntityIdentity("application", target.BusinessApplicationId, applicationName);
                if (!platform.Applications.TryGetValue(applicationIdentity, out var application))
                {
                    application = new ApplicationGroup(applicationIdentity, target.BusinessApplicationId, string.Empty, applicationName);
                    platform.Applications.Add(applicationIdentity, application);
                }

                if (!evaluation.PersonId.HasValue) continue;
                if (!application.People.TryGetValue(evaluation.PersonId.Value, out var person))
                {
                    person = new PersonEvaluationGroup(evaluation.PersonId.Value);
                    application.People.Add(evaluation.PersonId.Value, person);
                }
                person.Evaluations.Add(new EvaluationEntry(
                    EvaluationKey(evaluation, $"{person.PersonId}|{applicationIdentity}|{index}"),
                    evaluation,
                    EvaluationOutcome(evaluation)));
            }
        }
        return platforms;
    }

    private static IEnumerable<CertificationEvaluation> InTechnicalScope(
        IReadOnlyList<CertificationEvaluation> evaluations,
        IReadOnlyList<CertificationHierarchyTechnicalApplication> technicalScopeApplications
    )
    {
        if (technicalScopeApplications.Count == 0)
        {
            return evaluations;
        }
        return evaluations.Where(evaluation => technicalScopeApplications.Any(scope =>
            (scope.BusinessApplicationId == evaluation.BusinessApplicationId
                || IsSharedDiscoveryForScope(evaluation, scope)
                || IsSharedConnectorAccountForScope(evaluation, scope))
            && (!scope.TechnicalPlatformId.HasValue
                || scope.TechnicalPlatformId == evaluation.TechnicalPlatformId)));
    }

    private static bool IsSharedDiscoveryForScope(CertificationEvaluation evaluation,
        CertificationHierarchyTechnicalApplication scope)
    {
        if (evaluation.AccessKind != CertificationAccessKinds.AccountDiscovery
            || evaluation.BusinessApplicationId.HasValue
            || !evaluation.AccessCode.StartsWith("DISCOVERY_", StringComparison.Ordinal)) return false;
        return Guid.TryParseExact(evaluation.AccessCode.AsSpan("DISCOVERY_".Length), "N", out var connectorId)
            && scope.ConnectorIds?.Contains(connectorId) == true
            && (!scope.TechnicalPlatformId.HasValue
                || scope.TechnicalPlatformId == evaluation.TechnicalPlatformId);
    }

    private static bool IsSharedConnectorAccountForScope(CertificationEvaluation evaluation,
        CertificationHierarchyTechnicalApplication scope)
    {
        const string prefix = "EXTERNAL_ACCOUNT_";
        if (evaluation.AccessKind != CertificationAccessKinds.PlatformAccount
            || evaluation.BusinessApplicationId.HasValue
            || !evaluation.AccessCode.StartsWith(prefix, StringComparison.Ordinal)
            || evaluation.AccessCode.Length < prefix.Length + 33
            || evaluation.AccessCode[prefix.Length + 32] != '_'
            || !Guid.TryParseExact(evaluation.AccessCode.AsSpan(prefix.Length, 32), "N", out var connectorId)) return false;
        return scope.ConnectorIds?.Contains(connectorId) == true
            && (!scope.TechnicalPlatformId.HasValue
                || scope.TechnicalPlatformId == evaluation.TechnicalPlatformId);
    }

    private static bool HasAccessLineForDiscoveryError(CertificationEvaluation discovery,
        CertificationHierarchyTechnicalApplication scope,
        IReadOnlySet<(long? PersonId, long? TechnicalPlatformId, long BusinessApplicationId, Guid ConnectorId)> accessErrorScopes)
    {
        var connectorId = Guid.ParseExact(discovery.AccessCode["DISCOVERY_".Length..], "N");
        return accessErrorScopes.Contains((discovery.PersonId, discovery.TechnicalPlatformId,
            scope.BusinessApplicationId, connectorId));
    }

    private static HashSet<(long? PersonId, long? TechnicalPlatformId, long BusinessApplicationId, Guid ConnectorId)>
        AccessErrorScopes(IEnumerable<CertificationEvaluation> evaluations)
        => evaluations.Where(access => access.Expected
                && access.AccessComparisonResult == CertificationAccessComparisonResults.NotEvaluable
                && access.BusinessApplicationId.HasValue
                && access.RecipientResolution?.ConnectorId is Guid connectorId && connectorId != Guid.Empty)
            .Select(access => (access.PersonId, access.TechnicalPlatformId,
                access.BusinessApplicationId!.Value, access.RecipientResolution!.ConnectorId))
            .ToHashSet();

    public static string ExplainWithDiscovery(CertificationEvaluation access,
        IReadOnlyList<CertificationHierarchyTechnicalApplication> scopes,
        IReadOnlyList<CertificationEvaluation> evaluations)
    {
        var causes = from discovery in evaluations
            where discovery.AccessKind == CertificationAccessKinds.AccountDiscovery
                && !discovery.BusinessApplicationId.HasValue
            from scope in scopes
            where IsSharedDiscoveryForScope(discovery, scope)
                && access.PersonId == discovery.PersonId
                && access.BusinessApplicationId == scope.BusinessApplicationId
                && access.TechnicalPlatformId == discovery.TechnicalPlatformId
                && access.Expected
                && access.AccessComparisonResult == CertificationAccessComparisonResults.NotEvaluable
                && access.RecipientResolution?.ConnectorId == Guid.ParseExact(discovery.AccessCode["DISCOVERY_".Length..], "N")
            select discovery.EvaluationExplanation;
        return causes.Distinct(StringComparer.Ordinal)
            .Where(cause => !string.IsNullOrWhiteSpace(cause)
                && !access.EvaluationExplanation.Contains(cause, StringComparison.Ordinal))
            .Aggregate(access.EvaluationExplanation,
                (explanation, cause) => string.IsNullOrWhiteSpace(explanation)
                    ? cause : $"{explanation} {cause}");
    }

    private static CertificationHierarchyTechnicalApplication? FindScopeApplication(
        CertificationEvaluation evaluation,
        IReadOnlyList<CertificationHierarchyTechnicalApplication> technicalScopeApplications
    )
    {
        return technicalScopeApplications.FirstOrDefault(scope => scope.BusinessApplicationId == evaluation.BusinessApplicationId && (!scope.TechnicalPlatformId.HasValue || scope.TechnicalPlatformId == evaluation.TechnicalPlatformId));
    }

    private static IReadOnlyList<Placement> BuildPlacements(
        CertificationPersonContextSnapshot person
    )
    {
        var roles = person.LaborRoles.Select(ToRoleContext).ToList();
        var placements = new List<Placement>();
        var placedRegularRoles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var assignment in person.FormalAssignments)
        {
            var organizationPath = assignment.OrganizationPath
                .Select(segment => new Segment(
                    EntityIdentity("organization-unit", segment.Id, segment.Name),
                    segment.Id,
                    segment.Code,
                    ValueOrFallback(segment.Name, "Unidad organizativa sin nombre"),
                    false))
                .ToList();
            if (organizationPath.Count == 0)
            {
                organizationPath.Add(UnknownOrganization());
            }

            var matchingRoles = roles
                .Where(role => RoleMatchesAssignment(role, assignment, person.FormalAssignments.Count))
                .ToList();
            foreach (var role in matchingRoles)
            {
                placedRegularRoles.Add(role.Identity);
            }
            var rolesForPosition = matchingRoles.Count > 0
                ? matchingRoles
                : new[] { UnknownLaborRole(isAdditional: false) }.ToList();
            foreach (var role in rolesForPosition)
            {
                placements.Add(new Placement(
                    organizationPath,
                    new Segment(
                        EntityIdentity("position", assignment.PositionId, assignment.PositionName),
                        assignment.PositionId,
                        assignment.PositionCode,
                        ValueOrFallback(assignment.PositionName, "Sin posición informada"),
                        false),
                    role with { Additional = false }));
            }
        }

        foreach (var role in roles.Where(role => role.Origins.Any(IsAdditionalOrigin)))
        {
            placements.Add(new Placement(
                new[] { AdditionalOrganization() },
                AdditionalPosition(),
                role with { Additional = true }));
        }

        foreach (var role in roles.Where(role =>
                     !placedRegularRoles.Contains(role.Identity)
                     && (role.Origins.Count == 0 || !role.Origins.All(IsAdditionalOrigin))))
        {
            placements.Add(new Placement(
                new[] { UndeterminedOrganization() },
                UndeterminedPosition(),
                role with { Additional = false }));
        }

        if (person.FormalAssignments.Count == 0 && roles.Count == 0)
        {
            placements.Add(new Placement(
                new[] { UnknownOrganization() },
                UnknownPosition(),
                UnknownLaborRole(isAdditional: false)));
        }

        return placements
            .GroupBy(placement => string.Join('|',
                string.Join('>', placement.OrganizationPath.Select(segment => segment.Identity)),
                placement.Position.Identity,
                placement.LaborRole.Identity), StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToList();
    }

    private static bool RoleMatchesAssignment(
        RoleContext role,
        CertificationFormalAssignmentContext assignment,
        int formalAssignmentCount
    )
    {
        var regularOrigins = role.Origins.Where(origin => !IsAdditionalOrigin(origin)).ToList();
        if (regularOrigins.Count == 0)
        {
            return role.Origins.Count == 0 && formalAssignmentCount == 1;
        }
        var positionName = Normalize(assignment.PositionName);
        var lastOrganizationName = Normalize(assignment.OrganizationPath.LastOrDefault()?.Name ?? string.Empty);
        return regularOrigins.Any(origin =>
        {
            if (origin.Type.Equals(CertificationLaborRoleOriginTypes.Position, StringComparison.OrdinalIgnoreCase))
            {
                return origin.SourceId == assignment.PositionId;
            }
            if (!origin.Type.Equals(CertificationLaborRoleOriginTypes.OrganizationalContext, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            if (formalAssignmentCount == 1)
            {
                return true;
            }
            var sourceName = Normalize(origin.SourceName);
            return positionName.Length > 0
                && lastOrganizationName.Length > 0
                && sourceName.Contains(positionName, StringComparison.Ordinal)
                && sourceName.Contains(lastOrganizationName, StringComparison.Ordinal);
        });
    }

    private static RoleContext ToRoleContext(
        CertificationLaborRoleContext role
    )
    {
        return new(EntityIdentity("labor-role", role.LaborRoleId, role.Name), role.LaborRoleId, role.Code, ValueOrFallback(role.Name, "Rol Laboral sin nombre"), role.Origins, false);
    }

    private static bool IsAdditionalOrigin(
        CertificationLaborRoleOrigin origin
    )
    {
        return origin.Type.Equals(CertificationLaborRoleOriginTypes.Additional, StringComparison.OrdinalIgnoreCase);
    }

    private static MutableNode GetOrAddNode(
        IDictionary<string, MutableNode> nodes,
        string parentPath,
        string identity,
        string type,
        long? entityId,
        string code,
        string name,
        bool isAdditional = false,
        CertificationHierarchyPersonView? person = null
    )
    {
        if (nodes.TryGetValue(identity, out var existing))
        {
            return existing;
        }
        var path = parentPath.Length == 0 ? identity : $"{parentPath}/{identity}";
        var created = new MutableNode(
            StableKey(path),
            path,
            type,
            entityId,
            code,
            name,
            isAdditional,
            person);
        nodes.Add(identity, created);
        return created;
    }

    private static void Observe(
        MutableNode node,
        string personKey,
        string state,
        IReadOnlyList<EvaluationEntry> evaluations
    )
    {
        if (!node.PersonStates.TryGetValue(personKey, out var previous) || StateRank(state) > StateRank(previous))
        {
            node.PersonStates[personKey] = state;
        }
        foreach (var evaluation in evaluations)
        {
            if (CertificationPersonIncidentProjector.IsAccess(evaluation.Evaluation.AccessKind)
                && evaluation.Outcome != NeutralOutcome)
                node.AccessOutcomes[evaluation.Key] = evaluation.Outcome;
        }
    }

    private static ProjectionNode FinalizeNode(
        MutableNode node
    )
    {
        var states = node.PersonStates.Values.ToList();
        var outcomes = node.AccessOutcomes.Values.ToList();
        var people = states.Count;
        var ok = states.Count(state => state is CertificationHierarchyPersonStates.Ok
            or CertificationHierarchyPersonStates.NoApplicableAccess);
        var deviation = states.Count(state => state == CertificationHierarchyPersonStates.Deviation);
        var coverageIncomplete = states.Count(state => state == CertificationHierarchyPersonStates.CoverageIncomplete);
        var noApplicable = states.Count(state => state == CertificationHierarchyPersonStates.NoApplicableAccess);
        var children = node.Children.Values
            .Select(FinalizeNode)
            .OrderBy(child => child.IsAdditionalLaborRoleGroup)
            .ThenBy(child => child.Name, SpanishComparer)
            .ToList();
        return new ProjectionNode(
            node.Key,
            node.Type,
            node.EntityId,
            node.Code,
            node.Name,
            node.IsAdditionalLaborRoleGroup,
            new CertificationHierarchyStatistics(
                people,
                ok,
                deviation,
                coverageIncomplete,
                Percentage(ok, people),
                Percentage(deviation, people),
                Percentage(coverageIncomplete, people),
                outcomes.Count,
                outcomes.Count(outcome => outcome != NotEvaluableOutcome),
                outcomes.Count(outcome => outcome == CompliantOutcome),
                outcomes.Count(outcome => outcome == FindingOutcome),
                outcomes.Count(outcome => outcome == NotEvaluableOutcome),
                noApplicable,
                Percentage(noApplicable, people)),
            children,
            node.Person);
    }

    private static ProjectionNode? FindNode(
        IEnumerable<ProjectionNode> nodes,
        string key
    )
    {
        foreach (var node in nodes)
        {
            if (node.Key.Equals(key, StringComparison.OrdinalIgnoreCase))
            {
                return node;
            }
            var descendant = FindNode(node.Children, key);
            if (descendant is not null)
            {
                return descendant;
            }
        }
        return null;
    }

    private static void CollectPersonRoutes(
        IEnumerable<ProjectionNode> nodes,
        List<ProjectionNode> path,
        string query,
        ICollection<CertificationHierarchyPersonRouteView> routes
    )
    {
        foreach (var node in nodes)
        {
            path.Add(node);
            if (node.Type == CertificationHierarchyNodeTypes.Person
                && node.Person is not null
                && PersonMatchesSearch(node, query))
            {
                routes.Add(new CertificationHierarchyPersonRouteView(
                    node.Key,
                    node.Person.Id,
                    node.Name,
                    node.Person.EmployeeNumber,
                    node.Person.Accounts,
                    node.Person.State,
                    path.Select(ToView).ToList()));
            }

            if (node.Children.Count > 0)
            {
                CollectPersonRoutes(node.Children, path, query, routes);
            }
            path.RemoveAt(path.Count - 1);
        }
    }

    private static bool PersonMatchesSearch(
        ProjectionNode node,
        string query
    )
    {
        return PersonNameSearch.ContainsEitherOrder(node.Name, query) || ContainsSearchTerm(node.Person?.EmployeeNumber, query) || (node.Person?.Accounts.Any(account => ContainsSearchTerm(account, query)) ?? false);
    }

    private static bool ContainsSearchTerm(
        string? value,
        string query
    )
    {
        return !string.IsNullOrWhiteSpace(value) && CultureInfo.GetCultureInfo("es-AR").CompareInfo.IndexOf(value, query, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
    }

    private static BranchNodeMatch? FindNodeWithBranch(
        IEnumerable<ProjectionNode> nodes,
        string key,
        long? technicalPlatformId = null,
        string technicalPlatformName = "",
        long? businessApplicationId = null,
        string applicationName = ""
    )
    {
        foreach (var node in nodes)
        {
            var currentTechnicalPlatformId = node.Type == CertificationHierarchyNodeTypes.TechnicalPlatform
                ? node.EntityId
                : technicalPlatformId;
            var currentTechnicalPlatformName = node.Type == CertificationHierarchyNodeTypes.TechnicalPlatform
                ? node.Name
                : technicalPlatformName;
            var currentBusinessApplicationId = node.Type == CertificationHierarchyNodeTypes.Application
                ? node.EntityId
                : businessApplicationId;
            var currentApplicationName = node.Type == CertificationHierarchyNodeTypes.Application
                ? node.Name
                : applicationName;
            if (node.Key.Equals(key, StringComparison.OrdinalIgnoreCase))
            {
                return new BranchNodeMatch(
                    node,
                    currentTechnicalPlatformId,
                    currentTechnicalPlatformName,
                    currentBusinessApplicationId,
                    currentApplicationName);
            }
            var descendant = FindNodeWithBranch(
                node.Children,
                key,
                currentTechnicalPlatformId,
                currentTechnicalPlatformName,
                currentBusinessApplicationId,
                currentApplicationName);
            if (descendant is not null)
            {
                return descendant;
            }
        }
        return null;
    }

    private static CertificationHierarchyNodeView ToView(
        ProjectionNode node
    )
    {
        return new(node.Key, node.Type, node.Code, node.Name, node.IsAdditionalLaborRoleGroup, node.Statistics, node.Children.Count > 0, node.Person);
    }

    private static string StateFor(
        IEnumerable<string> values
    )
    {
        var outcomes = values.ToList();
        if (outcomes.Count == 0)
        {
            return CertificationHierarchyPersonStates.Ok;
        }
        if (outcomes.Any(outcome => outcome == NotEvaluableOutcome))
        {
            return CertificationHierarchyPersonStates.CoverageIncomplete;
        }
        return outcomes.Any(outcome => outcome == FindingOutcome)
            ? CertificationHierarchyPersonStates.Deviation
            : CertificationHierarchyPersonStates.Ok;
    }

    private static string EvaluationOutcome(
        CertificationEvaluation evaluation
    )
    {
        if (string.IsNullOrWhiteSpace(evaluation.AccessComparisonResult)
            || evaluation.AccessComparisonResult.Equals(CertificationAccessComparisonResults.NotEvaluable, StringComparison.OrdinalIgnoreCase))
        {
            return NotEvaluableOutcome;
        }
        if (evaluation.AccessComparisonResult.Equals(CertificationAccessComparisonResults.Compliant, StringComparison.OrdinalIgnoreCase))
        {
            return CompliantOutcome;
        }
        if (evaluation.AccessComparisonResult.Equals(CertificationAccessComparisonResults.NotApplicable, StringComparison.OrdinalIgnoreCase))
        {
            return NeutralOutcome;
        }
        return CertificationPersonResultSemantics.IsFinding(evaluation.AccessComparisonResult)
            ? FindingOutcome : NotEvaluableOutcome;
    }

    private static string EvaluationKey(
        CertificationEvaluation evaluation,
        string fallback
    )
    {
        return string.IsNullOrWhiteSpace(evaluation.CanonicalKey) ? string.Join('|', fallback, evaluation.AccountId?.ToString(CultureInfo.InvariantCulture) ?? evaluation.AccountName, evaluation.AccessKind, evaluation.AccessId?.ToString(CultureInfo.InvariantCulture) ?? evaluation.AccessCode) : evaluation.CanonicalKey;
    }

    private static Segment AdditionalOrganization()
    {
        return new("organization-unit:additional-labor-roles", null, "ADICIONALES", "Fuera de la jerarquía organizacional", true);
    }

    private static Segment AdditionalPosition()
    {
        return new("position:additional-labor-roles", null, "ADICIONALES", "Roles Laborales adicionales", true);
    }

    private static Segment UndeterminedOrganization()
    {
        return new("organization-unit:undetermined-role-context", null, string.Empty, "Contexto organizativo no determinado", false);
    }

    private static Segment UndeterminedPosition()
    {
        return new("position:undetermined-role-context", null, string.Empty, "Roles Laborales sin posición determinada", false);
    }

    private static Segment UnknownOrganization()
    {
        return new("organization-unit:unknown", null, string.Empty, "Sin unidad organizativa informada", false);
    }

    private static Segment UnknownPosition()
    {
        return new("position:unknown", null, string.Empty, "Sin posición informada", false);
    }

    private static RoleContext UnknownLaborRole(
        bool isAdditional
    )
    {
        return new(isAdditional ? "labor-role:additional-unknown" : "labor-role:unknown", null, string.Empty, "Sin Rol Laboral asociado", Array.Empty<CertificationLaborRoleOrigin>(), isAdditional);
    }

    private static string EntityIdentity(
        string prefix,
        long? id,
        string name
    )
    {
        return $"{prefix}:{(id.HasValue ? id.Value.ToString(CultureInfo.InvariantCulture) : Normalize(name))}";
    }

    private static string StableKey(
        string path
    )
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path))).ToLowerInvariant();
    }

    private static string Normalize(
        string value
    )
    {
        var decomposed = (value ?? string.Empty).Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var result = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }
            if (char.IsLetterOrDigit(character))
            {
                result.Append(character);
            }
        }
        return result.ToString();
    }

    private static string ValueOrFallback(
        string? value,
        string fallback
    )
    {
        return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
    }

    private static decimal Percentage(
        int value,
        int total
    )
    {
        return total > 0 ? Math.Round(value * 100m / total, 1) : 0m;
    }

    private static int StateRank(
        string value
    )
    {
        return value == CertificationHierarchyPersonStates.CoverageIncomplete ? 3
            : value == CertificationHierarchyPersonStates.Deviation ? 2
            : value == CertificationHierarchyPersonStates.Ok ? 1 : 0;
    }

    public static int ComparisonRank(
        string value
    )
    {
        return value.Trim().ToLowerInvariant() switch
        {
            "notevaluable" => 0,
            "forbidden" => 1,
            "orphan" => 2,
            "excess" => 3,
            "missing" => 4,
            "unmapped" => 5,
            "compliant" => 6,
            _ => 7
        };
    }

    private sealed class PlatformGroup
    {
        public PlatformGroup(
            string identity,
            long? entityId,
            string code,
            string name
        )
        {
            Identity = identity;
            EntityId = entityId;
            Code = code;
            Name = name;
        }

        public string Identity { get; }
        public long? EntityId { get; }
        public string Code { get; }
        public string Name { get; }
        public Dictionary<string, ApplicationGroup> Applications { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class ApplicationGroup
    {
        public ApplicationGroup(
            string identity,
            long? entityId,
            string code,
            string name
        )
        {
            Identity = identity;
            EntityId = entityId;
            Code = code;
            Name = name;
        }

        public string Identity { get; }
        public long? EntityId { get; }
        public string Code { get; }
        public string Name { get; }
        public HashSet<Guid> ConnectorIds { get; } = new();
        public Dictionary<long, PersonEvaluationGroup> People { get; } = new();
    }

    private sealed class PersonEvaluationGroup
    {
        public PersonEvaluationGroup(
            long personId
        )
        {
            PersonId = personId;
        }
        public long PersonId { get; }
        public List<EvaluationEntry> Evaluations { get; } = new();
    }

    private sealed class MutableNode
    {
        public MutableNode(
            string key,
            string path,
            string type,
            long? entityId,
            string code,
            string name,
            bool additional,
            CertificationHierarchyPersonView? person
        )
        {
            Key = key;
            Path = path;
            Type = type;
            EntityId = entityId;
            Code = code;
            Name = name;
            IsAdditionalLaborRoleGroup = additional;
            Person = person;
        }

        public string Key { get; }
        public string Path { get; }
        public string Type { get; }
        public long? EntityId { get; }
        public string Code { get; }
        public string Name { get; }
        public bool IsAdditionalLaborRoleGroup { get; }
        public CertificationHierarchyPersonView? Person { get; }
        public Dictionary<string, MutableNode> Children { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> PersonStates { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> AccessOutcomes { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class OrphanGroup
    {
        public OrphanGroup(
            string key,
            string technicalPlatformName,
            string applicationName,
            string accountName
        )
        {
            Key = key;
            TechnicalPlatformName = technicalPlatformName;
            ApplicationName = applicationName;
            AccountName = accountName;
        }

        public string Key { get; }
        public string TechnicalPlatformName { get; }
        public string ApplicationName { get; }
        public string AccountName { get; }
        public Dictionary<string, string> Outcomes { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed record EvaluationEntry(
        string Key,
        CertificationEvaluation Evaluation,
        string Outcome
    );

    private sealed record Segment(
        string Identity,
        long? EntityId,
        string Code,
        string Name,
        bool Additional
    );

    private sealed record RoleContext(
        string Identity,
        long? EntityId,
        string Code,
        string Name,
        IReadOnlyList<CertificationLaborRoleOrigin> Origins,
        bool Additional
    );

    private sealed record Placement(
        IReadOnlyList<Segment> OrganizationPath,
        Segment Position,
        RoleContext LaborRole
    );

    private sealed record ProjectionNode(
        string Key,
        string Type,
        long? EntityId,
        string Code,
        string Name,
        bool IsAdditionalLaborRoleGroup,
        CertificationHierarchyStatistics Statistics,
        IReadOnlyList<ProjectionNode> Children,
        CertificationHierarchyPersonView? Person
    );

    private sealed record BranchNodeMatch(
        ProjectionNode Node,
        long? TechnicalPlatformId,
        string TechnicalPlatformName,
        long? BusinessApplicationId,
        string ApplicationName
    );
}
