using System.Text.RegularExpressions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Notifications;

/// <summary>Nombres de hechos ya registrados. No decide cuándo publicar ni a quién entregar.</summary>
public static class NotificationEventTitles
{
    public const int MaximumLength = 512;

    public static string Text(string? value, int maximum = MaximumLength)
    {
        var text = Regex.Replace(value?.Trim() ?? "", @"\s+", " ");
        return text.Length <= maximum ? text : text[..Math.Max(0, maximum - 1)] + "…";
    }

    public static string Named(string label, string? name)
        => string.IsNullOrWhiteSpace(name) ? label : $"{label} {Text(name, 120)}";

    public static string Reference(string title, string? reference)
    {
        title = Text(title);
        if (string.IsNullOrWhiteSpace(reference) || Guid.TryParse(reference, out _)) return title;
        var remaining = MaximumLength - title.Length - 3;
        return remaining < 8 ? title : title + " - " + Text(reference, remaining);
    }

    public static string Suffix(string title, string suffix)
        => Text(title, MaximumLength - suffix.Length) + suffix;

    public static bool IsCancelled(string title)
    {
        var legacySeparator = title.IndexOf(" — ", StringComparison.Ordinal);
        var fact = legacySeparator < 0 ? title : title[..legacySeparator];
        return Regex.IsMatch(fact, @": cancelad[oa](?::|\s-|$)", RegexOptions.IgnoreCase);
    }

    public static string ModelFact(string entityType, string label, string name, IReadOnlyCollection<string> operations,
        bool isMainAccount = false)
    {
        label = entityType switch
        {
            nameof(Account) => "Cuenta", nameof(SysGroup) => "Grupo del Sistema", nameof(SysRole) => "Rol del Sistema",
            nameof(SoDRule) => "Regla SoD", _ => label
        };
        var feminine = entityType is nameof(Company) or nameof(ActionGovernancePolicy) or nameof(OrganizationUnit)
            or nameof(Position) or nameof(Person) or nameof(Account) or nameof(BusinessApplication)
            or nameof(TechnicalPlatform) or nameof(TechnicalConnection) or nameof(AgileTribe) or nameof(AgileGuild)
            or nameof(AgileStructureRoleConfiguration) or nameof(AccessGovernancePolicy) or nameof(SoDRule)
            or nameof(AccessPolicyException) or nameof(CertificationCampaign) or nameof(SecurityMatrix)
            or nameof(MatrixTemplate) or nameof(ReportDefinition);
        var target = Named(label, name);
        string Fact(string masculine) => Text(target + " " + (feminine ? masculine[..^1] + "a" : masculine));
        if (entityType == nameof(CertificationCampaign))
        {
            var scheduling = operations.Where(value => value is ExecutionOperationTypes.Schedule
                or ExecutionOperationTypes.PauseSchedule or ExecutionOperationTypes.ResumeSchedule
                or ExecutionOperationTypes.CancelSchedule).Distinct().ToArray();
            if (scheduling.Length == 1) return scheduling[0] switch
            {
                ExecutionOperationTypes.Schedule => Text($"Ejecución de la {Named("Campaña", name)} programada"),
                ExecutionOperationTypes.PauseSchedule => Text($"Programación de la {Named("Campaña", name)} pausada"),
                ExecutionOperationTypes.ResumeSchedule => Text($"Programación de la {Named("Campaña", name)} reanudada"),
                _ => Text($"Programación de la {Named("Campaña", name)} cancelada")
            };
        }
        if (operations.Contains(ExecutionOperationTypes.Create)) return Fact("creado");
        if (operations.Contains(ExecutionOperationTypes.Delete)) return Fact("eliminado");
        if (operations.Contains(ExecutionOperationTypes.Deactivate)) return Fact("desactivado");
        if (operations.Contains(ExecutionOperationTypes.Activate)) return Fact("activado");
        if (entityType == nameof(AccessPolicyException) && operations.Count != 1) return "Excepción de Acceso actualizada";
        if (operations.Count != 1) return Fact("actualizado");
        var operation = operations.Single();
        if (entityType == nameof(AccessPolicyException)) return operation switch
        {
            ExecutionOperationTypes.Grant => "Excepción de Acceso concedida",
            ExecutionOperationTypes.Revoke => "Excepción de Acceso revocada",
            ExecutionOperationTypes.ExtendValidity => "Vigencia de Excepción de Acceso ampliada",
            _ => "Excepción de Acceso actualizada"
        };
        if (entityType == nameof(AccessDeviation)) return operation switch
        {
            ExecutionOperationTypes.AcceptRisk => Text($"Riesgo del {Named("Desvío de Acceso", name)} aceptado"),
            ExecutionOperationTypes.MarkFalsePositive => Text($"{Named("Desvío de Acceso", name)} marcado como falso positivo"),
            _ => Fact("actualizado")
        };
        if (entityType == nameof(Person))
        {
            if (operation == ExecutionOperationTypes.AddAdditionalLaborRole) return AdditionalRole("", name, false);
            if (operation == ExecutionOperationTypes.RemoveAdditionalLaborRole) return AdditionalRole("", name, true);
        }
        if (entityType == nameof(Account)) return operation switch
        {
            ExecutionOperationTypes.UpdateMainAccount => Text($"{target} {(isMainAccount ? "marcada" : "desmarcada")} como principal"),
            ExecutionOperationTypes.UpdateOwnership => Text($"Titular de la {target} cambiado"),
            ExecutionOperationTypes.UpdateConnectors => Text($"Vínculos de la {target} actualizados"),
            _ => Fact("actualizado")
        };
        return operation switch
        {
            ExecutionOperationTypes.ChangeTechnicalComposition => Text($"Composición {(entityType == nameof(LaborRole) ? "técnica " : "")}del {target} actualizada"),
            ExecutionOperationTypes.RotateCredentials => Text($"Credenciales de la {target} actualizadas"),
            ExecutionOperationTypes.UpdateSystemRoles => Text($"Roles del {target} actualizados"),
            ExecutionOperationTypes.UpdateSystemPermissions => Text($"Permisos del {target} actualizados"),
            ExecutionOperationTypes.UpdateSystemAssignments or ExecutionOperationTypes.UpdateSystemGroups => Text($"Asignaciones del {target} actualizadas"),
            ExecutionOperationTypes.UpdateConnectors when entityType == nameof(BusinessApplication) => Text($"Destinos de la {target} actualizados"),
            ExecutionOperationTypes.UpdateExternalIdentifier => Text($"Identificador externo de la {target} modificado"),
            ExecutionOperationTypes.AddPosition or ExecutionOperationTypes.RemovePosition => Text($"Posiciones de la {Named("Unidad", name)} actualizadas"),
            ExecutionOperationTypes.AddContextualLaborRole or ExecutionOperationTypes.RemoveContextualLaborRole => Text($"Roles contextuales de la {Named("Unidad", name)} actualizados"),
            ExecutionOperationTypes.AddLaborRole or ExecutionOperationTypes.RemoveLaborRole => Text($"Roles Laborales de la {Named("Posición", name)} actualizados"),
            ExecutionOperationTypes.Move when entityType == nameof(OrganizationUnit) => Fact("reubicado"),
            _ => Fact("actualizado")
        };
    }

