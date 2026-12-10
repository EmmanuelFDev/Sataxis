using SATAxis.Domain.Entities;
using System.Text.Json;
using SATAxis.Application.Notifications;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Cifras de las tareas causales al publicar el resultado; nunca una consulta del estado posterior.</summary>
internal static class NotificationResultCounts
{
    internal static IReadOnlyList<NotificationMetricGroupDto> AccessMetrics(IEnumerable<AccessRemediationTask> scope)
    {
        var tasks = scope.Where(task => !task.IsDeleted).DistinctBy(task => task.Id).ToArray();
        if (tasks.Length == 0) return [];
        var groups = new List<NotificationMetricGroupDto> { new("Cuentas del alcance", tasks.Where(task => task.AccountId.HasValue).Select(task => task.AccountId).Distinct().Count()) };
        var identities = tasks.Where(task => task.RemediationType is "GovernedAccountResolveOrLink" or "UnverifiedExternalIdentity" or "ExternalIdentityConflict").ToArray();
        var creations = tasks.Where(task => task.RemediationType == "GovernedAccountCreate").ToArray();
        var retirements = tasks.Where(task => task.RemediationType == AccessRemediationTypes.RecipientClosureVerification).ToArray();
        foreach (var (label, selected) in new[] { ("Comprobaciones de identidad externa", identities), ("Creaciones de identidad externa", creations),
                     ("Comprobaciones para retirar vínculos", retirements), ("Tareas de acceso", tasks.Except(identities).Except(creations).Except(retirements).ToArray()) })
        {
            if (selected.Length == 0) continue;
            var completed = selected.Count(task => task.Status == AccessRemediationStatuses.Verified && !task.IsDryRunOnly);
            var warnings = selected.Count(task => task.Status == AccessRemediationStatuses.Closed || task.Status == AccessRemediationStatuses.Verified && task.IsDryRunOnly);
            var failed = selected.Count(task => task.Status == AccessRemediationStatuses.Failed);
            var rejected = selected.Count(task => task.Status == AccessRemediationStatuses.Rejected);
            var cancelled = selected.Count(task => task.Status == AccessRemediationStatuses.Cancelled);
            groups.Add(new(label, selected.Length, completed, failed, warnings, rejected, cancelled,
                selected.Length - completed - failed - warnings - rejected - cancelled));
        }
        return groups;
    }

    internal static string Administrative(JsonElement result)
    {
        var counts = new List<string>();
        foreach (var (field, label) in new[] { ("people", "Identidades"), ("businessApplications", "Aplicaciones"),
                     ("technicalPlatforms", "Plataformas técnicas"), ("totalItems", "Elementos") })
            if (result.ValueKind == JsonValueKind.Object && result.TryGetProperty(field, out var value)
                && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var count) && count >= 0)
                counts.Add($"{label}: {count}");
        return counts.Count > 0 ? string.Join("; ", counts) + "." : "";
    }

    internal static string Evaluation(CertificationCampaignRun run)
        => $"Ítems evaluados: {run.EvaluatedCount}; conformes: {run.CompliantCount}; no evaluables: {run.NotEvaluableCount}. "
            + $"Fuentes disponibles: {run.AvailableEvidenceSourceCount}; no disponibles: {run.UnavailableEvidenceSourceCount}.";

    internal static string Access(IEnumerable<AccessRemediationTask> scope)
    {
        var tasks = scope.Where(x => !x.IsDeleted).DistinctBy(x => x.Id).ToArray();
        if (tasks.Length == 0) return "";
        var accounts = tasks.Where(x => x.AccountId.HasValue).Select(x => x.AccountId!.Value).Distinct().Count();
        var identities = tasks.Where(x => x.RemediationType is "GovernedAccountResolveOrLink"
            or "UnverifiedExternalIdentity" or "ExternalIdentityConflict").ToArray();
        var creations = tasks.Where(x => x.RemediationType == "GovernedAccountCreate").ToArray();
        var retirements = tasks.Where(x => x.RemediationType == AccessRemediationTypes.RecipientClosureVerification).ToArray();
        var access = tasks.Except(identities).Except(creations).Except(retirements).ToArray();
        return $"Cuentas del alcance: {accounts}. " + string.Join(" ", new[] {
            TaskCounts("Comprobaciones de identidad externa", identities),
            TaskCounts("Creaciones de identidad externa", creations),
            TaskCounts("Comprobaciones para retirar vínculos", retirements),
            TaskCounts("Tareas de acceso", access)
        }.Where(value => value.Length > 0));
    }

    private static string TaskCounts(string label, AccessRemediationTask[] tasks)
    {
        if (tasks.Length == 0) return "";
        var verified = tasks.Count(x => x.Status == AccessRemediationStatuses.Verified && !x.IsDryRunOnly);
        var warnings = tasks.Count(x => x.Status == AccessRemediationStatuses.Closed || x.Status == AccessRemediationStatuses.Verified && x.IsDryRunOnly);
        var failed = tasks.Count(x => x.Status == AccessRemediationStatuses.Failed);
        var rejected = tasks.Count(x => x.Status == AccessRemediationStatuses.Rejected);
        var cancelled = tasks.Count(x => x.Status == AccessRemediationStatuses.Cancelled);
        var pending = tasks.Length - verified - warnings - failed - rejected - cancelled;
        return $"{label}: {tasks.Length}; verificadas: {verified}; con errores: {failed}; "
            + $"con advertencias o cierre administrativo: {warnings}; rechazadas: {rejected}; canceladas: {cancelled}; pendientes: {pending}.";
    }
}
