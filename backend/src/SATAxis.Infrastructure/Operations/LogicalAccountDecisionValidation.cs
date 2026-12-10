using System.ComponentModel.DataAnnotations;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static class LogicalAccountDecisionValidation
{
    internal static async Task<IReadOnlyList<AcceptedLogicalAccountDecision>> AcceptAsync(
        SataxisDbContext db, Guid? actor,
        IReadOnlyList<LogicalAccountRequirementDecision> decisions,
        IReadOnlyList<LogicalAccountRequirementPreviewDto> requirements, CancellationToken ct)
    {
        var actionable = requirements.Where(row => row.Status != LogicalAccountRequirementStatus.UnavailableDestination)
            .ToDictionary(row => (row.ApplicationId, row.ConnectorId, row.IsReturn));
        var supplied = decisions.ToList();
        foreach (var row in actionable.Values.Where(row => row.AutomaticExistingLink))
            if (!supplied.Any(decision => decision is not null && decision.ApplicationId == row.ApplicationId && decision.ConnectorId == row.ConnectorId && decision.IsReturn == row.IsReturn))
                supplied.Add(new(row.ApplicationId, row.ConnectorId, row.IsReturn, row.PreviewVersion,
                    LogicalAccountDecisionMode.Reuse, ExistingAccountId: row.Candidates!.Single().AccountId));
        if (supplied.Count != actionable.Count)
            throw new ResourceVersionConflictException("Cambiaron los destinos que requieren Cuenta. Consulte nuevamente la vista previa.");

        var accepted = new List<AcceptedLogicalAccountDecision>();
        var resolver = new LogicalAccountIncidentAssignment(db);
        OperationReasonRequirements? accountReason = null;
        foreach (var decision in supplied)
        {
            if (decision is null || !actionable.Remove((decision.ApplicationId, decision.ConnectorId, decision.IsReturn), out var row)
                || row.PreviewVersion != decision.PreviewVersion)
                throw new ResourceVersionConflictException("Cambió una necesidad de Cuenta. Consulte nuevamente la vista previa.");
            if (decision.Mode is not (LogicalAccountDecisionMode.Automatic or LogicalAccountDecisionMode.Manual or LogicalAccountDecisionMode.Deferred or LogicalAccountDecisionMode.Reuse)
                || (decision.Mode == LogicalAccountDecisionMode.Manual) != (decision.ManualAccount is not null)
                || (decision.Mode == LogicalAccountDecisionMode.Reuse) != decision.ExistingAccountId.HasValue
                || decision.Mode != LogicalAccountDecisionMode.Deferred && decision.AssignedUserId.HasValue)
                throw new ValidationException("La modalidad de resolución de Cuenta no es válida.");
            if (decision.Mode == LogicalAccountDecisionMode.Automatic && row.ProposedName is null)
                throw new ValidationException("La necesidad de Cuenta no permite la resolución automática seleccionada.");
            var selected = decision.Mode == LogicalAccountDecisionMode.Reuse
                ? row.Candidates?.SingleOrDefault(candidate => candidate.AccountId == decision.ExistingAccountId) : null;
            if (decision.Mode == LogicalAccountDecisionMode.Reuse && selected is null)
                throw new ResourceVersionConflictException("La Cuenta elegida ya no es candidata para el Conector y la Conexión Técnica de destino.");

            var user = decision.AssignedUserId;
            if (user is Guid userId && await resolver.FindEligibleAsync(userId, ct) is null)
                throw new ResourceVersionConflictException("El Usuario seleccionado ya no puede resolver la incidencia de Cuenta.");

            var manual = decision.ManualAccount;
            OperationReasonContext? reasonContext = null;
            if (manual is not null)
            {
                if (row.Status == LogicalAccountRequirementStatus.UnavailableRecipient)
                    throw new ResourceVersionConflictException("El vínculo receptor anterior requiere revisión antes de crear otra Cuenta.");
                var name = manual.Username?.Trim();
                if (name is not { Length: > 0 and <= 450 })
                    throw new ValidationException("La Cuenta requiere un nombre de hasta 450 caracteres.");
                accountReason ??= await OperationReasonPolicyResolver.ResolveAsync(db,
                    [new(nameof(Account), ExecutionOperationTypes.Create)], false, ct);
                var reason = OperationReasonRules.NormalizeAndValidate(manual.Reason, accountReason.EffectiveMode);
                manual = manual with { Username = name, Domain = manual.Domain?.Trim(), Notes = manual.Notes?.Trim(), Reason = reason };
                var author = actor.HasValue ? "Human" : "Unknown";
                reasonContext = new(reason is null ? "Absent" : actor.HasValue ? "HumanCaptured" : "Unknown",
                    author, actor, reason is null ? "None" : author, reason is null ? null : actor, null,
                    accountReason.EffectiveMode == OperationReasonMode.Required);
            }
            accepted.Add(new(row.ApplicationId, row.ConnectorId, row.IsReturn,
                decision.Mode, user, selected?.Username ?? row.ProposedName, selected is null ? row.NamePolicyRevision : null,
                selected?.AccountId ?? row.ReusableAccountId, manual, reasonContext,
                selected?.IdentityRevision ?? row.ReusableIdentityRevision));
        }
        var distinctMainManualAccounts = accepted
            .Where(row => row.ManualAccount?.IsMainAccount == true)
            .Select(row => (
                row.ConnectorId,
                Username: row.ManualAccount!.Username.Trim().ToUpperInvariant(),
                Domain: (row.ManualAccount.Domain ?? string.Empty).Trim().ToUpperInvariant()))
            .Distinct()
            .Count();
        if (distinctMainManualAccounts > 1)
            throw new ValidationException("Sólo una Cuenta de la propuesta puede elegirse como principal.");
        return accepted;
    }
}
