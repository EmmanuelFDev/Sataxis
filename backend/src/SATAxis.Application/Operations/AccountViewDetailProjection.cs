using System.Globalization;

namespace SATAxis.Application.Operations;

public static class AccountViewDetailProjection
{
    private static readonly StringComparer SpanishComparer = StringComparer.Create(
        CultureInfo.GetCultureInfo("es"), ignoreCase: true);

    public static IReadOnlyList<AccountViewConnectorGroup> Create(
        Guid accountId,
        Guid platformId,
        ApplicationConnectorAccountRecipientAccessWorkspace workspace)
    {
        var activeItems = workspace.Items
            .Where(item => item.AccountId == accountId && IsActive(item.Status))
            .ToArray();
        var coveredTargets = workspace.Items
            .Where(item => IsActive(item.Status) || item.Status == "Retiring")
            .Select(item => (item.BusinessApplicationId, item.ConnectorId))
            .ToHashSet();
        var availableExpected = workspace.ExpectedAccess
            .Where(target => target.Access.Count > 0
                && !coveredTargets.Contains((target.BusinessApplicationId, target.ConnectorId)))
            .Where(target => target.TechnicalPlatformId == platformId)
            .GroupBy(target => target.ConnectorId)
            .ToDictionary(group => group.Key, group => group.ToArray());

        var groups = new List<AccountViewConnectorGroup>();
        foreach (var connectorId in activeItems.Select(item => item.ConnectorId).Distinct())
        {
            var assigned = activeItems.Where(item => item.ConnectorId == connectorId).ToArray();
            var candidates = availableExpected.GetValueOrDefault(connectorId) ?? [];
            var first = assigned[0];
            var firstCandidate = candidates
                .OrderBy(item => item.TechnicalPlatformName, SpanishComparer)
                .ThenBy(item => item.ConnectorName, SpanishComparer)
                .ThenBy(item => item.ConnectorCode, SpanishComparer)
                .FirstOrDefault();
            var targets = new List<AccountViewApplication>();
            var targetIndex = new Dictionary<Guid, int>();

            // El editor de Persona conserva el último receptor de una Aplicación.
            foreach (var item in assigned)
                AddOrReplace(item.BusinessApplicationId, item.ApplicationName, item.Access, false);

            // Un destino esperado sólo aparece si el Conector ya está seleccionado
            // y ninguna Cuenta de la Persona cubre el par Aplicación-Conector.
            foreach (var candidate in candidates)
            {
                if (!targetIndex.ContainsKey(candidate.BusinessApplicationId))
                    AddOrReplace(candidate.BusinessApplicationId, candidate.ApplicationName, candidate.Access, true);
            }

            groups.Add(new AccountViewConnectorGroup(
                connectorId,
                firstCandidate?.ConnectorName ?? first.ConnectorName,
                firstCandidate?.ConnectorCode ?? first.ConnectorCode,
                targets));

            void AddOrReplace(
                Guid applicationId,
                string applicationName,
                IReadOnlyList<ApplicationConnectorAccountRecipientTechnicalAccessItem> access, bool isCandidate)
            {
                var target = new AccountViewApplication(
                    applicationId,
                    applicationName,
                    access.Select(item => item.Name).Where(name => !string.IsNullOrEmpty(name)).ToArray()) { IsCandidate = isCandidate };
                if (targetIndex.TryGetValue(applicationId, out var index))
                    targets[index] = target;
                else
                {
                    targetIndex.Add(applicationId, targets.Count);
                    targets.Add(target);
                }
            }
        }

        return groups;
    }

    private static bool IsActive(string? status) =>
        string.IsNullOrEmpty(status) || status is "Active" or "Activo";
}
