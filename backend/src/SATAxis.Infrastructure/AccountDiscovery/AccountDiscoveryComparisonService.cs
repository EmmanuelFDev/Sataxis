using System.Diagnostics;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Application.Diagnostics;
using SATAxis.Infrastructure.Services;
using SATAxis.Infrastructure.Services.Sap;

namespace SATAxis.Infrastructure.AccountDiscovery;

/// <summary>Recorre el origen una vez y retiene sólo coincidencias que alcanzan a la población solicitada.</summary>
public sealed class AccountDiscoveryComparisonService(string? evaluatorEntryAssemblyPath = null)
{
    public async Task<AccountDiscoveryComparison> CompareAsync(IAsyncEnumerable<EnumeratedAccountIdentity> identities,
        IReadOnlyList<AccountDiscoveryPersonInput> possibleOwners, IReadOnlySet<Guid> selectedPeople,
        CancellationToken cancellationToken = default,
        Func<CancellationToken, Task<IReadOnlyDictionary<Guid, string>>>? validateDependencies = null,
        Func<EnumeratedAccountIdentity, CancellationToken, Task<Guid?>>? findVerifiedOwner = null,
        IReadOnlySet<string>? trackedAccountIds = null)
    {
        if (possibleOwners.Any(x => x.PersonId == Guid.Empty)
            || possibleOwners.Select(x => x.PersonId).Distinct().Count() != possibleOwners.Count
            || selectedPeople.Any(id => !possibleOwners.Any(x => x.PersonId == id)))
            throw new AccountNamePolicyException("La población de titulares posibles está incompleta o contiene Identidades repetidas.");
        var watch = Stopwatch.StartNew();
        // Sin principal confirmada, una Persona ajena al alcance no aporta un
        // candidato por MainAccountName. Las demás Personas siguen comparándose
        // globalmente; un dato incierto o un cambio posterior sí invalida unicidad.
        var errors = possibleOwners.Where(x => (x.Pattern is null || x.ErrorCode is not null)
                && !HasConfirmedMissingMainAccountOutsideScope(x, selectedPeople))
            .ToDictionary(x => x.PersonId, x => x.Error ?? "No se pudo construir la expresión de la Identidad.");
        var prepared = possibleOwners.Where(x => x.Pattern is not null && x.ErrorCode is null).ToArray();
        if (!prepared.Any(x => selectedPeople.Contains(x.PersonId)))
            return new(0, 0, 0, false, [], errors, "No hay evaluaciones habilitadas para la población seleccionada; no se leyó el origen.", watch.ElapsedMilliseconds);
        var matches = new List<AccountDiscoveryMatch>();
        var batch = new List<EnumeratedAccountIdentity>(AccountNamePolicyProcessHost.MaximumNames);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        long enumerated = 0, compared = 0, batches = 0;
        string? failure = null;
        ExternalOperationErrorDiagnostic? diagnostic = null;
        var complete = false;
        await using var process = await AccountNamePolicyProcess.StartAsync(cancellationToken, evaluatorEntryAssemblyPath);
        try
        {
            await ValidateDependencies();
            await foreach (var identity in identities.WithCancellation(cancellationToken))
            {
                if (string.IsNullOrWhiteSpace(identity.ExternalId) || identity.ExternalId.Length > 512
                    || string.IsNullOrWhiteSpace(identity.Name) || identity.Name.Length > AccountNamePolicyTemplate.MaximumValueLength
                    || identity.Kind is not ("Account" or "Group" or "System") || !seen.Add(identity.ExternalId))
                    throw new AccountNamePolicyException("El origen devolvió una identidad inválida o repetida; la enumeración quedó incompleta.");
                enumerated++;
                if (identity.Kind != "Account") continue;
                batch.Add(identity);
                if (batch.Count == AccountNamePolicyProcessHost.MaximumNames) await CompareBatch();
            }
            if (batch.Count > 0) await CompareBatch();
            complete = true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception error)
        {
            diagnostic = ExternalOperationErrorDiagnostics.TryGetCaptured(error);
            if (diagnostic is null && error is SapOperationException sap)
                diagnostic = ExternalOperationErrorDiagnostics.Build(sap,
                    new ExternalOperationErrorContext(sap.Provider, sap.Diagnostic.Operation, ConnectorId: sap.ConnectorId), Guid.NewGuid().ToString("N"));
            failure = diagnostic is not null ? diagnostic.Causes.LastOrDefault()?.Message ?? error.Message
                : error is AccountNamePolicyException ? error.Message
                : "No se pudo completar la enumeración de identidades. No se puede acreditar ausencia de otras cuentas.";
        }
        // Un fallo de evaluación posterior invalida la unicidad de coincidencias de lotes anteriores.
        if (errors.Count > 0)
            matches = matches.Select(x => x with { Status = "Incomplete", PersonId = null,
                Message = "No se pudieron evaluar todos los titulares posibles; no se atribuye la Cuenta." }).ToList();
        return new(enumerated, compared, batches, complete, matches, errors, failure, watch.ElapsedMilliseconds)
        {
            Diagnostic = diagnostic,
            // Se comprueba contra toda la enumeración, incluso nombres que ya no
            // coinciden con una Persona. Un renombre no acredita desaparición.
            AbsentTrackedAccountIds = complete && errors.Count == 0 && trackedAccountIds is not null
                ? trackedAccountIds.Where(id => !seen.Contains(id)).ToArray() : []
        };

        async Task CompareBatch()
        {
            await ValidateDependencies();
            var names = batch.Select(x => x.Name).ToArray();
            var candidates = Enumerable.Range(0, batch.Count).Select(_ => new List<Guid>()).ToArray();
            foreach (var people in prepared.Where(x => !errors.ContainsKey(x.PersonId)).Chunk(AccountNamePolicyProcessHost.MaximumPatterns))
            {
                var results = await process.EvaluateAsync(new(people.Select(x => x.Pattern!).ToArray(), names), cancellationToken);
                foreach (var result in results)
                {
                    var person = people[result.PatternIndex];
                    if (result.ErrorCode is not null)
                    {
                        errors[person.PersonId] = result.Error ?? "La evaluación de nombres quedó incompleta.";
                        continue;
                    }
                    foreach (var index in result.MatchingAccountIndices) candidates[index].Add(person.PersonId);
                }
            }
            for (var index = 0; index < batch.Count; index++)
            {
                if (!candidates[index].Any(selectedPeople.Contains)) continue;
                var owners = candidates[index].Select(id => new AccountPolicyOwnerEvaluation(id, true)).ToArray();
                var existingOwner = candidates[index].Count > 1 && errors.Count == 0 && findVerifiedOwner is not null
                    ? await findVerifiedOwner(batch[index], cancellationToken) : null;
                var result = AccountPolicyAttribution.Resolve(owners, errors.Count == 0, existingOwner);
                matches.Add(new(batch[index], result.Candidates, result.Status, result.PersonId, result.Message));
            }
            compared += batch.Count; batches++; batch.Clear();
        }

        async Task ValidateDependencies()
        {
            if (validateDependencies is null) return;
            foreach (var changed in await validateDependencies(cancellationToken)) errors[changed.Key] = changed.Value;
        }
    }

    private static bool HasConfirmedMissingMainAccountOutsideScope(AccountDiscoveryPersonInput input,
        IReadOnlySet<Guid> selectedPeople)
        => !selectedPeople.Contains(input.PersonId)
            && input.Pattern is null
            && input.ErrorCode == "MissingMainAccount"
            && input.MainAccount is { Status: "MissingMainAccount", AccountId: null, Username: null,
                IdentityRevision: null } main
            && main.PersonId == input.PersonId
            && main.PendingTaskIds.Count == 0;
}
