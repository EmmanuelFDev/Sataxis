namespace SATAxis.Application.AccountDiscovery;

public static class AccountPolicyAttribution
{
    public static AccountPolicyAttributionResult Resolve(IReadOnlyCollection<AccountPolicyOwnerEvaluation> owners,
        bool ownerPopulationComplete, Guid? existingOwner = null)
    {
        if (owners.Any(o => o.PersonId == Guid.Empty) || owners.GroupBy(o => o.PersonId).Any(g => g.Count() != 1))
            throw new AccountNamePolicyException("La evaluación de titulares contiene Identidades inválidas o repetidas.");
        var candidates = owners.Where(o => o.ErrorCode is null && o.Matches).Select(o => o.PersonId).Order().ToArray();
        if (!ownerPopulationComplete || owners.Any(o => o.ErrorCode is not null))
            return new("Incomplete", null, candidates, "No se pudieron evaluar todos los titulares posibles; no se atribuye la Cuenta.");
        if (candidates.Length == 0)
            return new("Unmatched", null, candidates, "La Cuenta no coincide con la política para ninguna Identidad evaluada.");
        if (existingOwner.HasValue && !candidates.Contains(existingOwner.Value))
            return new("OwnerConflict", null, candidates, "La Cuenta tiene otro titular registrado; no se transfiere automáticamente.");
        if (candidates.Length > 1 && existingOwner.HasValue)
            return new("Unique", existingOwner, candidates, "La Cuenta coincide con varias Identidades, pero su vínculo verificado identifica al titular registrado.");
        if (candidates.Length > 1)
            return new("Ambiguous", null, candidates, "La Cuenta coincide con más de una Identidad; requiere resolver la ambigüedad.");
        return new("Unique", candidates[0], candidates, "La Cuenta cumple la política para una única Identidad.");
    }
}
