using System.Text.Json;
using SATAxis.Application.Certification;
using SATAxis.Application.Connectors;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

internal static class CertificationRunItemViewProjector
{
    internal static CertificationRunItemViews Project(
        CertificationRunItemProjectionSource source
    )
        => ProjectCore(source,true);

    internal static IReadOnlyList<CertificationAccessDeviationView> ProjectDeviations(CertificationRunItemProjectionSource source)
        => ProjectCore(source,false).Deviations;

    private static CertificationRunItemViews ProjectCore(CertificationRunItemProjectionSource source,bool includeEvaluations)
    {
        var itemById = source.Items.ToDictionary(item => item.Id);
        var evidenceSources = source.EvidenceSourceResults
            ?? Deserialize<List<CertificationEvidenceSourceResult>>(source.Run.EvidenceSourcesJson) ?? [];
        var historicalTechnicalPlatformNames = source.TechnicalScopeApplications
            .Where(application => application.TechnicalPlatformId.HasValue)
            .GroupBy(application => application.TechnicalPlatformId!.Value)
            .ToDictionary(
                group => group.Key,
                group => group.Select(application => application.TechnicalPlatformName)
                    .FirstOrDefault(name => !string.IsNullOrWhiteSpace(name))
                         ?? string.Empty);
        var historicalApplicationNames = source.TechnicalScopeApplications
            .GroupBy(application => application.BusinessApplicationId)
            .ToDictionary(
                group => group.Key,
                group => group.Select(application => application.ApplicationName)
                    .FirstOrDefault(name => !string.IsNullOrWhiteSpace(name))
                         ?? string.Empty);
        var personContexts = (source.PersonContexts ?? source.PersonResults.Select(result => result.Person).ToArray())
            .GroupBy(person => person.PersonId)
            .ToDictionary(
                group => group.Key,
                group => group.First());
        var primaryFormalAssignments = personContexts.ToDictionary(
            entry => entry.Key,
            entry => entry.Value.FormalAssignments.FirstOrDefault(assignment => assignment.IsPrimary)
                     ?? entry.Value.FormalAssignments.FirstOrDefault());

        var evaluations = (includeEvaluations?source.Items:Array.Empty<CertificationItem>()).Select(item =>
        {
            var person = item.PersonId is long personId
                ? source.Persons.GetValueOrDefault(personId)
                : null;
            var personContext = item.PersonId is long contextPersonId
                ? personContexts.GetValueOrDefault(contextPersonId)
                : null;
            var primaryFormal = item.PersonId is long formalPersonId
                ? primaryFormalAssignments.GetValueOrDefault(formalPersonId)
                : null;
            var account = item.AccountId is long accountId
                ? source.Accounts.GetValueOrDefault(accountId)
                : null;
            var technicalPlatform = item.TechnicalPlatformId is long technicalPlatformId
                ? source.TechnicalPlatforms.GetValueOrDefault(technicalPlatformId)
                : null;
            var application = item.BusinessApplicationId is long applicationId
                ? source.Applications.GetValueOrDefault(applicationId)
                : null;
            var discoveryPlatform = CertificationDiscoveryPlatformResolver.Resolve(
                item, source.TechnicalScopeApplications);

            return CertificationEvaluationProjector.Project(item, evidenceSources) with
            {
                PersonName = personContext?.PersonName ?? person?.FullName ?? string.Empty,
                EmployeeNumber = personContext?.EmployeeNumber ?? person?.EmployeeNumber ?? string.Empty,
                AccountName = account?.Username ?? (item.AccessKind == CertificationAccessKinds.PlatformAccount
                    ? item.AccessDisplayName : string.Empty),
                TechnicalPlatformId = discoveryPlatform?.TechnicalPlatformId ?? item.TechnicalPlatformId,
                TechnicalPlatformName = discoveryPlatform?.TechnicalPlatformName ?? HistoricalTechnicalPlatformName(
                    item,
                    technicalPlatform,
                    historicalTechnicalPlatformNames),
                ApplicationName = HistoricalApplicationName(
                    item,
                    application,
                    historicalApplicationNames),
                OrganizationUnitName = primaryFormal?.OrganizationPath.LastOrDefault()?.Name ?? string.Empty
            };
        }).ToList();

        var deviations = source.AccessDeviations.Select(deviation =>
        {
            var item = deviation.CertificationItemId.HasValue
                ? itemById.GetValueOrDefault(deviation.CertificationItemId.Value)
                : null;
            var person = item?.PersonId is long personId
                ? source.Persons.GetValueOrDefault(personId)
                : null;
            var personContext = item?.PersonId is long contextPersonId
                ? personContexts.GetValueOrDefault(contextPersonId)
                : null;
            var account = item?.AccountId is long accountId
                ? source.Accounts.GetValueOrDefault(accountId)
                : null;
            var technicalPlatform = item?.TechnicalPlatformId is long technicalPlatformId
                ? source.TechnicalPlatforms.GetValueOrDefault(technicalPlatformId)
                : null;
            var application = item?.BusinessApplicationId is long applicationId
                ? source.Applications.GetValueOrDefault(applicationId)
                : null;
            var role = item?.TechnicalRoleId is long technicalRoleId
                ? source.Roles.GetValueOrDefault(technicalRoleId)
                : null;
            var permission = item?.TechnicalPermissionId is long technicalPermissionId
                ? source.Permissions.GetValueOrDefault(technicalPermissionId)
                : null;
            var discoveryPlatform = item is null ? null : CertificationDiscoveryPlatformResolver.Resolve(
                item, source.TechnicalScopeApplications);

            return new CertificationAccessDeviationView(
                deviation.PublicId,
                item?.PublicId ?? Guid.Empty,
                deviation.DeviationNumber,
                deviation.DeviationType,
                deviation.Status,
                deviation.Severity,
                deviation.Description,
                deviation.RecommendedAction,
                item?.PersonId,
                item?.AccountId,
                discoveryPlatform?.TechnicalPlatformId ?? item?.TechnicalPlatformId,
                item?.BusinessApplicationId,
                item?.TechnicalPermissionId,
                personContext?.PersonName ?? person?.FullName ?? string.Empty,
                personContext?.EmployeeNumber ?? person?.EmployeeNumber ?? string.Empty,
                account?.Username ?? (item?.AccessKind == CertificationAccessKinds.PlatformAccount
                    ? item.AccessDisplayName : string.Empty),
                discoveryPlatform?.TechnicalPlatformName ?? HistoricalTechnicalPlatformName(
                    item,
                    technicalPlatform,
                    historicalTechnicalPlatformNames),
                HistoricalApplicationName(
                    item,
                    application,
                    historicalApplicationNames),
                HistoricalTechnicalPermissionName(
                    item,
                    permission),
                deviation.DeviationType,
                deviation.Description,
                item?.TechnicalRoleId,
                HistoricalTechnicalRoleName(
                    item,
                    role),
                deviation.CreatedAt,
                deviation.UpdatedAt,
                deviation.DueDate,
                item?.AccessDisplayName ?? string.Empty,
                item?.AccessKind == CertificationAccessKinds.PlatformAccount ? string.Empty : item?.AccessCode ?? string.Empty,
                application?.PublicId,
                personContext?.PersonPublicId ?? person?.PublicId);
        }).ToList();

        var remediations = source.AccessRemediationTasks.Select(remediation =>
        {
            var item = remediation.CertificationItemId.HasValue
                ? itemById.GetValueOrDefault(remediation.CertificationItemId.Value)
                : null;
            var person = item?.PersonId is long personId
                ? source.Persons.GetValueOrDefault(personId)
                : null;
            var personContext = item?.PersonId is long contextPersonId
                ? personContexts.GetValueOrDefault(contextPersonId)
                : null;
            var primaryFormal = item?.PersonId is long formalPersonId
                ? primaryFormalAssignments.GetValueOrDefault(formalPersonId)
                : null;
            var account = item?.AccountId is long accountId
                ? source.Accounts.GetValueOrDefault(accountId)
                : null;
            var application = item?.BusinessApplicationId is long applicationId
                ? source.Applications.GetValueOrDefault(applicationId)
                : null;
            var role = item?.TechnicalRoleId is long technicalRoleId
                ? source.Roles.GetValueOrDefault(technicalRoleId)
                : null;
            var permission = item?.TechnicalPermissionId is long technicalPermissionId
                ? source.Permissions.GetValueOrDefault(technicalPermissionId)
                : null;
            var deviation = deviations.FirstOrDefault(view =>
                view.ItemId == (item?.PublicId ?? Guid.Empty));

            return new CertificationAccessRemediationView(
                remediation.PublicId,
                item?.PublicId ?? Guid.Empty,
                source.Run.PublicId,
                source.Campaign?.PublicId ?? Guid.Empty,
                source.Campaign?.Name ?? "Campaña",
                remediation.TaskNumber,
                remediation.RemediationType,
                remediation.Status,
                remediation.RecommendedAction,
                remediation.IsAutomatic,
                remediation.IsDryRunOnly,
                remediation.CreatedAt,
                remediation.ExecutedAt,
                remediation.VerifiedAt,
                remediation.ResultSummary,
                remediation.EvidenceReference,
                remediation.Comment,
                remediation.ErrorMessage,
                personContext?.PersonName ?? person?.FullName ?? string.Empty,
                personContext?.EmployeeNumber ?? person?.EmployeeNumber ?? string.Empty,
                primaryFormal?.PositionName ?? string.Empty,
                string.Empty,
                string.Empty,
                account?.Username ?? string.Empty,
                HistoricalApplicationName(
                    item,
                    application,
                    historicalApplicationNames),
                HistoricalTechnicalRoleName(
                    item,
                    role),
                HistoricalTechnicalPermissionName(
                    item,
                    permission),
                deviation?.FindingType ?? item?.AccessComparisonResult ?? string.Empty,
                deviation?.Severity ?? "Medium");
        }).ToList();

        return new CertificationRunItemViews(
            evaluations,
            deviations,
            remediations);
    }

