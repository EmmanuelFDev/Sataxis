using System.Text.Json;
using SATAxis.Application.Operations;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class GovernedOperationUiCoverageTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    [Fact]
    public void CoverageContractMatchesEveryConfiguredEntityOperationPolicy()
    {
        var contract = ReadContract();
        var expectedPairs = contract.Entities
            .SelectMany(entity => entity.Operations.Select(operation =>
                $"{entity.EntityType}/{operation}"))
            .OrderBy(pair => pair, StringComparer.Ordinal)
            .ToArray();
        var actualPairs = ModelActionExecutionPolicies.Defaults
            .Select(policy => $"{policy.EntityType}/{policy.OperationType}")
            .OrderBy(pair => pair, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(34, contract.Entities.Count);
        Assert.Equal(260, expectedPairs.Length);
        Assert.Equal(
            contract.Entities.Count,
            contract.Entities.Select(entity => entity.EntityType)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count());
        Assert.Equal(
            expectedPairs.Length,
            expectedPairs.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(expectedPairs, actualPairs);
    }

    [Fact]
    public void EveryGovernedEntityHasAnExplicitSurfaceOrExclusionDecision()
    {
        var contract = ReadContract();
        Assert.Equal(1, contract.SchemaVersion);

        foreach (var entity in contract.Entities)
        {
            Assert.False(string.IsNullOrWhiteSpace(entity.Family), entity.EntityType);
            Assert.NotEmpty(entity.Operations);
            Assert.Contains(entity.Status, new[] { "implemented", "planned", "excluded" });
            Assert.Contains(entity.CoverageMode, new[] { "direct", "owner", "excluded" });

            if (string.Equals(entity.Status, "excluded", StringComparison.Ordinal))
            {
                Assert.Equal("excluded", entity.CoverageMode);
                Assert.False(string.IsNullOrWhiteSpace(entity.ExclusionReason), entity.EntityType);
                continue;
            }

            Assert.InRange(entity.RolloutPhase, 0, 6);
            Assert.False(string.IsNullOrWhiteSpace(entity.SurfaceOwner), entity.EntityType);
            Assert.False(string.IsNullOrWhiteSpace(entity.QueryDomain), entity.EntityType);

            if (string.Equals(entity.Status, "implemented", StringComparison.Ordinal))
            {
                Assert.NotEmpty(entity.QueryFiles);
                Assert.NotEmpty(entity.SummaryFiles);
                Assert.NotEmpty(entity.PresentationFiles);
            }
        }
    }

    [Fact]
    public void RealtimePublisherUsesTheCompleteGovernedJobCatalog()
    {
        var root = FindRepositoryRoot();
        var contract = ReadContract();
        var expectedJobs = contract.GovernedJobTypes
            .OrderBy(jobType => jobType, StringComparer.Ordinal)
            .ToArray();
        var actualJobs = GovernedExecutionQueueJobTypes.All
            .OrderBy(jobType => jobType, StringComparer.Ordinal)
            .ToArray();
        var publisherSource = File.ReadAllText(Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Api",
            "Services",
            "ExecutionQueueRealtimePublisher.cs"));
        var notifierSource = File.ReadAllText(Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Api",
            "Services",
            "GovernedOperationsRealtimeNotifier.cs"));

        Assert.Equal(
            contract.GovernedJobTypes.Count,
            contract.GovernedJobTypes.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(expectedJobs, actualJobs);
        Assert.Contains(
            "GovernedExecutionQueueJobTypes.Contains(item.JobType)",
            publisherSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "item.ParentExecutionQueueItemId.HasValue",
            publisherSource,
            StringComparison.Ordinal);
        Assert.Contains("_governedOperations.PublishAsync", publisherSource, StringComparison.Ordinal);
        Assert.Contains("governedOperationsDelta", notifierSource, StringComparison.Ordinal);
        Assert.DoesNotContain("governedOperationsChanged", notifierSource, StringComparison.Ordinal);
    }

    private static GovernedOperationUiCoverageContract ReadContract()
    {
        var path = Path.Combine(
            FindRepositoryRoot(),
            "test-contracts",
            "governed-operation-ui-coverage.json");
        return JsonSerializer.Deserialize<GovernedOperationUiCoverageContract>(
                   File.ReadAllText(path),
                   JsonOptions)
               ?? throw new InvalidOperationException(
                   "No se pudo leer el contrato de cobertura de operaciones gobernadas.");
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(
                    directory.FullName,
                    "test-contracts",
                    "governed-operation-ui-coverage.json")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException(
            "No se pudo localizar la raíz del repositorio SATAxis.");
    }

    private sealed class GovernedOperationUiCoverageContract
    {
        public int SchemaVersion { get; init; }
        public IReadOnlyList<GovernedEntityCoverage> Entities { get; init; } =
            Array.Empty<GovernedEntityCoverage>();
        public IReadOnlyList<string> GovernedJobTypes { get; init; } =
            Array.Empty<string>();
    }

    private sealed class GovernedEntityCoverage
    {
        public string EntityType { get; init; } = string.Empty;
        public IReadOnlyList<string> Operations { get; init; } = Array.Empty<string>();
        public string Family { get; init; } = string.Empty;
        public int RolloutPhase { get; init; }
        public string Status { get; init; } = string.Empty;
        public string CoverageMode { get; init; } = string.Empty;
        public string? SurfaceOwner { get; init; }
        public string? QueryDomain { get; init; }
        public string? ExclusionReason { get; init; }
        public IReadOnlyList<string> QueryFiles { get; init; } = Array.Empty<string>();
        public IReadOnlyList<string> SummaryFiles { get; init; } = Array.Empty<string>();
        public IReadOnlyList<string> PresentationFiles { get; init; } = Array.Empty<string>();
    }
}
