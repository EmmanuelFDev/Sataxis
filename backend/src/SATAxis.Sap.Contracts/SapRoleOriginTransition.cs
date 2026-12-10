using System;
using System.Collections.Generic;
using System.Linq;

namespace SATAxis.Sap.Contracts;

/// <summary>Identifica sólo cambios de origen de claves existentes, sin alterar sus vigencias.</summary>
public static class SapRoleOriginTransition
{
    public static SapRoleAssignment[] Changes(SapRoleAssignment[] current, SapRoleAssignment[] proposed)
    {
        if (!SapRoleAssignmentValidation.IsValidSet(current) || !SapRoleAssignmentValidation.IsValidSet(proposed))
            throw new ArgumentException("La transición SAP requiere conjuntos completos y válidos de asignaciones.");
        var observed = new Dictionary<Tuple<string, string, string>, string>();
        var finalKeys = new HashSet<Tuple<string, string, string>>();
        foreach (var row in current)
        {
            if (observed.ContainsKey(Key(row))) throw new ArgumentException("La clave física SAP tiene más de un origen.");
            observed.Add(Key(row), row.OriginFlag);
        }
        var result = new List<SapRoleAssignment>();
        foreach (var row in proposed)
        {
            if (!finalKeys.Add(Key(row))) throw new ArgumentException("La propuesta SAP contiene una clave física duplicada.");
            if (observed.TryGetValue(Key(row), out var origin) && origin != row.OriginFlag)
            {
                if (origin != "" && origin != "C" || row.OriginFlag != "" && row.OriginFlag != "C")
                    throw new ArgumentException("El cambio de origen SAP sólo admite asignaciones directas o compuestas.");
                result.Add(new SapRoleAssignment { RoleName = row.RoleName, ValidFrom = row.ValidFrom, ValidTo = row.ValidTo, OriginFlag = row.OriginFlag });
            }
        }
        return result.ToArray();
    }

    public static SapRoleAssignment[] ApplyToSnapshot(SapRoleAssignment[] current, SapRoleAssignment[] proposed)
    {
        var changes = Changes(current, proposed).ToDictionary(Key);
        return current.Select(row => new SapRoleAssignment { RoleName = row.RoleName, ValidFrom = row.ValidFrom, ValidTo = row.ValidTo,
            OriginFlag = changes.TryGetValue(Key(row), out var change) ? change.OriginFlag : row.OriginFlag }).ToArray();
    }

    private static Tuple<string, string, string> Key(SapRoleAssignment row) => Tuple.Create(row.RoleName, row.ValidFrom, row.ValidTo);
}
