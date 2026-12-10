using SATAxis.Sap.Contracts;

namespace SATAxis.Infrastructure.Services.Sap;

/// <summary>Prepara el conjunto propuesto sin llamar BAPIs de escritura ni decidir acceso esperado.</summary>
internal static class SapRoleChangePlanner
{
    internal static void Validate(SapRoleChangeRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if ((request.AccountSourceScope != "" || request.ExpectedState is not null)
            && !SapRoleChangePrecondition.IsValidScope(request.AccountSourceScope))
            throw new ArgumentException("La preparación SAP requiere el ámbito canónico de identificación de la Cuenta.", nameof(request));
        if (string.IsNullOrWhiteSpace(request.AccountName) || request.AccountName.Length > 12
            || request.AccountName.Any(char.IsControl) || request.AccountName != request.AccountName.Trim())
            throw new ArgumentException("La Cuenta SAP debe contener entre uno y doce caracteres válidos.", nameof(request));
        if (request.Operation is not ("Grant" or "Revoke"))
            throw new ArgumentException("La preparación SAP sólo admite asignar o revocar un rol.", nameof(request));
        if (!Enum.IsDefined(request.Scope)
            || request.Scope == SapRoleChangeScope.DirectRole && request.ValidTo != "99991231")
            throw new ArgumentException("La operación básica SAP requiere alcance de rol directo y vigencia sin vencimiento.", nameof(request));
        var assignment = new SapRoleAssignment { RoleName = request.RoleName, ValidFrom = request.ValidFrom, ValidTo = request.ValidTo };
        if (!SapRoleAssignmentValidation.IsValid(assignment) || request.RoleName != request.RoleName.Trim()
            || request.ValidFrom == "00000000" || request.ValidTo == "00000000")
            throw new ArgumentException("El cambio SAP requiere un rol y una vigencia explícita válida en formato yyyyMMdd.", nameof(request));
    }

