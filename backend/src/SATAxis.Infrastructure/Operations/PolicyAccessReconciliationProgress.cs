using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal sealed class PolicyAccessReconciliationProgress
{
    private readonly Dictionary<Guid, PolicyAccessReconciliationTaskReference> _tasks = [];
    private readonly Dictionary<Guid, PolicyAccessReconciliationDeviationReference> _deviations = [];
    private readonly HashSet<(Guid BusinessApplicationId, Guid ConnectorId)> _unavailableRecipients = [];
    private readonly HashSet<string> _recipientIssues = [];
    internal int EvaluatedRecipients { get; set; }
    internal long? OriginExecutionQueueItemId { get; set; }
    internal bool SynchronizationWaitingForAccounts { get; set; }
    internal int MissingRecipients => _unavailableRecipients.Count;
    internal bool OnlyRecipientIssues => Issues.All(_recipientIssues.Contains);
    internal HashSet<string> Issues { get; } = [];

    internal void RecordUnavailableRecipient((Guid BusinessApplicationId, Guid ConnectorId) recipient, string issue)
    {
        _unavailableRecipients.Add(recipient);
        _recipientIssues.Add(issue);
        Issues.Add(issue);
    }

    internal void Record(AccessRemediationTask task, string targetName, string operation, bool created)
    {
        var wasCreated = _tasks.TryGetValue(task.PublicId, out var previous) && previous.Created;
        _tasks[task.PublicId] = new(task.PublicId, targetName, operation, task.Status, created || wasCreated);
    }

    internal void Record(AccessDeviation deviation, LogicalAccountRequirementEvidence? evidence = null)
    {
        _deviations[deviation.PublicId] = new(
            deviation.PublicId,
            deviation.DeviationNumber,
            deviation.DeviationType,
            deviation.Status) { LogicalAccountRequirement = evidence };
    }

    internal PolicyAccessReconciliationResult Build(Person person, int generatedTasks, bool emptyScope = false,
        bool pendingLogicalAccountResolution = false, bool appliedChange = false)
    {
        var tasks = _tasks.Values.OrderBy(x => x.TargetName).ThenBy(x => x.Operation).ThenBy(x => x.TaskId).ToArray();
        var deviations = _deviations.Values.OrderBy(x => x.DeviationNumber).ThenBy(x => x.DeviationId).ToArray();
        var reused = tasks.Count(x => !x.Created);
        var generatedIdentityTasks = tasks.Count(x => x.Created && x.Operation == "ResolveIdentity");
        var outcome = pendingLogicalAccountResolution || SynchronizationWaitingForAccounts ? "PendingAccountResolution"
            : Issues.Count > 0 ? "NeedsAttention"
            : generatedTasks > 0 || generatedIdentityTasks > 0 ? "TasksScheduled"
            : reused > 0 ? "TasksReused"
            : emptyScope ? "NoAffectedTargets"
            : "NoNewTasks";
        var message = outcome switch
        {
            "PendingAccountResolution" when SynchronizationWaitingForAccounts
                => "La sincronización espera la resolución de sus Cuentas receptoras.",
            "PendingAccountResolution" when generatedTasks > 0 || reused > 0
                => "El cambio está aplicado. Se planificó el acceso independiente y queda pendiente resolver la Cuenta receptora.",
            "PendingAccountResolution" => "El cambio está aplicado. El acceso espera la resolución de la Cuenta receptora.",
            "NeedsAttention" => (appliedChange ? "El cambio está aplicado. El ajuste de acceso necesita atención: "
                : "La evaluación necesita atención: ") + string.Join(" ", Issues.Order()),
            "TasksScheduled" => $"Se registraron {generatedTasks} tareas de acceso y {generatedIdentityTasks} de identidad; se reutilizaron {reused} tareas existentes.",
            "TasksReused" => $"No se crearon tareas de acceso; se reutilizaron {reused} tareas existentes.",
            "NoAffectedTargets" => "El alcance de esta causa no contiene destinos técnicos para reconciliar.",
            _ => "La evaluación no produjo tareas nuevas ni reutilizó tareas dentro del alcance. No acredita convergencia física."
        };
        if (!emptyScope && outcome != "NoNewTasks")
            message += " La planificación no verifica por sí sola el acceso físico.";
        return new(person.PublicId, person.FullName, outcome, message, EvaluatedRecipients,
            generatedTasks, reused, MissingRecipients, emptyScope ? "NotApplicable" : "NotChecked",
            tasks, Issues.Order().ToArray(), deviations, generatedIdentityTasks)
            { InternalOriginExecutionQueueItemId = OriginExecutionQueueItemId };
    }
}
