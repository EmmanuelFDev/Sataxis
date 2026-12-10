using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Services;

internal static class AccountDiscoveryEvidencePackageWriter
{
    internal static async Task AddAsync(SataxisDbContext db, long packageId, long runId,
        ICollection<CertificationEvidencePackageItem> items, CancellationToken ct)
    {
        var executions = await db.AccountDiscoveryExecutions.AsNoTracking()
            .Where(x => x.CertificationCampaignRunId == runId).OrderBy(x => x.Id).ToArrayAsync(ct);
        var executionIds = executions.Select(x => x.Id).ToArray();
        var observations = await db.AccountDiscoveryObservations.AsNoTracking()
            .Where(x => executionIds.Contains(x.AccountDiscoveryExecutionId)).OrderBy(x => x.Id).ToArrayAsync(ct);
        var decisionIds = observations.Where(x => x.AccountOwnershipResolutionId.HasValue).Select(x => x.AccountOwnershipResolutionId!.Value).ToArray();
        var decisions = await db.AccountOwnershipResolutions.IgnoreQueryFilters().AsNoTracking()
            .Where(x => decisionIds.Contains(x.Id)).OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.PublicId, x.PersonId, x.DecidedBySysUserId, x.DecidedAt, x.Reason, x.DependencyRevision }).ToArrayAsync(ct);
        foreach (var execution in executions)
        {
            var own = observations.Where(x => x.AccountDiscoveryExecutionId == execution.Id).ToArray();
            var content = JsonSerializer.Serialize(new
            {
                execution = execution.PublicId, execution.ConnectorId, execution.Status, execution.Error, execution.InheritedExecutionId,
                policy = JsonSerializer.Deserialize<JsonElement>(execution.PolicySnapshotJson),
                inputs = JsonSerializer.Deserialize<JsonElement>(execution.PersonInputsJson),
                coverage = JsonSerializer.Deserialize<JsonElement>(execution.PersonCoverageJson),
                execution.SourceRevision, execution.ExternalScope, execution.ExternalAccountIdType,
                execution.StartedAt, execution.FinishedAt, execution.EnumerationComplete,
                execution.EnumeratedCount, execution.ComparedCount, execution.BatchCount, execution.ElapsedMilliseconds,
                observations = own.Select(x => new { x.PublicId, x.ExternalAccountId, x.AccountName, x.Status, x.Message,
                    candidates = JsonSerializer.Deserialize<Guid[]>(x.CandidatePersonIdsJson), x.DependencyRevision,
                    x.PersonId, x.AccountId, x.AccountIdentityRevision, x.AccountOwnershipResolutionId }),
                resolutions = decisions.Where(x => own.Any(y => y.AccountOwnershipResolutionId == x.Id))
            });
            CertificationEvidencePackageContentBuilder.AddItem(items, packageId, "AccountDiscoveryEvidence", execution.Id,
                "Política, entradas y cobertura de descubrimiento de Cuentas", content);
        }
    }

}
