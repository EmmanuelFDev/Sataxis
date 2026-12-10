using SATAxis.Application.Certification;

namespace SATAxis.Application.Tests;

internal static class CertificationPdfTestDocument
{
    public static CertificationRunPdfDocument Create(int peopleCount = 1, int accessCount = 2, bool incomplete = true)
    {
        var at = DateTimeOffset.Parse("2026-10-07T18:20:37Z");
        var runId = Guid.NewGuid();
        var results = Enumerable.Range(1, peopleCount).Select(index => new CertificationPersonResult(
            new(index, Guid.NewGuid(), null, $"Persona {index:000} Álvarez", $"LEG-{index:000}", at,
                [new(index, true, 1, "DIR", "Director de Operaciones", [new(1, "COM", "Experiencia de Clientes > Operaciones")])], [], []),
            new(incomplete ? "CoverageIncomplete" : "CertifiedWithoutFindings", accessCount, accessCount, accessCount, 0, 0, !incomplete, accessCount == 0), true)).ToArray();
        var evaluations = results.SelectMany(person => Enumerable.Range(1, accessCount).Select(index => new CertificationEvaluation(
            $"{person.Person.PersonId}|{index}", person.Person.PersonId, null, 1, 1, "TechnicalPermission", index,
            $"PERM-{index:000}", $"Acceso {index:000}", "Compliant", true, true, "Medium", "",
            $"El acceso coincide con lo esperado. Texto completo con acentos, ñ y referencias que deben conservarse. {new string('X', 140)}",
            [], [], PersonName: person.Person.PersonName, EmployeeNumber: person.Person.EmployeeNumber,
            TechnicalPlatformName: "Windows AD", ApplicationName: "Intranet", CertificationItemId: Guid.NewGuid(), ConnectorName: "AD Nova"))).ToArray();
        var overview = new CertificationRunOverview(peopleCount, incomplete ? 0 : peopleCount, 0, incomplete ? peopleCount : 0, 0,
            incomplete ? 0 : peopleCount, evaluations.Length, evaluations.Length, evaluations.Length, 0, 0, 0, 0, 0, 0, 0, 0, 0, incomplete ? 0 : 1, incomplete ? 1 : 0, 0, 0,
            incomplete ? [new CertificationRunIncidentGroup("incidencia-sql", "IncompleteEvidence", "Evidencia incompleta del Conector", null, "SQL Gestión Comercial", "Error", peopleCount, peopleCount, 0, "Revise la conexión SQL y vuelva a certificar.")] : []);
        var summary = new CertificationCampaignRunSummary(runId, Guid.NewGuid(), "Todo · muestra de validación", "CERT-PDF-0001",
            incomplete ? "CompletedWithIncidents" : "Completed", at, at.AddMinutes(1), evaluations.Length, evaluations.Length, 0, 0, 0, 0, 0,
            CertificationEvaluationVersions.Current, incomplete ? "Finalizada con cobertura incompleta." : "Finalizada.", evaluations.Length, EvidenceStatus: incomplete ? "Partial" : "Complete");
        var detail = new CertificationCampaignRunResult(summary, evaluations, [], [], [], PersonResults: results,
            ScopeSelectionSummary: new(["Todas las Personas"], ["Todas las Plataformas"]), Overview: overview);
        var people = results.Select(result => new CertificationPersonAccessDetail(runId, result,
            evaluations.Where(row => row.PersonId == result.Person.PersonId).ToArray(), incomplete
                ? [new CertificationPersonIncident("incidencia-sql", "IncompleteEvidence", "Evidencia incompleta del Conector", "No se pudo acreditar ausencia de otras Cuentas. Revise la conexión SQL y vuelva a certificar.",
                    "Error", true, "Cuenta sin resolver", "SQL Gestión Comercial", ["Gestión Comercial"], 0)] : [])).ToArray();
        var hierarchy = CertificationHierarchyProjection.BuildPdfRows(evaluations, results, [new(1, "AD", "Windows AD", 1, "INT", "Intranet", [])], []);
        return new(CertificationRunPdfDocument.CurrentTemplateVersion, at.AddMinutes(2), "Argentina Standard Time", "America/Argentina/Buenos_Aires", "Usuario de prueba",
            new(detail, people, hierarchy, [], [], true));
    }
}