    internal static string HistoricalTechnicalPlatformName(
        CertificationItem? item,
        TechnicalPlatform? current,
        IReadOnlyDictionary<long, string> historicalNames
    )
    {
        if (item?.TechnicalPlatformId is long technicalPlatformId
            && historicalNames.TryGetValue(technicalPlatformId, out var historicalName)
            && !string.IsNullOrWhiteSpace(historicalName))
        {
            return historicalName;
        }

        return current?.Name ?? string.Empty;
    }

    internal static string HistoricalApplicationName(
        CertificationItem? item,
        BusinessApplication? current,
        IReadOnlyDictionary<long, string> historicalNames
    )
    {
        if (item?.BusinessApplicationId is long businessApplicationId
            && historicalNames.TryGetValue(businessApplicationId, out var historicalName)
            && !string.IsNullOrWhiteSpace(historicalName))
        {
            return historicalName;
        }

        return current?.Name ?? string.Empty;
    }

    private static string HistoricalTechnicalRoleName(
        CertificationItem? item,
        TechnicalRole? current
    )
    {
        if (item is null)
        {
            return current?.Name ?? string.Empty;
        }

        if (item.AccessKind == CertificationAccessKinds.TechnicalRole
            && !string.IsNullOrWhiteSpace(item.AccessDisplayName))
        {
            return item.AccessDisplayName;
        }

        var resolutions = Deserialize<List<CertificationTechnicalRoleResolutionSnapshot>>(
                              item.TechnicalRoleResolutionSnapshotJson)
                          ?? new List<CertificationTechnicalRoleResolutionSnapshot>();

        return resolutions.FirstOrDefault(resolution =>
                   resolution.RootTechnicalRoleId == item.TechnicalRoleId)?.RootRoleName
               ?? resolutions.FirstOrDefault()?.RootRoleName
               ?? current?.Name
               ?? string.Empty;
    }

    private static string HistoricalTechnicalPermissionName(
        CertificationItem? item,
        TechnicalPermission? current
    )
    {
        return item?.AccessKind == CertificationAccessKinds.TechnicalPermission
               && !string.IsNullOrWhiteSpace(item.AccessDisplayName)
            ? item.AccessDisplayName
            : current?.Name ?? item?.AccessDisplayName ?? string.Empty;
    }

    private static T? Deserialize<T>(
        string json
    )
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json);
        }
        catch
        {
            return default;
        }
    }
}
