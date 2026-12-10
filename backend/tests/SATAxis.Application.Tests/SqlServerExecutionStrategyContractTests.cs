using System.Text.RegularExpressions;
using Xunit;

namespace SATAxis.Application.Tests;

/// <summary>
/// Regresión del defecto que dejaba SATAxisWorker online pero sin reclamar trabajos.
/// SQL Server está configurado con EnableRetryOnFailure, por lo que toda transacción
/// explícita de EF Core debe ejecutarse dentro de Database.CreateExecutionStrategy().
/// </summary>
public sealed class SqlServerExecutionStrategyContractTests
{
    [Fact]
    public void SqlServerRetryStrategyIsEnabledAndExplicitTransactionsUseTheSharedRunner()
    {
        var root = FindRepositoryRoot();
        var lifecycle = Read(root, "backend", "src", "SATAxis.Infrastructure", "DatabaseLifecycleDependencyInjection.cs");
        var queue = Read(root, "backend", "src", "SATAxis.Infrastructure", "Services", "ExecutionQueueService.cs");
        var demo = Read(root, "backend", "src", "SATAxis.Infrastructure", "TestData", "Sets", "Default", "DefaultTestDataSet.cs");
        var session = Read(root, "backend", "src", "SATAxis.Infrastructure", "Persistence", "EfApplicationDataSession.cs");
        var runner = Read(root, "backend", "src", "SATAxis.Infrastructure", "Persistence", "SataxisEfTransaction.cs");

        Assert.Contains("EnableRetryOnFailure", lifecycle, StringComparison.Ordinal);
        Assert.Contains("Database.CreateExecutionStrategy()", runner, StringComparison.Ordinal);
        Assert.Contains("BeginTransactionAsync", runner, StringComparison.Ordinal);

        Assert.Contains("SataxisEfTransaction.ExecuteAsync<WorkerControlCommandDto?>", queue, StringComparison.Ordinal);
        Assert.Contains("SataxisEfTransaction.ExecuteAsync<ExecutionQueueItemDto?>", queue, StringComparison.Ordinal);
        Assert.Contains("IsolationLevel.Serializable", queue, StringComparison.Ordinal);
        Assert.Contains("PersistManifestCheckpointAsync", demo, StringComparison.Ordinal);
        Assert.DoesNotContain("SeedEnterpriseScenarioAsync(manifest, loadedAt, progress, ct)", demo, StringComparison.Ordinal);
        Assert.Contains("SataxisEfTransaction.ExecuteAsync", session, StringComparison.Ordinal);

        Assert.DoesNotContain("_db.Database.BeginTransactionAsync", queue, StringComparison.Ordinal);
        Assert.DoesNotContain("_db.Database.BeginTransactionAsync", demo, StringComparison.Ordinal);
        Assert.Contains("SataxisEfTransaction.ExecuteAsync(_db, async ct =>", demo, StringComparison.Ordinal);
        Assert.DoesNotContain("SataxisEfTransaction.ExecuteAsync(_db, ct => SeedEnterpriseScenarioAsync", demo, StringComparison.Ordinal);
        Assert.DoesNotContain("_db.Database.BeginTransactionAsync", session, StringComparison.Ordinal);
    }

    [Fact]
    public void InfrastructureHasNoUnwrappedEfDatabaseTransactionOutsideTheSharedRunner()
    {
        var root = FindRepositoryRoot();
        var infrastructure = Path.Combine(root, "backend", "src", "SATAxis.Infrastructure");
        var violations = new List<string>();
        var pattern = new Regex(@"\.Database\.BeginTransactionAsync\s*\(", RegexOptions.CultureInvariant);

        foreach (var path in Directory.EnumerateFiles(infrastructure, "*.cs", SearchOption.AllDirectories))
        {
            if (string.Equals(Path.GetFileName(path), "SataxisEfTransaction.cs", StringComparison.OrdinalIgnoreCase))
                continue;

            var source = File.ReadAllText(path);
            if (pattern.IsMatch(source))
                violations.Add(Path.GetRelativePath(root, path));
        }

        Assert.True(violations.Count == 0,
            "Transacciones EF explícitas fuera de SataxisEfTransaction: " + string.Join("; ", violations));
    }

    [Fact]
    public void WorkerClaimPathCannotBeBlockedByRetryStrategyTransactionValidation()
    {
        var root = FindRepositoryRoot();
        var worker = Read(root, "backend", "src", "SATAxis.Worker", "ExecutionQueueWorker.cs");
        var queue = Read(root, "backend", "src", "SATAxis.Infrastructure", "Services", "ExecutionQueueService.cs");

        Assert.Contains("ClaimControlCommandAsync", worker, StringComparison.Ordinal);
        Assert.Contains("ClaimNextAsync", worker, StringComparison.Ordinal);
        Assert.Contains("CreateExecutionStrategy", Read(root, "backend", "src", "SATAxis.Infrastructure", "Persistence", "SataxisEfTransaction.cs"), StringComparison.Ordinal);
        Assert.DoesNotContain("await using var transaction = await _db.Database.BeginTransactionAsync", queue, StringComparison.Ordinal);
    }

    [Fact]
    public void AutomaticRemediationDoesNotSwallowDatabaseFailuresInsideAnActiveTransaction()
    {
        var root = FindRepositoryRoot();
        var dispatcher = Read(root, "backend", "src", "SATAxis.Infrastructure", "Operations", "AutomaticAccessRemediationDispatcher.cs");

        Assert.Contains("_db.Database.CurrentTransaction is not null", dispatcher, StringComparison.Ordinal);
        Assert.Contains("ContainsDatabaseException(exception)", dispatcher, StringComparison.Ordinal);
        Assert.Contains("exception is DbException", dispatcher, StringComparison.Ordinal);
        Assert.Contains("or DbUpdateException", dispatcher, StringComparison.Ordinal);
    }

    private static string Read(
        string root,
        params string[] parts
    )
    {
        var path = root;
        foreach (var part in parts) path = Path.Combine(path, part);
        Assert.True(File.Exists(path), $"Falta archivo del contrato de ejecución: {path}");
        return File.ReadAllText(path);
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "frontend", "src"))
                && Directory.Exists(Path.Combine(directory.FullName, "backend", "src"))
                && Directory.Exists(Path.Combine(directory.FullName, "installer", "internal")))
            {
                return directory.FullName;
            }
            directory = directory.Parent;
        }
        throw new DirectoryNotFoundException("No se pudo localizar la raíz completa del repositorio SATAxis.");
    }
}