    public static string AdditionalRole(string? role, string person, bool removal)
        => Text($"{Named("Rol Laboral adicional", role)} {(removal ? "retirado de" : "asignado a")} {Text(person, 120)}");

    public static string Change(string fact, bool started, bool hasConsequences, string outcome, bool warnings)
        => started ? Suffix(fact, ": revisión de accesos pendiente de completar")
            : !hasConsequences && outcome == "Completed" && !warnings ? Text(fact)
            : !hasConsequences ? Suffix(fact, ": operación " + Ending(outcome, warnings, true, aggregate: true))
            : Suffix(fact, ": revisión de accesos " + Ending(outcome, warnings, true, aggregate: true));

    public static string Temporal(string transition, bool started, bool hasConsequences, string outcome, bool warnings)
        => !hasConsequences && !started && outcome == "Completed" && !warnings ? Suffix(transition, " registrado")
            : !hasConsequences && !started ? Suffix(transition, ": operación " + Ending(outcome, warnings, true, aggregate: true))
            : Suffix(transition, ": revisión de accesos " + (started ? "iniciada" : Ending(outcome, warnings, true, aggregate: true)));

    public static string Synchronization(bool account, bool started, bool hasConsequences, string outcome, bool warnings)
    {
        var label = $"Sincronización de accesos de la {(account ? "Cuenta" : "Identidad")}";
        return !started && !hasConsequences && outcome == "Completed" && !warnings ? label + ": completada"
            : Process(label, null, started, outcome, warnings, partialCancellation: true);
    }

