using Xunit;

using System.Xml.Linq;

namespace SATAxis.Application.Tests;

public sealed class ArchitectureBoundaryTests
{
    private static readonly string[] ForbiddenApplicationTokens =
    {
        "SATAxis.Infrastructure",
        "SATAxis.Api",
        "SATAxis.Worker",
        "Microsoft.AspNetCore",
        "Microsoft.EntityFrameworkCore",
        "Microsoft.Data.SqlClient"
    };

    private static readonly string[] ForbiddenDomainTokens =
    {
        "SATAxis.Application",
        "SATAxis.Infrastructure",
        "SATAxis.Api",
        "SATAxis.Worker",
        "Microsoft.AspNetCore",
        "Microsoft.EntityFrameworkCore",
        "Microsoft.Data.SqlClient"
    };

    private static readonly string[] ForbiddenPresentationTokens =
    {
        "SataxisDbContext",
        "Microsoft.EntityFrameworkCore",
        "Microsoft.Data.SqlClient",
        "SqlConnection",
        "SqlCommand",
        "FromSqlRaw",
        "ExecuteSqlRaw",
        "GetDbConnection",
        "IApplicationDataSession"
    };

    private static readonly ProjectDependencyRule[] ProductionProjectDependencyRules =
    {
        new(
            "SATAxis.Domain",
            Array.Empty<string>()),
        new(
            "SATAxis.Sap.Contracts",
            Array.Empty<string>()),
        new(
            "SATAxis.Sap.Bridge",
            new[] { "SATAxis.Sap.Contracts" }),
        new(
            "SATAxis.Application",
            new[]
            {
                "SATAxis.Domain"
            }),
        new(
            "SATAxis.Infrastructure",
            new[]
            {
                "SATAxis.Application",
                "SATAxis.Domain",
                "SATAxis.Sap.Contracts"
            }),
        new(
            "SATAxis.Api",
            new[]
            {
                "SATAxis.Application",
                "SATAxis.Infrastructure"
            }),
        new(
            "SATAxis.Worker",
            new[]
            {
                "SATAxis.Application",
                "SATAxis.Domain",
                "SATAxis.Infrastructure"
            })
    };

    [Fact]
    public void ProductionProjectsRespectDependencyDirection()
    {
        var root = FindRepositoryRoot();
        var failures = ProductionProjectDependencyRules
            .SelectMany(rule => FindForbiddenProjectReferences(
                root,
                rule))
            .OrderBy(failure => failure, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        Assert.True(
            failures.Length == 0,
            "Los proyectos productivos deben respetar la dirección de dependencias:\n" + string.Join("\n", failures));
    }

    [Fact]
    public void DomainDoesNotReferenceOuterLayersOrTechnicalFrameworks()
    {
        var root = FindRepositoryRoot();
        var domainRoot = Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Domain");
        var failures = FindForbiddenSourceTokens(
            root,
            domainRoot,
            ForbiddenDomainTokens);

        Assert.True(
            failures.Length == 0,
            "Domain debe permanecer independiente de capas externas y frameworks técnicos:\n" + string.Join("\n", failures));
    }

    [Fact]
    public void ApiControllersDependOnApplicationPortsInsteadOfInfrastructureImplementations()
    {
        var root = FindRepositoryRoot();
        var controllersRoot = Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Api",
            "Controllers");
        var failures = FindForbiddenSourceTokens(
            root,
            controllersRoot,
            new[]
            {
                "SATAxis.Infrastructure"
            });

        Assert.True(
            failures.Length == 0,
            "Los controladores API deben depender de puertos de Application, no de implementaciones de Infrastructure:\n" + string.Join("\n", failures));
    }

    [Fact]
    public void WorkerQueueProcessingDependsOnApplicationPortsInsteadOfInfrastructureImplementations()
    {
        var root = FindRepositoryRoot();
        var queueProcessingRoot = Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Worker",
            "QueueProcessing");
        var failures = FindForbiddenSourceTokens(
            root,
            queueProcessingRoot,
            new[]
            {
                "SATAxis.Infrastructure"
            });

