using System.Text.Json;
using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class PersonOrganizationalAssignmentLifecycleService
{
    private async Task<(string Reason, UseCaseResponse? Error)> ResolveSubmittedReasonAsync(
        string? input, ModelChangePolicyScope scope, CancellationToken cancellationToken)
    {
        var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db, [scope], false, cancellationToken);
        try { return (OperationReasonRules.NormalizeAndValidate(input, requirements.EffectiveMode) ?? string.Empty, null); }
        catch (ValidationException error) { return (string.Empty, UseCaseResponse.BadRequest(error.Message)); }
    }

    private static UseCaseResponse? ValidateReason(string? reason)
        => reason?.Length > OperationReasonRules.MaximumLength
            ? UseCaseResponse.BadRequest("El motivo no puede superar los 4000 caracteres.")
            : null;

    private async Task<string> ReadGovernedReasonAsync(long queueId, CancellationToken cancellationToken)
    {
        var payloadJson = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.Id == queueId).Select(x => x.PayloadJson).SingleAsync(cancellationToken);
        using var payload = JsonDocument.Parse(payloadJson);
        var reason = payload.RootElement.GetProperty("reason").GetString();
        if (ValidateReason(reason) is not null)
            throw new InvalidOperationException("La operación organizativa no conserva el motivo aprobado.");
        return reason?.Trim() ?? string.Empty;
    }
}
