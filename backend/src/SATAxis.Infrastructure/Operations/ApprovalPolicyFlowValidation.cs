using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static class ApprovalPolicyFlowValidation
{
    internal static bool OnlyApprovalChanges(IReadOnlyList<string> changed) => changed.Count > 0
        && changed.All(field => field is "flows" or "approvalLevels" or "requiredApprovalCount");

    internal static async Task NormalizeAsync(SataxisDbContext db, List<ApprovalPolicyFlowDefinition> flows,
        IReadOnlyList<string> operations, string? entityType, int required, CancellationToken ct,
        IReadOnlyList<ApprovalPolicyFlowDefinition>? previous = null)
    {
        if (flows.Count == 0)
        {
            if (required > 0) throw new InvalidOperationException("Configure los flujos de aprobación requeridos.");
            return;
        }
        if (flows.Count == 1 && flows[0] is { Id: var legacyId, Operations.Count: 0 } && legacyId == Guid.Empty)
        {
            if (ContextualApproverResolver.HasContextualLevels(flows[0].Levels))
                throw new InvalidOperationException("Asigne las operaciones del flujo antes de elegir responsables.");
            var original = previous is { Count: 1 } ? previous[0].Levels : null;
            await ApprovalWorkflowService.ValidateLevelsAsync(db, flows[0].Levels, required, ct, requireActiveIdentity: true, previous: original);
            EnsureLevelIds(flows[0].Levels, original);
            return;
        }
        var covered = new HashSet<string>(StringComparer.Ordinal);
        var ids = new HashSet<Guid>();
        for (var index = 0; index < flows.Count; index++)
        {
            var flow = flows[index];
            if (flow is null || flow.Id == Guid.Empty || !ids.Add(flow.Id) || string.IsNullOrWhiteSpace(flow.Name)
                || flow.Name.Length > 120 || flow.Operations is not { Count: > 0 } || flow.Levels is null)
                throw new InvalidOperationException("Cada flujo necesita identificador, nombre, operaciones y niveles válidos.");
            var canonical = flow.Operations.Select(operation => entityType is null ? operation
                : ModelBusinessActionCatalog.CanonicalScope(entityType, operation).OperationType).ToList();
            if (canonical.Any(operation => !operations.Contains(operation) || !covered.Add(operation)))
                throw new InvalidOperationException("Cada operación debe pertenecer a un único flujo de la política.");
            var original = previous?.FirstOrDefault(old => old.Id == flow.Id)?.Levels
                ?? (previous is { Count: 1 } && previous[0].Operations.Count == 0 ? previous[0].Levels : null);
            await ApprovalWorkflowService.ValidateLevelsAsync(db, flow.Levels, flow.Levels.Count, ct, requireActiveIdentity: true, previous: original);
            EnsureLevelIds(flow.Levels, original);
            var scope = entityType ?? "Access";
            for (var levelIndex = 0; levelIndex < flow.Levels.Count; levelIndex++)
            {
                var level = flow.Levels[levelIndex];
                var approvers = new List<ApprovalAssigneeDefinition>();
                foreach (var approver in level.ReadApprovers())
                {
                    var label = approver.Label;
                    if (approver.SourcesByStructureType is { } mapping)
                    {
                        label = RequireOption(scope, canonical, ApprovalResponsibilityCatalog.ByStructureType).Label;
                        RequireOption(scope, canonical, mapping.Tribe, "Tribe");
                        RequireOption(scope, canonical, mapping.Squad, "Squad");
                        RequireOption(scope, canonical, mapping.Chapter, "Chapter");
                        RequireOption(scope, canonical, mapping.Guild, "Guild");
                    }
                    else if (approver.SourceId is not null)
                        label = RequireOption(scope, canonical, approver.SourceId).Label;
                    approvers.Add(approver with { Label = label });
                }
                flow.Levels[levelIndex] = WithApprovers(level, approvers);
            }
            flows[index] = flow with { Name = flow.Name.Trim(), Operations = canonical };
        }
        if (!covered.SetEquals(operations)) throw new InvalidOperationException("Faltan operaciones por asignar a un flujo.");
    }

    private static void EnsureLevelIds(List<ApprovalLevelDefinition> levels, IReadOnlyList<ApprovalLevelDefinition>? previous)
    {
        for (var index = 0; index < levels.Count; index++)
            if (levels[index].LevelId is null)
                levels[index] = levels[index] with { LevelId = previous?.ElementAtOrDefault(index)?.LevelId ?? Guid.NewGuid() };
        if (levels.Any(x => x.LevelId == Guid.Empty) || levels.Select(x => x.LevelId).Distinct().Count() != levels.Count)
            throw new InvalidOperationException("Los niveles de aprobación deben tener identificadores distintos.");
    }

    private static ApprovalResponsibilityOption RequireOption(string entity, IReadOnlyList<string> operations, string? source, string? structure = null)
    {
        var option = ApprovalResponsibilityCatalog.Options(entity, operations, structure).SingleOrDefault(item => item.Id == source);
        if (option is null || option.IncompatibleReason is not null)
            throw new InvalidOperationException(option?.IncompatibleReason ?? "La responsabilidad elegida no está disponible para este flujo.");
        return option;
    }

    internal static Task RequireFixedCapacityAsync(SataxisDbContext db, string sourceType,
        IReadOnlyList<ApprovalLevelDefinition> levels, CancellationToken ct)
    {
        var fixedCandidates = levels.SelectMany((level, index) =>
        {
            var approvers = level.ReadApprovers().ToArray();
            var fixedApprovers = approvers.Where(x => x.UserId.HasValue || x.GroupId.HasValue).ToArray();
            if (level.DecisionMode == ApprovalDecisionModes.Any && fixedApprovers.Length != approvers.Length) return [];
            return fixedApprovers.Select(x => new ApprovalObligation(Guid.Empty, index + 1, x.UserId, x.GroupId, null, x.Label, []));
        }).ToArray();
        return ContextualApproverResolver.RequireCapacityAsync(db, sourceType, fixedCandidates, null, true, false, [], ct,
            AnyLevels(levels));
    }

    internal static int[] AnyLevels(IReadOnlyList<ApprovalLevelDefinition> levels) =>
        levels.Select((level, index) => level.DecisionMode == ApprovalDecisionModes.Any ? index + 1 : 0)
            .Where(level => level > 0).ToArray();

    internal static (Guid?, Guid?, string?, ApprovalSourcesByStructureType?) AssigneeKey(ApprovalAssigneeDefinition approver)
        => (approver.UserId, approver.GroupId, approver.SourceId, approver.SourcesByStructureType);

    internal static ApprovalLevelDefinition WithApprovers(ApprovalLevelDefinition level, List<ApprovalAssigneeDefinition> approvers)
        => level.Approvers is null
            ? level with { Label = approvers.Single().Label }
            : level with { Approvers = approvers, Label = string.Join(", ", approvers.Select(x => x.Label)) };

    internal static bool SameDefinition(IReadOnlyList<ApprovalPolicyFlowDefinition> left, IReadOnlyList<ApprovalPolicyFlowDefinition> right)
        => left.Count == right.Count && left.Zip(right).All(pair => pair.First.Operations.SequenceEqual(pair.Second.Operations)
            && SameLevels(pair.First.Levels, pair.Second.Levels));

    internal static bool SameLevels(IEnumerable<ApprovalLevelDefinition> left, IEnumerable<ApprovalLevelDefinition> right)
    {
        var first = left.ToArray();
        var second = right.ToArray();
        return first.Length == second.Length && first.Zip(second).All(pair =>
            (pair.First.DecisionMode ?? ApprovalDecisionModes.All) == (pair.Second.DecisionMode ?? ApprovalDecisionModes.All)
            && pair.First.ReadApprovers().Select(AssigneeKey).ToHashSet()
                .SetEquals(pair.Second.ReadApprovers().Select(AssigneeKey)));
    }
}
