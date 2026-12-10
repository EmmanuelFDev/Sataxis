using SATAxis.Application.Certification;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class CertificationRecurrenceSchemaContractTests
{
    [Fact]
    public void InitialSchemaContainsTheCompleteRecurrenceShapeWithoutAnIncrementalMigration()
    {
        var root = FindRepositoryRoot();
        var migrations = Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Migrations");
        var initialMigration = File.ReadAllText(Path.Combine(migrations, "20260731003703_SchemaChange001.cs"));
        var snapshot = File.ReadAllText(Path.Combine(migrations, "SataxisDbContextModelSnapshot.cs"));

        foreach (var column in new[]
        {
            "RecurrenceFrequency",
            "RecurrenceWeekDay",
            "RecurrenceDayMode",
            "RecurrenceDayOfMonth",
            "RecurrenceWeekOrdinal",
            "RecurrenceMonthInterval",
            "RecurrenceMonth",
            "RecurrenceStartLocal",
            "RecurrenceEndLocalDate",
            "RecurrenceMaxOccurrences",
            "RecurrenceRevision",
            "RecurrenceGeneratedOccurrences",
            "RecurrenceStatus",
            "NextOccurrenceAt",
            "ScheduledOccurrenceAt",
            "CompanyIdSnapshot",
            "OwnerPersonIdSnapshot",
            "RecurrenceCronExpressionSnapshot",
            "SystemTimeZoneIdSnapshot",
            "VerifiedBySysUserId",
            "VerifiedAt",
            "VerificationComment"
        })
        {
            Assert.Contains(column, initialMigration, StringComparison.Ordinal);
            Assert.Contains(column, snapshot, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("RecurrenceTimeZone", initialMigration, StringComparison.Ordinal);
        Assert.DoesNotContain("RecurrenceTimeZone", snapshot, StringComparison.Ordinal);
        Assert.DoesNotContain("RecurrenceDueDays", initialMigration, StringComparison.Ordinal);
        Assert.DoesNotContain("DueDateSnapshot", initialMigration, StringComparison.Ordinal);
        Assert.DoesNotContain("CertificationItemDecision", initialMigration, StringComparison.Ordinal);
        Assert.DoesNotContain("CertificationItemDelegation", initialMigration, StringComparison.Ordinal);
        Assert.DoesNotContain("CertificationCampaignProgressSnapshot", initialMigration, StringComparison.Ordinal);
        Assert.Contains("IX_CertificationCampaign_RecurrenceStatus_NextOccurrenceAt", initialMigration, StringComparison.Ordinal);
        Assert.Contains("IX_CertificationCampaignRun_CertificationCampaignId_RecurrenceRevision_ScheduledOccurrenceAt", initialMigration, StringComparison.Ordinal);
        var incremental = File.ReadAllText(Path.Combine(migrations, "20261205051925_SchemaChange002.cs"));
        Assert.DoesNotContain("Recurrence", incremental, StringComparison.Ordinal);
        Assert.DoesNotContain("CertificationCampaign", incremental, StringComparison.Ordinal);
    }

    [Fact]
    public void RecurrenceDoesNotReintroduceReminderEscalationOrAnewEvaluationVersion()
    {
        var root = FindRepositoryRoot();
        var campaignSource = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Domain", "Entities", "Certification", "CertificationCampaign.cs"));
        var migrationSource = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Migrations", "20260731003703_SchemaChange001.cs"));

        Assert.DoesNotContain("ReminderPolicy", campaignSource, StringComparison.Ordinal);
        Assert.DoesNotContain("EscalationPolicy", campaignSource, StringComparison.Ordinal);
        Assert.DoesNotContain("ReminderPolicy", migrationSource, StringComparison.Ordinal);
        Assert.DoesNotContain("EscalationPolicy", migrationSource, StringComparison.Ordinal);
        Assert.Equal("certification-evaluation-v2", CertificationEvaluationVersions.Current);
    }

    private static string FindRepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (Directory.Exists(Path.Combine(current.FullName, "backend"))
                && Directory.Exists(Path.Combine(current.FullName, "frontend")))
                return current.FullName;
            current = current.Parent;
        }

        throw new InvalidOperationException("No se encontró la raíz del repositorio SATAxis.");
    }
}
