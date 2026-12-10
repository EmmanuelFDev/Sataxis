namespace SATAxis.Domain.Common;

/// <summary>Compara funciones explícitas; no deduce autoridad de nombres de propiedades ni de roles.</summary>
public static class PersonFunctionPolicy
{
    public static IReadOnlyList<PersonFunctionConflict> Evaluate(
        IEnumerable<PersonFunctionOccupancy> occupancies,
        IReadOnlyDictionary<PersonFunctionScope, HashSet<PersonFunctionScope>> parents,
        bool allowMultiple,
        DateTimeOffset today)
    {
        var conflicts = new List<PersonFunctionConflict>();
        foreach (var person in occupancies.Where(x => x.PersonId > 0).GroupBy(x => x.PersonId))
        {
            var rows = person.ToArray();
            for (var i = 0; i < rows.Length; i++)
            for (var j = i + 1; j < rows.Length; j++)
            {
                var first = rows[i];
                var second = rows[j];
                if (first.RelationKey == second.RelationKey || !Overlaps(first, second)) continue;
                var sameScope = first.Scope == second.Scope;
                // Un snapshot reemplaza todos los campos de su entidad de forma atómica.
                // No mezclar campos de dos versiones alternativas de esa misma entidad.
                if (sameScope && first.AuthorityVersion is not null && second.AuthorityVersion is not null
                    && first.AuthorityVersion != second.AuthorityVersion) continue;

                var duplicate = sameScope && first.AuthorityVersion is null && second.AuthorityVersion is null
                    && first.FunctionKey == second.FunctionKey;
                // En una estructura Agile, responsabilidad y acceso tienen cupos separados:
                // una autoridad puede convivir con un Rol Agile incluso en modo estricto.
                // Esta excepción no se propaga a la jerarquía Tribe/Squad.
                var sameAgileStructure = sameScope && first.Scope.EntityType is
                    "AgileTribe" or "AgileSquad" or "AgileChapter" or "AgileGuild";
                var sameCategory = (first.AuthorityVersion is null) == (second.AuthorityVersion is null);
                var incompatibleSameScope = sameScope && (!sameAgileStructure || sameCategory);
                var overlapsNowOrLater = (!first.EndDate.HasValue || first.EndDate.Value > today)
                    && (!second.EndDate.HasValue || second.EndDate.Value > today);
                if (duplicate || (!allowMultiple && overlapsNowOrLater
                    && (incompatibleSameScope || IsAncestor(first.Scope, second.Scope, parents)
                        || IsAncestor(second.Scope, first.Scope, parents))))
                {
                    conflicts.Add(new(first, second, duplicate));
                }
            }
        }
        return conflicts;
    }

    private static bool Overlaps(PersonFunctionOccupancy first, PersonFunctionOccupancy second) =>
        (!first.EndDate.HasValue || !second.StartDate.HasValue || first.EndDate.Value > second.StartDate.Value)
        && (!second.EndDate.HasValue || !first.StartDate.HasValue || second.EndDate.Value > first.StartDate.Value);

    private static bool IsAncestor(PersonFunctionScope ancestor, PersonFunctionScope child,
        IReadOnlyDictionary<PersonFunctionScope, HashSet<PersonFunctionScope>> parents)
    {
        var pending = new Stack<PersonFunctionScope>();
        var visited = new HashSet<PersonFunctionScope>();
        pending.Push(child);
        while (pending.TryPop(out var current))
        {
            if (!visited.Add(current) || !parents.TryGetValue(current, out var direct)) continue;
            foreach (var parent in direct)
            {
                if (parent == ancestor) return true;
                pending.Push(parent);
            }
        }
        return false;
    }
}
