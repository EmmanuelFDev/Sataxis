using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class InstallPackagePlaywrightRuntimeTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("web/package.json")]
    [InlineData("web/src/page.tsx")]
    [InlineData("worker/.playwright/package-extra/types/index.d.ts")]
    [InlineData("worker/.playwright/package/lib/application.ts")]
    [InlineData("worker/.playwright/package/Application.cs")]
    [InlineData("worker/.playwright/package/package-lock.json")]
    public async Task PackageAllowsVendorMetadataButRejectsSourcesOutsideItsExactBoundary(string? forbiddenPath)
    {
        var repository = RepositoryRoot();
        var fixtures = Path.GetFullPath(Path.Combine(repository, "artifacts", "tests", "package-validation"));
        var fixture = Path.Combine(fixtures, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(fixture);
        try
        {
            PreparePackage(fixture, repository);
            if (forbiddenPath is not null) Write(fixture, forbiddenPath, "contenido de prueba");
            WriteManifest(fixture);

            var (exitCode, output) = await RunPowerShell(
                Path.Combine(fixture, "installer", "internal", "Test-SATAxisInstallPackage.ps1"), "-PackageRoot", fixture);
            if (forbiddenPath is null)
            {
                Assert.True(exitCode == 0, output);
                Assert.Contains("VALIDACION CORRECTA", output);
            }
            else
            {
                Assert.NotEqual(0, exitCode);
                Assert.True(output.Contains("El paquete contiene fuentes de compilacion", StringComparison.Ordinal), output);
                Assert.Contains(Path.GetFullPath(Path.Combine(fixture, forbiddenPath)), output);
            }
        }
        finally
        {
            Assert.StartsWith(fixtures + Path.DirectorySeparatorChar, Path.GetFullPath(fixture), StringComparison.OrdinalIgnoreCase);
            Directory.Delete(fixture, recursive: true);
        }
    }

    private static async Task<(int ExitCode, string Output)> RunPowerShell(string script, params string[] arguments)
    {
        var start = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "WindowsPowerShell", "v1.0", "powershell.exe"),
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        start.Environment["PSModulePath"] = Path.Combine(Path.GetDirectoryName(start.FileName)!, "Modules");
        foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script }.Concat(arguments))
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("No se pudo iniciar la comprobación del paquete.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { process.Kill(entireProcessTree: true); process.WaitForExit(5000); throw; }
        return (process.ExitCode, await stdout + await stderr);
    }

    private static void PreparePackage(string root, string repository)
    {
        foreach (var path in new[]
        {
            "install.ps1", "SATAxisSetup.exe", "README.txt",
            "installer/assets/novasys-logo.png", "installer/assets/sataxis-logo-enterprise.svg", "installer/assets/sataxis-mark-ax.png",
            "installer/internal/Initialize-SATAxisPrerequisites.ps1", "installer/internal/Invoke-SATAxisEnterpriseInstall.ps1",
            "installer/internal/SATAxisInstallerConfiguration.ps1", "installer/internal/SATAxisDpapi.ps1",
            "installer/internal/SATAxisCredentialProvider.ps1", "installer/internal/Set-SATAxisApiService.ps1", "installer/internal/Set-SATAxisApiProxy.ps1",
            "api/SATAxis.Api.exe", "api/SATAxis.Api.dll", "api/SATAxis.Infrastructure.dll",
            "worker/SATAxis.Worker.exe", "worker/SATAxis.Worker.dll", "worker/SATAxis.Infrastructure.dll",
            "tools/dbinstaller/SATAxis.DbInstaller.exe", "tools/dbinstaller/SATAxis.DbInstaller.dll", "tools/dbinstaller/SATAxis.Infrastructure.dll",
            "tools/Manage-SATAxisRuntime.ps1", "web/index.html"
        }) Write(root, path, "");
        Write(root, "package-info.json", "{\"version\":\"1.0.0\"}");
        Write(root, "build-result.json", "{\"result\":\"SUCCESS\",\"architecture\":\"win-x64\",\"productVersion\":\"1.0.0\"}");
        Write(root, "web/sataxis-runtime-config.json", "{\"version\":\"1.0.0\",\"uiVersion\":\"1.0.0\"}");
        Write(root, "web/ui-version.json", "{\"version\":\"1.0.0\"}");
        Write(root, "web/web.config", "<configuration />");
        Write(root, "web/assets/web.config", "<configuration />");
        Write(root, "worker/.playwright/package/package.json", "{\"name\":\"playwright-core\"}");
        foreach (var path in new[] { "index.d.ts", "types/protocol.d.ts", "types/structs.d.ts", "types/types.d.ts" })
            Write(root, "worker/.playwright/package/" + path, "export {};");
        Write(root, "installer/internal/Test-SATAxisInstallPackage.ps1", File.ReadAllText(Path.Combine(repository, "installer", "internal", "Test-SATAxisInstallPackage.ps1")));
        Write(root, "installer/internal/SATAxisFileHash.ps1", File.ReadAllText(Path.Combine(repository, "installer", "internal", "SATAxisFileHash.ps1")));
    }

    private static void Write(string root, string relativePath, string content)
    {
        var path = Path.Combine(root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content, new UTF8Encoding(relativePath.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase)));
    }

    private static void WriteManifest(string root)
    {
        var entries = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Order(StringComparer.OrdinalIgnoreCase)
            .Select(path => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant()
                + "  " + Path.GetRelativePath(root, path)).ToArray();
        File.WriteAllLines(Path.Combine(root, "MANIFEST-SHA256.txt"), entries, new UTF8Encoding(false));
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "build.ps1"))) directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("No se encontró el repositorio SATAxis.");
    }
}
