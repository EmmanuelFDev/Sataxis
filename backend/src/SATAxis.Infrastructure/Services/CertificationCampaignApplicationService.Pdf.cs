using SATAxis.Application.Auth;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Application.Certification;
using System.Text.Json;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    private const int MaximumPdfRecords = 200_000;

    public async Task<CertificationRunPdfData?> GetPdfDataAsync(Guid runId, CancellationToken cancellationToken = default)
    {
        // El PDF es un documento con capacidad explícita. El límite se aplica
        // mientras se leen sus datos, antes de reunir el documento completo.
        using var budget = ReportReadBudget.Begin();
        using var retained = ReportProjectionRetentionBudget.BeginIfNone();
        var accessible = await FindAccessibleRunAsync(runId, cancellationToken);
        if (accessible is null) return null;
        if (accessible.Value.Run.Status is "Queued" or "Running" or "Idle" || !accessible.Value.Run.FinishedAt.HasValue)
            throw new InvalidOperationException("La Ejecución debe haber terminado antes de exportar su detalle.");

        EnsurePdfScopeCapacity(accessible.Value.Run.ScopeSnapshotJson);
        var detail = await BuildRunResultAsync(accessible.Value.Run, accessible.Value.Campaign, cancellationToken);
        var personResults = detail.PersonResults ?? Array.Empty<CertificationPersonResult>();
        if (detail.Evaluations.Count + personResults.Count > MaximumPdfRecords)
            throw new InvalidOperationException("El detalle supera la capacidad de exportación PDF. No se generó un documento parcial.");
        var evaluationsByPerson = detail.Evaluations.Where(x => x.PersonId.HasValue)
            .GroupBy(x => x.PersonId!.Value).ToDictionary(x => x.Key, x => x.ToArray());
        var people = personResults.Select(person =>
        {
            var all = evaluationsByPerson.GetValueOrDefault(person.Person.PersonId) ?? [];
            return new CertificationPersonAccessDetail(runId, person,
                all.Where(x => CertificationPersonIncidentProjector.IsAccess(x.AccessKind))
                    .Select(x => x with { IncidentId = CertificationPersonIncidentProjector.IncidentId(x, all) }).ToArray(),
                CertificationPersonIncidentProjector.Project(all,
                    CertificationHierarchySnapshotReader.ReadTechnicalApplications(accessible.Value.Run.ScopeSnapshotJson)));
        }).ToArray();
        EnsureCompleteHierarchyCapacity(detail.Evaluations,personResults,
            CertificationHierarchySnapshotReader.ReadTechnicalApplications(accessible.Value.Run.ScopeSnapshotJson),"exportación PDF");
        var hierarchy = CertificationHierarchyProjection.BuildPdfRows(detail.Evaluations, personResults,
            CertificationHierarchySnapshotReader.ReadTechnicalApplications(accessible.Value.Run.ScopeSnapshotJson),
            detail.EvidenceSources ?? []);
        if (hierarchy.Count > MaximumPdfRecords)
            throw new InvalidOperationException("La jerarquía supera la capacidad de exportación PDF. No se generó un documento parcial.");

        var unclassified = new List<CertificationUnclassifiedExternalAccessView>();
        var unclassifiedCount = -1;
        for (var page = 1; ; page++)
        {
            var result = await GetUnclassifiedExternalAccessesAsync(runId, page, 100, cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("No se pudo completar el inventario histórico No catalogado.");
            if (result.TotalCount > MaximumPdfRecords || unclassifiedCount >= 0 && result.TotalCount != unclassifiedCount)
                throw new InvalidOperationException("El inventario No catalogado no pudo exportarse completo.");
            unclassifiedCount = result.TotalCount;
            foreach (var item in result.Items) ReportProjectionRetentionBudget.Charge(item);
            unclassified.AddRange(result.Items);
            if (unclassified.Count > unclassifiedCount)
                throw new InvalidOperationException("El inventario No catalogado devolvió más registros que su total.");
            if (unclassified.Count == unclassifiedCount) break;
            if (result.Items.Count == 0) throw new InvalidOperationException("Faltan registros del inventario No catalogado.");
        }
        if (unclassified.Select(x => x.Id).Distinct(StringComparer.Ordinal).Count() != unclassified.Count)
            throw new InvalidOperationException("El inventario No catalogado contiene registros repetidos.");

        var includesDiscovery = (await ReadCertificationGrantsAsync(cancellationToken)).Contains(AccountPermissions.ReadDiscovery);
        if (includesDiscovery && _accountDiscovery is null)
            throw new InvalidOperationException("No está disponible el detalle de descubrimiento de Cuentas para la exportación.");
        var discovery = new List<CertificationPdfDiscoverySource>();
        if (includesDiscovery && _accountDiscovery is not null)
        {
            foreach (var execution in await _accountDiscovery.ReadRunAsync(runId, cancellationToken))
            {
                ReportProjectionRetentionBudget.Charge(execution);
                var observations = new List<AccountDiscoveryObservationView>();
                var expected = -1;
                for (var page = 1; ; page++)
                {
                    var result = await _accountDiscovery.ReadObservationsAsync(execution.Id, page, 100, cancellationToken);
                    if (result.Total > MaximumPdfRecords || expected >= 0 && expected != result.Total)
                        throw new InvalidOperationException("El descubrimiento de Cuentas no pudo exportarse completo.");
                    expected = result.Total;
                    foreach (var item in result.Items) ReportProjectionRetentionBudget.Charge(item);
                    observations.AddRange(result.Items);
                    if (observations.Count > expected)
                        throw new InvalidOperationException("El descubrimiento de Cuentas devolvió más registros que su total.");
                    if (observations.Count == expected) break;
                    if (result.Items.Count == 0) throw new InvalidOperationException("Faltan observaciones del descubrimiento de Cuentas.");
                }
                if (observations.Select(x => x.Id).Distinct().Count() != observations.Count)
                    throw new InvalidOperationException("El descubrimiento de Cuentas contiene observaciones repetidas.");
                discovery.Add(new CertificationPdfDiscoverySource(execution, observations));
            }
        }
        return new CertificationRunPdfData(detail, people, hierarchy, unclassified, discovery, includesDiscovery);
    }

    private static void EnsureCompleteHierarchyCapacity(IReadOnlyList<CertificationEvaluation> evaluations,
        IReadOnlyList<CertificationPersonResult> people,IReadOnlyList<CertificationHierarchyTechnicalApplication> scope,string surface)
    {
        // También contar ramas derivadas de Ítems cuando la captura no declara
        // Aplicaciones. El límite debe preceder a la expansión del árbol.
        var branches=CertificationHierarchyProjection.DescribeBranches(scope).ToDictionary(branch=>branch.ApplicationKey,StringComparer.Ordinal);
        foreach(var evaluation in evaluations)
            foreach(var target in CertificationHierarchyProjection.EvaluationTargets(evaluation,scope))
                branches.TryAdd(target.Branch.ApplicationKey,target.Branch);
        var applications=Math.Max(1,branches.Count);
        var personCharacters=people.Sum(person=>(long)System.Text.Json.JsonSerializer.Serialize(person.Person).Length);
        var branchCharacters=branches.Values.Sum(branch=>(long)System.Text.Json.JsonSerializer.Serialize(branch).Length);
        if((long)people.Count*applications>MaximumPdfRecords||2*(personCharacters*applications+branchCharacters*people.Count)>16_777_216)
            throw new InvalidOperationException($"El ámbito y sus combinaciones superan la capacidad de {surface}. Use las consultas paginadas o el reporte analítico para un alcance mayor. No se generó una entrega parcial.");
    }

    internal static void EnsurePdfScopeCapacity(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return;
            JsonElement people = default, applications = default;
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (property.Name.Equals("PersonContexts", StringComparison.OrdinalIgnoreCase)) people = property.Value;
                if (property.Name.Equals("TechnicalScopeApplications", StringComparison.OrdinalIgnoreCase)) applications = property.Value;
            }
            if (people.ValueKind != JsonValueKind.Array) return;
            var personCount = people.GetArrayLength(); var appCount = applications.ValueKind == JsonValueKind.Array ? applications.GetArrayLength() : 0;
            long personCharacters = 0, appCharacters = 0;
            foreach (var person in people.EnumerateArray()) personCharacters += person.GetRawText().Length;
            if (applications.ValueKind == JsonValueKind.Array)
                foreach (var app in applications.EnumerateArray()) appCharacters += app.GetRawText().Length;
            var combinations = (long)personCount * Math.Max(1, appCount);
            var expandedBytes = 2 * (personCharacters * Math.Max(1, appCount) + appCharacters * personCount);
            if (combinations > MaximumPdfRecords || expandedBytes > 16_777_216)
                throw new InvalidOperationException("El ámbito y sus combinaciones superan la capacidad de exportación PDF. Reduzca el alcance. No se generó un documento parcial.");
        }
        catch (JsonException) { /* El lector canónico conserva su manejo de instantáneas inválidas. */ }
    }
}
