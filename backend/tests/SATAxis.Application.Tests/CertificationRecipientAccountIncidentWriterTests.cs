using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class CertificationRecipientAccountIncidentWriterTests
{
    [Fact]
    public async Task ReusesOneIncidentForEveryAccessOfTheSameRecipientTarget()
    {
        await using var db = CreateDatabase();
        var evaluations = new[]
        {
            Evaluation(101, "PERM-1", CertificationEvaluationReasonCodes.MissingRecipientAccount, 0),
            Evaluation(102, "PERM-2", CertificationEvaluationReasonCodes.MissingRecipientAccount, 0)
        };

        var first = await CertificationRecipientAccountIncidentWriter.RegisterAsync(
            db, 500, 600, evaluations, DateTimeOffset.UtcNow, CancellationToken.None);
        await db.SaveChangesAsync();
        var second = await CertificationRecipientAccountIncidentWriter.RegisterAsync(
            db, 500, 600, evaluations, DateTimeOffset.UtcNow, CancellationToken.None);
        await db.SaveChangesAsync();

        var deviation = Assert.Single(await db.AccessDeviations.ToListAsync());
        Assert.Equal("CTA-REC-10-40-SIN", deviation.DeviationNumber);
        Assert.Equal(AccessDeviationTypes.MissingRecipientAccount, deviation.DeviationType);
        Assert.Equal(AccessDeviationStatuses.Open, deviation.Status);
        Assert.All(first, evaluation => Assert.Equal(deviation.PublicId, evaluation.RecipientResolution?.RelatedDeviationId));
        Assert.All(second, evaluation => Assert.Equal(deviation.PublicId, evaluation.RecipientResolution?.RelatedDeviationId));
        var items = CertificationItemBuilder.Build(
            500,
            new CertificationCampaignRun
            {
                Id = 700,
                PublicId = Guid.NewGuid(),
                EvaluationVersion = CertificationEvaluationVersions.Current
            },
            first,
            DateTimeOffset.UtcNow);
        Assert.All(items, item => Assert.Equal(
                deviation.PublicId,
                CertificationAccessEvaluationEvidenceReader.ReadRecipientResolution(
                    item.AccessEvaluationEvidenceJson)?.RelatedDeviationId));
        Assert.Empty(await db.AccessRemediationTasks.ToListAsync());
    }

    [Fact]
    public async Task ChangedRecipientConditionClosesThePreviousIncident()
    {
        await using var db = CreateDatabase();
        var missing = new[]
        {
            Evaluation(101, "PERM-1", CertificationEvaluationReasonCodes.MissingRecipientAccount, 0)
        };
        await CertificationRecipientAccountIncidentWriter.RegisterAsync(
            db, 500, 600, missing, DateTimeOffset.UtcNow, CancellationToken.None);
        await db.SaveChangesAsync();
        var ambiguous = new[]
        {
            Evaluation(101, "PERM-1", CertificationEvaluationReasonCodes.AmbiguousRecipientAccount, 2)
        };

        await CertificationRecipientAccountIncidentWriter.RegisterAsync(
            db, 500, 600, ambiguous, DateTimeOffset.UtcNow, CancellationToken.None);
        await db.SaveChangesAsync();

        var deviations = await db.AccessDeviations.OrderBy(value => value.DeviationNumber).ToListAsync();
        Assert.Equal(2, deviations.Count);
        Assert.Equal(AccessDeviationStatuses.Closed, deviations.Single(value => value.DeviationType == AccessDeviationTypes.MissingRecipientAccount).Status);
        Assert.Equal(AccessDeviationStatuses.Open, deviations.Single(value => value.DeviationType == AccessDeviationTypes.AmbiguousRecipientAccount).Status);
    }

    private static CertificationEvaluation Evaluation(
        long accessId,
        string accessCode,
        string reasonCode,
        int candidateCount
    )
    {
        var resolutionStatus = reasonCode == CertificationEvaluationReasonCodes.AmbiguousRecipientAccount
            ? CertificationRecipientResolutionStatuses.Ambiguous
            : CertificationRecipientResolutionStatuses.Missing;
        var resolution = new CertificationRecipientResolutionSnapshot(
            resolutionStatus,
            reasonCode,
            Guid.NewGuid(),
            "APP",
            "Aplicación",
            Guid.NewGuid(),
            "CON",
            "Conector",
            candidateCount,
            null,
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            BusinessApplicationConnectorInternalId: 40);
        return new CertificationEvaluation(
            $"10|no-account|30|20|TechnicalPermission|{accessId}",
            10,
            null,
            20,
            30,
            CertificationAccessKinds.TechnicalPermission,
            accessId,
            accessCode,
            accessCode,
            CertificationAccessComparisonResults.NotEvaluable,
            true,
            false,
            "Medium",
            "ResolveRecipientAccount",
            "No pudo resolverse la Cuenta receptora.",
            [new CertificationAccessSource("DirectAssignment", 1, "Asignación", "Asignación", "Acceso esperado", CertificationExpectedStates.Required)],
            Array.Empty<CertificationObservedSource>(),
            true,
            EvaluationReasonCode: reasonCode,
            RecipientResolution: resolution);
    }

    private static SataxisDbContext CreateDatabase()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("certification-recipient-incident-" + Guid.NewGuid().ToString("N"))
            .Options;
        var db = new SataxisDbContext(options);
        db.Database.EnsureCreated();
        return db;
    }
}
