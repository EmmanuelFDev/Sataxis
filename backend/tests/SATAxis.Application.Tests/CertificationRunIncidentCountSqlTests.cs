using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class CertificationRunIncidentCountSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task GroupRepresentativeUsesCanonicalCauseOrderWhenHistoricalConnectorLabelsDiffer()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext();
        var campaign = new CertificationCampaign { Code = "GROUP-LABEL", Name = "Etiqueta histórica" };
        var person = new Person { EmployeeNumber = "GROUP-P", FirstName = "Persona" };
        var platform = new TechnicalPlatform { Code = "GROUP-PL", Name = "Plataforma" };
        setup.AddRange(campaign, person, platform); await setup.SaveChangesAsync();
        var accounts = new[] { new Account { Username = "zeta", TechnicalPlatformId = platform.Id },
            new Account { Username = "alfa", TechnicalPlatformId = platform.Id } };
        var run = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "GROUP-LABEL-1" };
        setup.AddRange(accounts); setup.Add(run); await setup.SaveChangesAsync();
        CertificationEvaluation Evaluation(int index, Guid connector) => new("group-" + index, person.Id, accounts[index].Id,
            platform.Id, null, "TechnicalPermission", null, "PERM-" + index, "Permiso", "NotEvaluable", true, false,
            "", "", "", [], [], EvaluationReasonCode: "HistoricalReason",
            RecipientResolution: new CertificationRecipientResolutionSnapshot("Resolved", "", Guid.NewGuid(), "", "",
                connector, "C", index == 0 ? "Zeta histórico" : "Alfa histórico", 1, Guid.NewGuid(), accounts[index].Username,
                "", "", "", ""));
        // Forzar el contraejemplo: el hash pondría primero a Zeta; el productor
        // canónico elige Alfa por la etiqueta de la causa, antes de mirar el ID.
        Guid connectorId;
        CertificationEvaluation[] evaluations;
        do
        {
            connectorId = Guid.NewGuid(); evaluations = [Evaluation(0, connectorId), Evaluation(1, connectorId)];
        } while (StringComparer.Ordinal.Compare(CertificationPersonIncidentProjector.IncidentId(evaluations[0]),
                     CertificationPersonIncidentProjector.IncidentId(evaluations[1])) >= 0);
        var items = evaluations.Select((value, index) => new CertificationItem
        {
            CertificationCampaignId = campaign.Id, CertificationCampaignRunId = run.Id, SequenceNumber = index + 1,
            CanonicalAccessKey = value.CanonicalKey, PersonId = person.Id, AccountId = accounts[index].Id,
            TechnicalPlatformId = platform.Id, AccessKind = value.AccessKind, AccessCode = value.AccessCode,
            AccessComparisonResult = value.AccessComparisonResult, IsExpectedAccess = true,
            AccessEvaluationEvidenceJson = JsonSerializer.Serialize(new { evaluationReasonCode = value.EvaluationReasonCode,
                recipientResolution = value.RecipientResolution })
        }).ToArray();
        setup.AddRange(items); await setup.SaveChangesAsync();
        await using var db = fixture.CreateContext();
        var service = new CertificationCampaignApplicationService(db, null!, null!, null!, null!, PartialUpdateSqlFixture.CurrentUser());
        var old = await service.GetRunAsync(run.PublicId); Assert.NotNull(old);
        Assert.Equal("Alfa histórico", Assert.Single(old.Overview!.IncidentGroups).ConnectorName);
        var page = await service.GetRunIncidentGroupsAsync(run.PublicId);
        Assert.Equal(JsonSerializer.Serialize(old.Overview.IncidentGroups), JsonSerializer.Serialize(page!.Items));
        Assert.Equal(2, page.IncidentCount);
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task ListingConsolidatesCausalIncidentsAcrossWindowsWithoutLoadingAllItemsOfOnePerson()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext();
        var campaign = new CertificationCampaign { Code = "CAUSAS-SQL", Name = "Causas congeladas" };
        var people = Enumerable.Range(1, 3).Select(index => new Person
            { EmployeeNumber = "CAUSA-" + index, FirstName = "Persona", LastName = index.ToString() }).ToArray();
        setup.Add(campaign); setup.AddRange(people); await setup.SaveChangesAsync();
        var first = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "CAUSAS-1",
            Status = CertificationCampaignRunStatuses.PendingVerification, StartedAt = DateTimeOffset.UtcNow.AddMinutes(-1) };
        var second = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "CAUSAS-2",
            Status = CertificationCampaignRunStatuses.PendingVerification, StartedAt = DateTimeOffset.UtcNow.AddMinutes(-2) };
        setup.AddRange(first, second); await setup.SaveChangesAsync();
        var connector = Guid.NewGuid(); var otherConnector = Guid.NewGuid();
        var recipient = new CertificationRecipientResolutionSnapshot("Resolved", "", Guid.NewGuid(), "APP", "Aplicación histórica",
            connector, "C", "Conector histórico", 1, Guid.NewGuid(), "cuenta-historica", "NotFound", "", "SID", "ámbito")
            with { RelatedDeviationId = Guid.NewGuid() };
        var appA = new BusinessApplication { Code = "CAUSA-A", Name = "Gestión" };
        var appB = new BusinessApplication { Code = "CAUSA-B", Name = "gestión" };
        setup.AddRange(appA, appB); await setup.SaveChangesAsync();
        var items = new List<CertificationItem>(); var sequence = 0;
        CertificationItem Add(long? personId, string reason, string kind = "TechnicalPermission", string result = "NotEvaluable",
            bool expected = true, CertificationRecipientResolutionSnapshot? target = null, string? code = null, bool wide = false, bool olderRun = false)
        {
            var item = new CertificationItem { CertificationCampaignId = campaign.Id,
                CertificationCampaignRunId = olderRun ? second.Id : first.Id, SequenceNumber = ++sequence,
                CanonicalAccessKey = "causa-" + sequence, PersonId = personId, AccessKind = kind,
                AccessCode = code ?? "PERMISO", AccessComparisonResult = result, IsExpectedAccess = expected,
                AccessEvaluationEvidenceJson = JsonSerializer.Serialize(new { eVaLuAtIoNrEaSoNcOdE = reason,
                    recipientResolution = target, connectorName = "Conector histórico", unused = wide ? new string('x', 40_000) : "" }) };
            items.Add(item); return item;
        }
        // Más de una ventana y más de 16 MiB, todos de la misma Persona: no basta paginar Personas.
        for (var index = 0; index < 650; index++)
            Add(people[0].Id, "ExternalAccountAbsent", target: recipient, wide: true).BusinessApplicationId = index % 2 == 0 ? appB.Id : appA.Id;
        Add(people[0].Id, "AccountDiscoveryMissingExternalAccount", "AccountDiscovery", code: $"DISCOVERY_{connector:N}");
        Add(people[1].Id, "AccountDiscoveryIncomplete", "AccountDiscovery", code: $"DISCOVERY_{connector:N}");
        for (var index = 0; index < 3; index++) Add(people[1].Id, "MissingSourceEvidence", target: recipient);
        Add(people[1].Id, "MissingSourceEvidence", target: recipient with { ConnectorId = otherConnector });
        Add(people[1].Id, "AccountDiscoveryIncomplete", "AccountDiscovery", code: $"DISCOVERY_{otherConnector:N}".ToUpperInvariant());
        Add(people[2].Id, "ExternalAccountAbsent", target: recipient);
        Add(people[2].Id, "MissingSourceEvidence", target: recipient);
        Add(people[2].Id, "AccountDiscoveryMissingExternalAccount", "AccountDiscovery", code: $"DISCOVERY_{connector:N}");
        Add(null, "MissingSourceEvidence", "AccountDiscovery", code: $"DISCOVERY_{connector:N}");
        Add(null, "MissingSourceEvidence", "AccountDiscovery", code: $"DISCOVERY_{otherConnector:N}");
        Add(people[0].Id, "", result: "Missing"); // Hallazgo: no es incidencia por sí solo.
        Add(people[0].Id, "", kind: "PlatformAccount", result: "Excess");
        Add(people[0].Id, "", result: "Compliant");
        Add(people[0].Id, "", result: "NotApplicable");
        Add(people[2].Id, "missingSourceEvidence", kind: "technicalPermission", target: recipient);
        Add(people[0].Id, "MissingSourceEvidence", target: recipient, olderRun: true);
        Add(people[0].Id, "MissingRecipientAccount").IsDeleted = true;
        setup.AddRange(items); await setup.SaveChangesAsync();
        var expectedCounts = items.Where(item => !item.IsDeleted && item.AccessComparisonResult is not ("Compliant" or "NotApplicable"))
            .GroupBy(item => item.CertificationCampaignRunId).ToDictionary(group => group.Key,
                group => group.GroupBy(item => item.PersonId).Sum(person => CertificationPersonIncidentProjector
                    .Project(person.OrderBy(item => item.Id).Select(CertificationEvaluationProjector.Project).ToArray()).Count));
        Assert.Equal(8, expectedCounts[first.Id]); Assert.Equal(1, expectedCounts[second.Id]);
        // Obtener el oráculo de presentación sin pedir al lector completo anterior
        // una evidencia que deliberadamente supera su presupuesto de capacidad.
        await setup.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE sataxis.CertificationItem SET AccessEvaluationEvidenceJson=JSON_MODIFY(AccessEvaluationEvidenceJson,'$.unused',N'')
            WHERE CertificationCampaignRunId={first.Id};
            """);
        await using var db = fixture.CreateContext();
        var service = new CertificationCampaignApplicationService(db, null!, null!, null!, null!, PartialUpdateSqlFixture.CurrentUser());
        var legacy = await service.GetRunAsync(first.PublicId);
        Assert.NotNull(legacy);
        Assert.NotNull(legacy.Incidents);
        await setup.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE sataxis.CertificationItem SET AccessEvaluationEvidenceJson=
                JSON_MODIFY(AccessEvaluationEvidenceJson,'$.unused',REPLICATE(CAST(N'x' AS nvarchar(max)),40000))
            WHERE CertificationCampaignRunId={first.Id} AND SequenceNumber BETWEEN 1 AND 650;
            """);
        var page = await service.ListRunsAsync(pageSize: 1, sortBy: "startedAt", sortDir: "desc");
        Assert.Equal(2, page.TotalCount);
        Assert.Equal(first.PublicId, Assert.Single(page.Items).Id);
        Assert.Equal(expectedCounts[first.Id], page.Items[0].IncidentCount);
        var last = await service.ListRunsAsync(page: 2, pageSize: 1, sortBy: "startedAt", sortDir: "desc");
        Assert.Equal(second.PublicId, Assert.Single(last.Items).Id);
        Assert.Equal(expectedCounts[second.Id], last.Items[0].IncidentCount);
        var together = await service.ListRunsAsync(pageSize: 100);
        Assert.Equal(expectedCounts[first.Id], together.Items.Single(run => run.Id == first.PublicId).IncidentCount);
        Assert.Equal(expectedCounts[second.Id], together.Items.Single(run => run.Id == second.PublicId).IncidentCount);
        var incidents = await service.GetRunIncidentsAsync(first.PublicId, new(PageSize: 100));
        Assert.NotNull(incidents);
        Assert.Equal(legacy.Incidents.Count, incidents.Total);
        Assert.Equal(legacy.Incidents.Select(row => row.Id), incidents.Items.Select(row => row.Id));
        foreach (var actual in incidents.Items)
        {
            var expected = Assert.Single(legacy.Incidents, row => row.Id == actual.Id);
            Assert.Equal(expected.PersonId, actual.PersonId);
            Assert.Equal(expected.PersonName, actual.PersonName);
            Assert.Equal(expected.EmployeeNumber, actual.EmployeeNumber);
            Assert.Equal(expected.NextStep, actual.NextStep);
            Assert.Equal(JsonSerializer.Serialize(expected.Incident), JsonSerializer.Serialize(actual.Incident));
            Assert.Equal(expected.ItemIds.Count, actual.RelatedItemCount);
            Assert.Equal(expected.RelatedDeviationIds.Count, actual.RelatedDeviationCount);
            Assert.Contains(actual.RootItemId, expected.ItemIds);
        }
        var incidentPage = await service.GetRunIncidentsAsync(first.PublicId, new(Page: 999, PageSize: 3));
        Assert.Equal(3, incidentPage!.Page);
        Assert.Equal(legacy.Incidents.Skip(6).Select(row => row.Id), incidentPage.Items.Select(row => row.Id));
        var affected = await service.GetRunIncidentsAsync(first.PublicId, new(PageSize: 100, AccessFilter: "with-accesses", SortBy: "affected", SortDir: "desc"));
        Assert.Equal(incidents.Items.Count(row => row.Incident.AffectedAccessCount > 0), affected!.Total);
        Assert.Equal(affected.Items.OrderByDescending(row => row.Incident.AffectedAccessCount).Select(row => row.Incident.AffectedAccessCount),
            affected.Items.Select(row => row.Incident.AffectedAccessCount));
        var empty = await service.GetRunIncidentsAsync(first.PublicId, new(Search: "No coincide ninguna causa"));
        Assert.Equal(0, empty!.Total); Assert.Empty(empty.Items);
        Assert.Equal(incidents.Counts, empty.Counts);
        Assert.Null(await service.GetRunIncidentsAsync(Guid.NewGuid(), new()));
        var selectedCause=incidents.Items.First(row=>row.RelatedDeviationCount>0);
        var related=await service.GetRunIncidentDeviationsAsync(first.PublicId,selectedCause.RootItemId,selectedCause.Id,999,1);
        Assert.NotNull(related);
        Assert.Equal(selectedCause.RelatedDeviationCount,related.Total);
        Assert.Equal(1,related.Page);
        Assert.Equal(legacy.Incidents.Single(row=>row.Id==selectedCause.Id).RelatedDeviationIds.Order(),related.Items.Order());
        Assert.Null(await service.GetRunIncidentDeviationsAsync(second.PublicId,selectedCause.RootItemId,selectedCause.Id));
        var accesses=await service.GetRunIncidentAccessesAsync(first.PublicId,selectedCause.RootItemId,selectedCause.Id,
            new(Page:999,PageSize:100,ResultFilter:"not-evaluable"));
        Assert.NotNull(accesses);
        var originalCause=legacy.Incidents.Single(row=>row.Id==selectedCause.Id);
        var originalAccesses=legacy.Evaluations.Where(row=>row.CertificationItemId.HasValue
            && originalCause.ItemIds.Contains(row.CertificationItemId.Value)
            && CertificationPersonIncidentProjector.IsAccess(row.AccessKind)).ToArray();
        Assert.Equal(originalAccesses.Length,accesses.UnfilteredTotal);
        Assert.Equal(originalAccesses.Length,accesses.Total);
        Assert.Equal(originalAccesses.Skip((accesses.Page-1)*100).Select(row=>row.CertificationItemId),
            accesses.Items.Select(row=>row.CertificationItemId));
        Assert.Null(await service.GetRunIncidentAccessesAsync(second.PublicId,selectedCause.RootItemId,selectedCause.Id,new()));
        var noMatch=await service.GetRunIncidentAccessesAsync(first.PublicId,selectedCause.RootItemId,selectedCause.Id,
            new(Search:"No coincide ningún acceso"));
        Assert.Equal(0,noMatch!.Total); Assert.Equal(originalAccesses.Length,noMatch.UnfilteredTotal);
        var groups=await service.GetRunIncidentGroupsAsync(first.PublicId,pageSize:100);
        Assert.NotNull(groups);
        Assert.Equal(JsonSerializer.Serialize(legacy.Overview!.IncidentGroups),JsonSerializer.Serialize(groups.Items));
        Assert.Equal(legacy.Overview.IncidentGroups.Sum(group=>group.IncidentCount),groups.IncidentCount);
        var connectorCounts=legacy.Overview.IncidentGroups.Where(group=>group.ConnectorId.HasValue)
            .GroupBy(group=>group.ConnectorId!.Value).ToDictionary(group=>group.Key,group=>group.Sum(item=>item.IncidentCount));
        Assert.Equal(connectorCounts.OrderBy(item=>item.Key),groups.ConnectorIncidentCounts!.OrderBy(item=>item.Key));
        var groupLastPage=await service.GetRunIncidentGroupsAsync(first.PublicId,999,2);
        Assert.Equal(legacy.Overview.IncidentGroups.Skip((groupLastPage!.Page-1)*2).Select(group=>group.Id),
            groupLastPage.Items.Select(group=>group.Id));
        Assert.Equal(connectorCounts.OrderBy(item=>item.Key),groupLastPage.ConnectorIncidentCounts!.OrderBy(item=>item.Key));
        Assert.Null(await service.GetRunIncidentGroupsAsync(Guid.NewGuid()));
        Assert.Empty(db.ChangeTracker.Entries());
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.ListRunsAsync(cancellationToken: cancelled.Token));
    }
}