        Assert.True(
            failures.Length == 0,
            "Los adaptadores de cola del Worker deben depender de puertos de Application, no de implementaciones de Infrastructure:\n" + string.Join("\n", failures));
    }

    [Fact]
    public void ApiAndWorkerDoNotDependOnPersistenceImplementations()
    {
        var root = FindRepositoryRoot();
        var roots = new[]
        {
            Path.Combine(root, "backend", "src", "SATAxis.Api"),
            Path.Combine(root, "backend", "src", "SATAxis.Worker")
        };

        var failures = roots
            .SelectMany(sourceRoot => Directory.EnumerateFiles(sourceRoot, "*.cs", SearchOption.AllDirectories))
            .Where(path => !IsBuildArtifact(path))
            .SelectMany(path => ForbiddenPresentationTokens
                .Where(token => File.ReadAllText(path).Contains(token, StringComparison.Ordinal))
                .Select(token => $"{Path.GetRelativePath(root, path)} contiene {token}"))
            .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        Assert.True(failures.Length == 0,
            "API y Worker deben depender de casos de uso, no de persistencia:\n" + string.Join("\n", failures));
    }

    [Fact]
    public void ApplicationDoesNotReferenceInfrastructureOrPresentation()
    {
        var root = FindRepositoryRoot();
        var applicationRoot = Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Application");
        var failures = FindForbiddenSourceTokens(
            root,
            applicationRoot,
            ForbiddenApplicationTokens);

        Assert.True(
            failures.Length == 0,
            "Application debe permanecer independiente de infraestructura y presentación:\n" + string.Join("\n", failures));
    }

    [Fact]
    public void WindowsWorkerContractRemainsExplicit()
    {
        var root = FindRepositoryRoot();
        var program = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Worker", "Program.cs"));
        Assert.Contains("UseWindowsService", program, StringComparison.Ordinal);
        Assert.Contains("options.ServiceName = ManualWorkerRestart.ServiceName", program, StringComparison.Ordinal);
        Assert.Equal("SATAxisWorker", SATAxis.Worker.ManualWorkerRestart.ServiceName);
    }

    [Fact]
    public void WindowsApiServiceAndTrustedProxyContractsRemainExplicit()
    {
        var root = FindRepositoryRoot();
        var program = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Api", "Program.cs"));
        Assert.Contains("UseWindowsService", program, StringComparison.Ordinal);
        Assert.Contains("SATAxisApi", program, StringComparison.Ordinal);
        Assert.Contains("UseForwardedHeaders", program, StringComparison.Ordinal);
        Assert.Contains("IPAddress.Loopback", program, StringComparison.Ordinal);
        Assert.Contains("ForwardLimit = 1", program, StringComparison.Ordinal);
    }

    private static bool IsBuildArtifact(string path)
    {
        return path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
           || path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase);
    }

    private static string[] FindForbiddenProjectReferences(
        string root,
        ProjectDependencyRule rule)
    {
        var projectPath = Path.Combine(
            root,
            "backend",
            "src",
            rule.ProjectName,
            $"{rule.ProjectName}.csproj");
        var document = XDocument.Load(projectPath);

        return document
            .Descendants()
            .Where(element => element.Name.LocalName == "ProjectReference")
            .Select(element => element.Attribute("Include")?.Value)
            .Where(include => !string.IsNullOrWhiteSpace(include))
            .Select(include => Path.GetFileNameWithoutExtension(include!
                .Replace(
                    '\\',
                    Path.DirectorySeparatorChar)
                .Replace(
                    '/',
                    Path.DirectorySeparatorChar)))
            .Where(reference => !rule.AllowedReferences.Contains(
                reference,
                StringComparer.Ordinal))
            .Select(reference => $"{Path.GetRelativePath(root, projectPath)} referencia {reference}")
            .ToArray();
    }

    private static string[] FindForbiddenSourceTokens(
        string root,
        string sourceRoot,
        IReadOnlyCollection<string> forbiddenTokens)
    {
        return Directory
            .EnumerateFiles(
                sourceRoot,
                "*.cs",
                SearchOption.AllDirectories)
            .Where(path => !IsBuildArtifact(path))
            .SelectMany(path => forbiddenTokens
                .Where(token => File.ReadAllText(path).Contains(
                    token,
                    StringComparison.Ordinal))
                .Select(token => $"{Path.GetRelativePath(root, path)} contiene {token}"))
            .OrderBy(failure => failure, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "frontend", "src"))
                && Directory.Exists(Path.Combine(directory.FullName, "backend", "src")))
                return directory.FullName;
            directory = directory.Parent;
        }
        throw new DirectoryNotFoundException("No se pudo localizar la raíz del repositorio SATAxis.");
    }

    private sealed record ProjectDependencyRule(
        string ProjectName,
        IReadOnlyCollection<string> AllowedReferences);
}