    internal static SapRoleChangePlan Create(SapRoleChangeRequest request, SapBridgeResponse read)
    {
        Validate(request);
        // Una muestra, un error, otra Cuenta o una lectura incompleta nunca son un conjunto vacío válido.
        if (!SapRoleChangePrecondition.IsCompleteRead(read, request.AccountName))
            return Rejected(request, "IncompleteRead", "No se preparó el cambio: falta una lectura completa de la Cuenta SAP solicitada.");

        if (request.ExpectedState is { } expected)
        {
            var conflict = expected.Compare(request.AccountSourceScope, read);
            if (conflict != "") return Rejected(request, conflict, conflict switch
            {
                "AccountSourceChanged" => "Cambió el origen de identificación SAP. La propuesta anterior ya no es válida.",
                "AccountNameChanged" => "Cambió el nombre de la Cuenta SAP consultada. La propuesta anterior ya no es válida.",
                "ConcurrentRoleChange" => "Cambió el conjunto de roles SAP desde la lectura anterior. Se requiere una nueva revisión.",
                _ => "No se obtuvo una lectura completa de roles SAP. No se reutiliza la propuesta anterior."
            });
        }

        var before = read.Roles.Select(Clone).ToArray();
        // No interpretar ni reescribir ORG_FLAG. Una variante de nombre tampoco acredita el mismo objeto.
        var target = before.Where(value => string.Equals(value.RoleName, request.RoleName, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (target.Any(value => value.RoleName != request.RoleName))
            return Rejected(request, "AmbiguousRoleName", "El nombre del rol no coincide exactamente con el devuelto por SAP.");
        if (target.Any(value => value.OriginFlag is not ("" or "C")))
            return Rejected(request, "UnresolvedAssignmentOrigin", "El rol tiene un indicador de origen que todavía no permite preparar una modificación directa.");
        if (target.Any(value => value.ValidFrom == "00000000" || value.ValidTo == "00000000"))
            return Rejected(request, "UnresolvedValidity", "El rol tiene una vigencia inicial de SAP cuya modificación requiere resolver su significado.");

        // Las filas C y los padres se conservan; la expansión comprueba después la composición completa.
        var directTarget = target.Where(value => value.OriginFlag == "").ToArray();

        // Una operación por período exacto no puede resolver solapamientos eligiendo una fila.
        // La operación básica sí gobierna el conjunto directo completo del rol elegido.
        var ordered = directTarget.OrderBy(value => value.ValidFrom, StringComparer.Ordinal).ToArray();
        if (request.Scope == SapRoleChangeScope.ExactPeriod
            && ordered.Zip(ordered.Skip(1), (left, right) => string.CompareOrdinal(right.ValidFrom, left.ValidTo) <= 0).Any(value => value))
            return Rejected(request, "AmbiguousRoleValidity", "El rol SAP tiene vigencias superpuestas. Revisar el estado actual antes de preparar otro cambio.");

        var after = before.Select(Clone).ToList();
        var overlaps = directTarget.Where(value => string.CompareOrdinal(value.ValidFrom, request.ValidTo) <= 0
            && string.CompareOrdinal(value.ValidTo, request.ValidFrom) >= 0).ToArray();
        var changed = false;
        if (request.Scope == SapRoleChangeScope.DirectRole)
        {
            if (request.Operation == "Revoke")
            {
                // La tarea gobierna ausencia del rol directo, incluidos sus períodos futuros.
                changed = after.RemoveAll(value => value.RoleName == request.RoleName && value.OriginFlag == "") > 0;
            }
            else
            {
                // El alta básica pide el rol desde hoy sin vencimiento. Conservar el pasado y
                // consolidar sólo períodos directos del destino que intersectan esa vigencia.
                var from = overlaps.Select(value => value.ValidFrom).Append(request.ValidFrom).Min(StringComparer.Ordinal)!;
                if (overlaps.Length != 1 || overlaps[0].ValidFrom != from || overlaps[0].ValidTo != request.ValidTo)
                {
                    after.RemoveAll(value => value.RoleName == request.RoleName && value.OriginFlag == ""
                        && string.CompareOrdinal(value.ValidTo, request.ValidFrom) >= 0);
                    after.Add(new() { RoleName = request.RoleName, ValidFrom = from, ValidTo = request.ValidTo });
                    changed = true;
                }
            }
        }
        else if (request.Operation == "Grant")
        {
            var covered = directTarget.Any(value => string.CompareOrdinal(value.ValidFrom, request.ValidFrom) <= 0
                && string.CompareOrdinal(value.ValidTo, request.ValidTo) >= 0);
            if (!covered)
            {
                if (overlaps.Length != 0)
                    return Rejected(request, "OverlappingValidity", "La vigencia solicitada se superpone parcialmente con otra; no se amplían ni fusionan períodos automáticamente.");
                after.Add(new() { RoleName = request.RoleName, ValidFrom = request.ValidFrom, ValidTo = request.ValidTo });
                changed = true;
            }
        }
        else
        {
            if (overlaps.Any(value => value.ValidFrom != request.ValidFrom || value.ValidTo != request.ValidTo))
                return Rejected(request, "OverlappingValidity", "La revocación debe identificar una vigencia exacta; no se recortan ni retiran otros períodos.");
            changed = after.RemoveAll(value => value.RoleName == request.RoleName
                && value.OriginFlag == "" && value.ValidFrom == request.ValidFrom && value.ValidTo == request.ValidTo) > 0;
        }
        if (after.Count > SapRoleAssignmentValidation.MaximumAssignments)
            return Rejected(request, "TooManyAssignments", "El conjunto propuesto supera el máximo de asignaciones SAP permitido.");
        return new(request, true, changed, "", changed
            ? "Cambio preparado para revisión. No se modificó SAP; la ejecución requiere gobierno, reserva de la Cuenta, lectura fresca y verificación posterior."
            : "La lectura no requiere cambios para la operación y vigencia solicitadas. No se modificó SAP ni se acreditó autorización efectiva.",
            Array.AsReadOnly(before), after.AsReadOnly())
        {
            ObservedState = SapRoleChangePrecondition.Capture(request.AccountSourceScope, read)
        };
    }

    private static SapRoleChangePlan Rejected(SapRoleChangeRequest request, string code, string message) =>
        new(request, false, false, code, message, Array.Empty<SapRoleAssignment>(), Array.Empty<SapRoleAssignment>());

    private static SapRoleAssignment Clone(SapRoleAssignment value) => new()
    {
        RoleName = value.RoleName, ValidFrom = value.ValidFrom, ValidTo = value.ValidTo, OriginFlag = value.OriginFlag
    };
}