    public static string AccountPlan(bool created, int count, bool finalOnly, bool started, bool hasConsequences,
        string outcome, bool warnings)
    {
        var fact = created ? count > 1 ? "Cuentas creadas" : "Cuenta creada" : count > 1 ? "Cuentas vinculadas" : "Cuenta vinculada";
        if (finalOnly) return outcome == "Completed" && !warnings ? fact
            : Suffix(fact, ": comprobación " + Ending(outcome, warnings, true, aggregate: true));
        return Change(fact, started, hasConsequences, outcome, warnings);
    }

    public static string Ending(string outcome, bool warnings, bool feminine, bool aggregate = false)
    {
        var ended = feminine ? "finalizada" : "finalizado";
        return outcome switch
        {
            "Failed" => ended + " con errores",
            "Rejected" => ended + " con rechazos",
            "Cancelled" when aggregate => ended + " con cancelaciones",
            "Cancelled" => feminine ? "cancelada" : "cancelado",
            _ => warnings ? ended + " con advertencias" : ended
        };
    }

    public static string Process(string label, string? reference, bool started, string outcome = "Completed",
        bool warnings = false, bool feminine = true, bool partialCancellation = false)
        => Reference(label + ": " + (started ? feminine ? "iniciada" : "iniciado"
            : Ending(outcome, warnings, feminine, partialCancellation)), reference);

    public static string Control(string label, string? reference, bool resume, bool feminine, bool child = false)
        => Reference((child ? "Trabajo de " : "") + label + ": "
            + (resume ? "pausa retirada" : !child && feminine ? "pausada" : "pausado"), reference);

    public static string AccessOperation(string? type) => AccessTaskOperationLabels.Access(type) switch
    {
        "Otorgar acceso" or "Otorgar Permiso Técnico" or "Otorgar Rol Técnico" => "Otorgamiento de acceso",
        "Revocar acceso" or "Revocar Permiso Técnico" or "Revocar Rol Técnico" => "Revocación de acceso",
        "Verificar identidad externa" => "Resolución de identidad externa",
        "Crear Cuenta" => "Creación de Cuenta",
        "Sincronizar acceso de la Aplicación" => "Sincronización de accesos de Aplicación",
        "Revocar Permiso Técnico directo" or "Revocar Rol Técnico directo" => "Revocación de acceso directo",
        "Eliminar Cuenta técnica directa" => "Retiro de Cuenta externa",
        "Revisar identidad externa" => "Revisión de identidad externa",
        "Revisar acceso" => "Revisión de acceso",
        "Verificar ausencia para retirar el vínculo" => "Verificación de ausencia de Cuenta",
        "Reconciliar acceso observado" => "Reconciliación de acceso observado",
        _ => "Cambio de acceso"
    };

    public static bool MasculineProcess(string label) => label.StartsWith("Reintento", StringComparison.Ordinal)
        || label.StartsWith("Otorgamiento", StringComparison.Ordinal) || label.StartsWith("Cambio", StringComparison.Ordinal)
        || label.StartsWith("Retiro", StringComparison.Ordinal);

    public static string Operation(string action, string? resource, string outcome, bool warnings = false)
        => Reference((outcome == "Completed" && !warnings ? "Operación completada" : "Operación "
            + Ending(outcome, warnings, true, aggregate: true)) + ": " + Text(action, 220), resource);

    public static string Approval(string action, string? resource, bool? approved = null, int? level = null)
        => Reference((approved.HasValue ? approved.Value ? "Operación aprobada" : "Operación rechazada"
            : level.HasValue ? $"Aprobación requerida (nivel {level})" : "Aprobación requerida") + ": " + Text(action, 220), resource);

    public static string AccessResult(bool verification, string severity, string? action, string? resource)
    {
        var title = verification ? "Verificación de acceso " + (severity switch
            { "Success" => "completada", "Error" => "con errores", "Warning" => "con advertencias", _ => "registrada" })
            : "Ejecución de acceso registrada" + (severity switch { "Error" => " con errores", "Warning" => " con advertencias", _ => "" });
        if (!verification && !string.IsNullOrWhiteSpace(action)) title += ": " + Text(action, 220);
        if (verification)
            return string.IsNullOrWhiteSpace(resource) || Guid.TryParse(resource, out _)
                ? title : Suffix(title, ": " + Text(resource, 300));
        return Reference(title, resource);
    }
}
