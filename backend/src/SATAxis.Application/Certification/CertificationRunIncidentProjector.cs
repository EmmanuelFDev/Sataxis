namespace SATAxis.Application.Certification;

public static class CertificationRunIncidentProjector
{
    public static IReadOnlyList<CertificationRunIncident> Project(
        IReadOnlyList<CertificationEvaluation> evaluations,
        IReadOnlyList<CertificationPersonResult> people,
        IReadOnlyList<CertificationAccessDeviationView>? deviations = null,
        IReadOnlyList<CertificationHierarchyTechnicalApplication>? scopeApplications = null)
    {
        var contexts = people.ToDictionary(person => person.Person.PersonId, person => person.Person);
        return evaluations.GroupBy(item => item.PersonId).SelectMany(group =>
        {
            var items = group.ToArray();
            var context = group.Key.HasValue ? contexts.GetValueOrDefault(group.Key.Value) : null;
            var related = items.Select(item => new
            {
                Item = item,
                IncidentId = CertificationPersonIncidentProjector.IncidentId(item, items)
            }).ToLookup(row => row.IncidentId);
            return CertificationPersonIncidentProjector.Project(items, scopeApplications).Select(incident =>
                new CertificationRunIncident(context?.PersonPublicId,
                    context?.PersonName ?? items[0].PersonName,
                    context?.EmployeeNumber ?? items[0].EmployeeNumber,
                    incident, NextStep(incident.ReasonCode),
                    related[incident.Id].Where(row => row.Item.CertificationItemId.HasValue)
                        .Select(row => row.Item.CertificationItemId!.Value).Distinct().ToArray(),
                    related[incident.Id].Where(row => row.Item.RecipientResolution?.RelatedDeviationId != null)
                        .Select(row => row.Item.RecipientResolution!.RelatedDeviationId!.Value)
                        .Concat((deviations ?? []).Where(deviation => related[incident.Id]
                            .Any(row => row.Item.CertificationItemId == deviation.ItemId)).Select(deviation => deviation.Id))
                        .Distinct().ToArray()));
        }).OrderBy(row => row.PersonName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(row => row.Incident.ConnectorName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(row => row.Id, StringComparer.Ordinal).ToArray();
    }

    public static string NextStep(string reason) => reason switch
    {
        CertificationEvaluationReasonCodes.ExternalAccountAbsent => "Resolver la Cuenta externa receptora y obtener nueva evidencia antes de asignar permisos.",
        CertificationEvaluationReasonCodes.MissingRecipientAccount => "Definir la Cuenta receptora de la Aplicación y volver a certificar.",
        CertificationEvaluationReasonCodes.AmbiguousRecipientAccount => "Resolver la selección de Cuenta receptora y volver a certificar.",
        CertificationEvaluationReasonCodes.MissingApplicationConnector => "Revisar la vinculación de la Aplicación con su Conector y volver a certificar.",
        CertificationEvaluationReasonCodes.UnverifiedExternalIdentity => "Verificar la identidad externa exacta de la Cuenta y obtener nueva evidencia.",
        CertificationEvaluationReasonCodes.ExternalAccountNotIdentified => "Verificar la Cuenta receptora y el ámbito del Conector, identificar la Cuenta externa y volver a certificar sus accesos.",
        _ when reason.StartsWith("AccountDiscovery", StringComparison.Ordinal) => "Consultar las incidencias de las Identidades afectadas, revisar el descubrimiento de Cuentas y obtener nueva evidencia del Conector.",
        CertificationEvaluationReasonCodes.MissingSourceEvidence => "Consultar la evidencia del Conector y las incidencias de las Identidades afectadas; corregir la causa y obtener una nueva captura.",
        _ => "Consultar el detalle de las Identidades afectadas y revisar la Cuenta y la evidencia del Conector antes de decidir cambios de acceso."
    };
}
