using Xunit;

namespace SATAxis.Application.Tests;

public sealed class ConsolidatedSchemaExecutionContractTests
{
    [Fact]
    public void ConsolidatedMigrationContainsFinalSchemaWithoutLegacyRepairSql()
    {
        var root = FindRepositoryRoot();
        var migrationRoot = Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Migrations");
        var migration = File.ReadAllText(Path.Combine(
            migrationRoot,
            "20260731003703_SchemaChange001.cs"));
        var rawSql = File.ReadAllText(Path.Combine(
            migrationRoot,
            "20260731003703_SchemaChange001.RawSql.cs"));

        Assert.Contains("migrationBuilder.CreateTable", migration, StringComparison.Ordinal);
        Assert.DoesNotContain("AgileDisciplines", migration, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("AgileDisciplines", rawSql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DisciplineId", migration, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("name: \"AgileRole\"", migration, StringComparison.Ordinal);
        Assert.DoesNotContain("CREATE TABLE sataxis.AgileRole", rawSql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("name: \"AgileStructureRoleTechnicalRole\"", migration, StringComparison.Ordinal);
        Assert.DoesNotContain("CREATE TABLE sataxis.AgileStructureRoleTechnicalRole", rawSql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("name: \"AgileStructureRoleTechnicalPermission\"", migration, StringComparison.Ordinal);
        Assert.DoesNotContain("CREATE TABLE sataxis.AgileStructureRoleTechnicalPermission", rawSql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("IF OBJECT_ID", rawSql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("COL_LENGTH", rawSql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ALTER TABLE", rawSql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("UPDATE ", rawSql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DELETE ", rawSql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("MERGE ", rawSql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CertificationCampaignCreationRequestColumnLivesInItsOwnTable()
    {
        var root = FindRepositoryRoot();
        var migration = File.ReadAllText(Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Migrations",
            "20260731003703_SchemaChange001.cs"));

        var campaignStart = migration.IndexOf("name: \"CertificationCampaign\"", StringComparison.Ordinal);
        var campaignEnd = migration.IndexOf("constraints: table =>", campaignStart, StringComparison.Ordinal);
        var resourceStart = migration.IndexOf("name: \"TechnicalAccessResource\"", StringComparison.Ordinal);
        var resourceEnd = migration.IndexOf("constraints: table =>", resourceStart, StringComparison.Ordinal);

        Assert.True(campaignStart >= 0 && campaignEnd > campaignStart);
        Assert.True(resourceStart >= 0 && resourceEnd > resourceStart);
        Assert.Contains(
            "CreationRequestId = table.Column<Guid>",
            migration[campaignStart..campaignEnd],
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "CreationRequestId",
            migration[resourceStart..resourceEnd],
            StringComparison.Ordinal);
    }

    [Fact]
    public void InfrastructureDoesNotUseEfCompositeFormattingForLiteralNonQuerySql()
    {
        var root = FindRepositoryRoot();
        var infrastructureRoot = Path.Combine(root, "backend", "src", "SATAxis.Infrastructure");

        foreach (var path in Directory.EnumerateFiles(infrastructureRoot, "*.cs", SearchOption.AllDirectories))
        {
            if (path.Contains(
                    $"{Path.DirectorySeparatorChar}Migrations{Path.DirectorySeparatorChar}",
                    StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var source = File.ReadAllText(path);
            Assert.DoesNotContain("ExecuteSqlRaw", source, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void RemainingEfRawQueriesDoNotContainCompositeFormatBraces()
    {
        var root = FindRepositoryRoot();
        var infrastructureRoot = Path.Combine(root, "backend", "src", "SATAxis.Infrastructure");
        var queryPattern = new System.Text.RegularExpressions.Regex(
            "SqlQueryRaw<[^>]+>\\s*\\(\\s*@\"(?<sql>.*?)\"\\s*\\)",
            System.Text.RegularExpressions.RegexOptions.Singleline
            | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

        foreach (var path in Directory.EnumerateFiles(infrastructureRoot, "*.cs", SearchOption.AllDirectories))
        {
            var source = File.ReadAllText(path);
            foreach (System.Text.RegularExpressions.Match match in queryPattern.Matches(source))
            {
                Assert.DoesNotContain("{", match.Groups["sql"].Value, StringComparison.Ordinal);
                Assert.DoesNotContain("}", match.Groups["sql"].Value, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void CleanInstallKeepsCanonicalQueueConfigurationWithoutDataCleanupHelpers()
    {
        var root = FindRepositoryRoot();
        var seed = File.ReadAllText(Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Data",
            "SeedData.cs"));

        Assert.Contains("\"ExecutionQueueEnabledQueues\"", seed, StringComparison.Ordinal);
        Assert.Contains("string.Join(',', ExecutionQueueNames.All)", seed, StringComparison.Ordinal);
        Assert.DoesNotContain("LegacyRemediation", seed, StringComparison.Ordinal);
        Assert.DoesNotContain("NormalizeSystemParametersAsync", seed, StringComparison.Ordinal);
        Assert.DoesNotContain("SoftDeleteBuiltInScheduledJobsAsync", seed, StringComparison.Ordinal);
        Assert.DoesNotContain("EnsureScheduledJobAsync", seed, StringComparison.Ordinal);
    }

    [Fact]
    public void ExecutionQueueFinalShapeLivesInModelAndMigration()
    {
        var root = FindRepositoryRoot();
        var queueConfiguration = File.ReadAllText(Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Configuration",
            "Execution",
            "ExecutionQueueItemConfiguration.cs"));
        var migration = File.ReadAllText(Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Migrations",
            "20260731003703_SchemaChange001.cs"));

        Assert.Contains("builder.Property(x => x.Priority).HasMaxLength(64)", queueConfiguration, StringComparison.Ordinal);
        Assert.Contains("builder.Property(x => x.QueueName).HasMaxLength(128)", queueConfiguration, StringComparison.Ordinal);
        Assert.Contains("builder.Property(x => x.Status).HasMaxLength(64)", queueConfiguration, StringComparison.Ordinal);
        Assert.Contains("name: \"ExecutionQueueItem\"", migration, StringComparison.Ordinal);
        Assert.Contains("PriorityWeight", migration, StringComparison.Ordinal);
        Assert.Contains("PayloadJson", migration, StringComparison.Ordinal);
        Assert.Contains("defaultValue: \"{}\"", migration, StringComparison.Ordinal);
    }

    [Fact]
    public void DatabaseLifecycleHasNoLegacyRecoveryFallback()
    {
        var root = FindRepositoryRoot();
        var source = File.ReadAllText(Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Persistence",
            "DatabaseLifecycleService.cs"));

        Assert.DoesNotContain("DropAllUserObjectsAsync", source, StringComparison.Ordinal);
        Assert.DoesNotContain("DROP TABLE", source, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SataxisSqlBatchExecutor", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Repair.EnsureAsync", source, StringComparison.Ordinal);
        Assert.Contains("EnsureDeletedAsync", source, StringComparison.Ordinal);
        Assert.Contains("_db.Database.MigrateAsync", source, StringComparison.Ordinal);
    }

    [Fact]
    public void ObsoleteRepairSourcesWereRemoved()
    {
        var root = FindRepositoryRoot();
        var infrastructureRoot = Path.Combine(root, "backend", "src", "SATAxis.Infrastructure");
        var obsoleteFiles = new[]
        {
            Path.Combine("Data", "MatrixGroupsSchemaRepair.cs"),
            Path.Combine("Data", "SataxisAuthSchemaRepair.cs"),
            Path.Combine("Data", "SataxisEnterpriseHardeningRepair.cs"),
            Path.Combine("Data", "SataxisExecutionQueueRepair.cs"),
            Path.Combine("Data", "SataxisIdModelRepair.cs"),
            Path.Combine("Data", "SataxisSchemaBaselineRepair.cs"),
            Path.Combine("Data", "SataxisSchemaCompletenessRepair.cs"),
            Path.Combine("Data", "SataxisSqlBatchExecutor.cs"),
            Path.Combine("Persistence", "SataxisAgileSchemaRepair.cs")
        };

        foreach (var obsoleteFile in obsoleteFiles)
        {
            Assert.False(File.Exists(Path.Combine(infrastructureRoot, obsoleteFile)), obsoleteFile);
        }
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "frontend", "src"))
                && Directory.Exists(Path.Combine(directory.FullName, "backend", "src")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("No se pudo localizar la raíz del repositorio SATAxis.");
    }
}
