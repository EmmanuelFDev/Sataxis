using Microsoft.EntityFrameworkCore;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.AccountDiscovery;

public sealed partial class AccountDiscoveryService
{
    public async Task RequirePreviewRequesterAsync(long executionQueueItemId, CancellationToken cancellationToken)
    {
        var requesterId = await db.ExecutionQueueItems.AsNoTracking().Where(item => item.Id == executionQueueItemId)
            .Select(item => item.RequestedBySysUserId).SingleOrDefaultAsync(cancellationToken);
        var grants = requesterId is long id
            ? await ResourcePermissionEvaluator.ReadForRequesterAsync(db, id, cancellationToken) : [];
        if (AccountDiscoveryPreviewQueue.RequiredPermissions.Any(key => !grants.Contains(key, StringComparer.Ordinal)))
            throw new UnauthorizedAccessException("La persona solicitante ya no tiene permiso para probar el descubrimiento de Cuentas.");
    }

    public async Task<AccountDiscoveryExternalPreview> PreviewExternalAsync(Guid connectorId, Guid personId,
        CancellationToken cancellationToken = default)
    {
        var policy = await policies.ReadAsync(connectorId, cancellationToken);
        if (policy.Policy is null) return new(policy, null, 0, 0, 0, false, 0, [], policy.CoverageMessage, DateTimeOffset.UtcNow);
        var connector = await db.Connectors.AsNoTracking().SingleAsync(x => x.PublicId == connectorId, cancellationToken);
        var prepared = await inputs.ReadAsync(policy.Policy, cancellationToken);
        var selected = prepared.SingleOrDefault(x => x.PersonId == personId)
            ?? throw new AccountNamePolicyException("No se encontró la Identidad para la prueba.");
        var source = await sources.LoadAsync(connector.Id, cancellationToken);
        var result = await comparison.CompareAsync(sources.EnumerateAsync(source, cancellationToken), prepared,
            new HashSet<Guid> { personId }, cancellationToken, async token =>
            {
                if ((await policies.ReadAsync(connectorId, token)).Revision != policy.Revision
                    || (await sources.LoadAsync(connector.Id, token)).Revision != source.Revision)
                    throw new AccountNamePolicyException("Cambió una dependencia durante la prueba. Inicie una prueba nueva.");
                return AccountDiscoveryInputReader.ChangedInputs(prepared, await inputs.ReadAsync(policy.Policy, token));
            }, (identity, token) => FindVerifiedOwnerAsync(connector.Id, source.Identification.ExternalAccountScope,
                source.Identification.ExternalAccountIdType, identity, policy.Policy.CaseSensitive, token));
        var changed = (await policies.ReadAsync(connectorId, cancellationToken)).Revision != policy.Revision
            || (await sources.LoadAsync(connector.Id, cancellationToken)).Revision != source.Revision
            || AccountDiscoveryInputReader.ChangedInputs(prepared, await inputs.ReadAsync(policy.Policy, cancellationToken)).Count > 0;
        // Se limita la presentación, nunca la lectura completa del origen ni la detección de ambigüedades.
        var matches = result.Matches.Take(100).Select(x => changed ? x with { Status = "Incomplete", PersonId = null,
            Message = "Cambió una dependencia durante la prueba. Vuelva a ejecutarla." } : x).ToArray();
        var error = changed ? "Cambió una dependencia durante la prueba. No se reutilizó el valor anterior."
            : result.Error ?? (result.PersonErrors.Count > 0 ? "No se pudieron comparar todos los titulares posibles. La prueba quedó incompleta." : null);
        return new(policy, selected, result.EnumeratedCount, result.ComparedCount, result.ElapsedMilliseconds,
            result.EnumerationComplete && !changed && result.PersonErrors.Count == 0, result.Matches.Count, matches, error, DateTimeOffset.UtcNow)
        { Diagnostic = result.Diagnostic };
    }
}
