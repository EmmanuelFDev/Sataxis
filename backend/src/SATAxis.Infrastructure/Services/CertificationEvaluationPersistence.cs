using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Services;

internal sealed class CertificationEvaluationPersistence
{
    private readonly SataxisDbContext _db;

    internal CertificationEvaluationPersistence(
        SataxisDbContext db
    )
    {
        _db = db;
    }

    internal async Task<CertificationEvaluationPersistenceResult> PersistAsync(
        long campaignId,
        CertificationCampaignRun run,
        IReadOnlyList<CertificationEvaluation> evaluations,
        long certifierSysUserId,
        DateTimeOffset evaluatedAt,
        CancellationToken cancellationToken
    )
    {
        var persistedEvaluations = await CertificationRecipientAccountIncidentWriter.RegisterAsync(
            _db,
            campaignId,
            certifierSysUserId,
            evaluations,
            evaluatedAt,
            cancellationToken);
        var items = CertificationItemBuilder.Build(
            campaignId,
            run,
            persistedEvaluations,
            evaluatedAt);

        _db.CertificationItems.AddRange(items);
        await _db.SaveChangesAsync(cancellationToken);

        var deviations = CertificationAccessDeviationBuilder.Build(
            campaignId,
            certifierSysUserId,
            persistedEvaluations,
            items);

        if (deviations.Count > 0)
        {
            _db.AccessDeviations.AddRange(deviations);
            await _db.SaveChangesAsync(cancellationToken);
        }

        return new CertificationEvaluationPersistenceResult(
            items,
            deviations);
    }
}
