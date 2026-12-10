using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class InstallPackagePlaywrightRuntimeTests
{
    [Theory]
    [InlineData("complete", null)]
    [InlineData("absent", null)]
    [InlineData("missing-executable", "shared\\SapBridge\\SATAxis.Sap.Bridge.exe")]
    [InlineData("missing-config", "shared\\SapBridge\\SATAxis.Sap.Bridge.exe.config")]
    [InlineData("missing-contract", "shared\\SapBridge\\SATAxis.Sap.Contracts.dll")]
    [InlineData("duplicate-api", "solo en shared\\SapBridge")]
    [InlineData("duplicate-worker", "solo en shared\\SapBridge")]
    [InlineData("legacy-only", "solo en shared\\SapBridge")]
    [InlineData("undeclared", "sapBridgeIncluded no coincide")]
    [InlineData("declared-without-files", "sapBridgeIncluded no coincide")]
    [InlineData("invalid-flag", "sapBridgeIncluded debe ser booleano")]
    [InlineData("missing-guide", "LEEME-SAP.md")]
    [InlineData("missing-prerequisites", "prerrequisitos-conector-sap-roles.md")]
    [InlineData("vendor-shared", "no debe redistribuir DLL de SAP NCo")]
    [InlineData("vendor-api", "no debe redistribuir DLL de SAP NCo")]
    [InlineData("vendor-worker", "no debe redistribuir DLL de SAP NCo")]
    [InlineData("vendor-native", "no debe redistribuir DLL de SAP NCo")]
    [InlineData("vendor-decimal", "no debe redistribuir DLL de SAP NCo")]
    [InlineData("tampered-after-manifest", "Checksum incorrecto")]
    public async Task SapPackageRequiresOneCompleteSharedBridgeAndKeepsVendorLibrariesExternal(string scenario, string? expectedError)
    {
        var repository = RepositoryRoot();
        var fixtures = Path.GetFullPath(Path.Combine(repository, "artifacts", "tests", "package-validation"));
        var fixture = Path.Combine(fixtures, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(fixture);
        try
        {
            PreparePackage(fixture, repository);
            var flag = scenario == "invalid-flag" ? "\"true\"" : scenario is "absent" or "undeclared" ? "false" : "true";
            Write(fixture, "build-result.json", "{\"result\":\"SUCCESS\",\"architecture\":\"win-x64\",\"productVersion\":\"1.0.0\",\"sapBridgeIncluded\":" + flag + "}");
            if (scenario is not ("absent" or "declared-without-files"))
            {
                Write(fixture, "LEEME-SAP.md", "Guía SAP de prueba.");
                Write(fixture, "prerrequisitos-conector-sap-roles.md", "Prerrequisitos SAP de prueba.");
                foreach (var file in new[] { "SATAxis.Sap.Bridge.exe", "SATAxis.Sap.Bridge.exe.config", "SATAxis.Sap.Contracts.dll" })
                    Write(fixture, $"shared/SapBridge/{file}", file.EndsWith(".config") ? "<configuration />" : "binario de prueba");
            }
            switch (scenario)
            {
                case "missing-executable": File.Delete(Path.Combine(fixture, "shared/SapBridge/SATAxis.Sap.Bridge.exe")); break;
                case "missing-config": File.Delete(Path.Combine(fixture, "shared/SapBridge/SATAxis.Sap.Bridge.exe.config")); break;
                case "missing-contract": File.Delete(Path.Combine(fixture, "shared/SapBridge/SATAxis.Sap.Contracts.dll")); break;
                case "duplicate-api": Write(fixture, "api/SapBridge/SATAxis.Sap.Bridge.exe", "copia duplicada"); break;
                case "duplicate-worker": Write(fixture, "worker/SapBridge/SATAxis.Sap.Bridge.exe", "copia duplicada"); break;
                case "legacy-only": Directory.Move(Path.Combine(fixture, "shared/SapBridge"), Path.Combine(fixture, "api/SapBridge")); break;
                case "missing-guide": File.Delete(Path.Combine(fixture, "LEEME-SAP.md")); break;
                case "missing-prerequisites": File.Delete(Path.Combine(fixture, "prerrequisitos-conector-sap-roles.md")); break;
                case "vendor-shared": Write(fixture, "shared/SapBridge/sapnco.dll", "proveedor"); break;
                case "vendor-api": Write(fixture, "api/SapBridge/sapnco.dll", "proveedor"); break;
                case "vendor-worker": Write(fixture, "worker/SapNco/sapnco_utils.dll", "proveedor"); break;
                case "vendor-native": Write(fixture, "tools/rscp4n.dll", "proveedor"); break;
                case "vendor-decimal": Write(fixture, "api/libicudecnumber.dll", "proveedor"); break;
            }
            WriteManifest(fixture);
            if (scenario == "tampered-after-manifest")
            {
                Write(fixture, "shared/SapBridge/SATAxis.Sap.Bridge.exe", "contenido cambiado");
            }
            var (exitCode, output) = await RunPowerShell(
                Path.Combine(fixture, "installer/internal/Test-SATAxisInstallPackage.ps1"), "-PackageRoot", fixture);
            if (expectedError is null) Assert.True(exitCode == 0, output);
            else
            {
                Assert.NotEqual(0, exitCode);
                Assert.Contains(expectedError, output);
            }
        }
        finally
        {
            Assert.StartsWith(fixtures + Path.DirectorySeparatorChar, Path.GetFullPath(fixture), StringComparison.OrdinalIgnoreCase);
            Directory.Delete(fixture, recursive: true);
        }
    }

    [Fact]
    public async Task SharedSapBridgeDeploymentPreservesConfigurationAndRestoresRuntimeOnFailure()
    {
        var (exitCode, output) = await RunPowerShell(Path.Combine(RepositoryRoot(), "scripts/tests/Test-SATAxisSapBridgeDeployment.ps1"));
        Assert.True(exitCode == 0, output);
        Assert.Contains("Despliegue SAP compartido validado", output);
    }

    [Fact]
    public async Task SkipRebuildCannotSilentlyReplaceSapBridgeOrChangePreviousOutput()
    {
        var repository = RepositoryRoot();
        var fixtures = Path.GetFullPath(Path.Combine(repository, "artifacts", "tests", "package-validation"));
        var fixture = Path.Combine(fixtures, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(fixture);
        try
        {
            Write(fixture, "previous.txt", "conservar");
            var (exitCode, output) = await RunPowerShell(Path.Combine(repository, "build.ps1"),
                "-OutputDirectory", fixture, "-SkipRebuild", "-SapNcoDirectory", fixture);
            Assert.NotEqual(0, exitCode);
            Assert.Contains("No admite -SapNcoDirectory", output);
            Assert.Equal("conservar", await File.ReadAllTextAsync(Path.Combine(fixture, "previous.txt")));
            Assert.Single(Directory.EnumerateFiles(fixture));
        }
        finally
        {
            Assert.StartsWith(fixtures + Path.DirectorySeparatorChar, Path.GetFullPath(fixture), StringComparison.OrdinalIgnoreCase);
            Directory.Delete(fixture, recursive: true);
        }
    }

    [Theory]
    [InlineData("same")]
    [InlineData("sdk-inside-output")]
    [InlineData("output-inside-sdk")]
    public async Task BuildRejectsOutputOverlappingSapSdkBeforeModifyingFiles(string layout)
    {
        var repository = RepositoryRoot();
        var fixtures = Path.GetFullPath(Path.Combine(repository, "artifacts", "tests", "package-validation"));
        var fixture = Path.Combine(fixtures, Guid.NewGuid().ToString("N"));
        var provider = layout == "sdk-inside-output" ? Path.Combine(fixture, "vendor") : fixture;
        var output = layout == "output-inside-sdk" ? Path.Combine(fixture, "output") : fixture;
        Directory.CreateDirectory(output);
        try
        {
            Write(provider, "sapnco.dll", "conservar proveedor");
            Write(provider, "sapnco_utils.dll", "conservar dependencias");
            Write(output, "previous.txt", "conservar salida");
            var (exitCode, message) = await RunPowerShell(Path.Combine(repository, "build.ps1"),
                "-OutputDirectory", output, "-SapNcoDirectory", provider);
            Assert.NotEqual(0, exitCode);
            Assert.Contains("no puede solaparse con la carpeta SAP NCo", message);
            Assert.Equal("conservar salida", await File.ReadAllTextAsync(Path.Combine(output, "previous.txt")));
            Assert.Equal("conservar proveedor", await File.ReadAllTextAsync(Path.Combine(provider, "sapnco.dll")));
            Assert.Equal("conservar dependencias", await File.ReadAllTextAsync(Path.Combine(provider, "sapnco_utils.dll")));
        }
        finally
        {
            Assert.StartsWith(fixtures + Path.DirectorySeparatorChar, Path.GetFullPath(fixture), StringComparison.OrdinalIgnoreCase);
            Directory.Delete(fixture, recursive: true);
        }
    }

    [Theory]
    [InlineData("absent")]
    [InlineData("missing-utils")]
    [InlineData("missing-main")]
    public async Task BuildRequiresSapDependenciesBeforeTouchingPreviousOutput(string scenario)
    {
        var repository = RepositoryRoot();
        var fixtures = Path.GetFullPath(Path.Combine(repository, "artifacts", "tests", "package-validation"));
        var fixture = Path.Combine(fixtures, Guid.NewGuid().ToString("N"));
        var provider = Path.Combine(fixture, "provider");
        var output = Path.Combine(fixture, "output");
        Directory.CreateDirectory(output);
        try
        {
            Write(output, "previous.txt", "conservar salida");
            if (scenario == "missing-utils") Write(provider, "sapnco.dll", "conservar proveedor");
            if (scenario == "missing-main") Write(provider, "sapnco_utils.dll", "conservar proveedor");
            var (exitCode, message) = await RunPowerShell(Path.Combine(repository, "build.ps1"),
                "-OutputDirectory", output, "-SapNcoDirectory", provider);
            Assert.NotEqual(0, exitCode);
            Assert.Contains("El puente SAP no se omite", message);
            Assert.Equal("conservar salida", await File.ReadAllTextAsync(Path.Combine(output, "previous.txt")));
            Assert.Single(Directory.EnumerateFiles(output));
        }
        finally
        {
            Assert.StartsWith(fixtures + Path.DirectorySeparatorChar, Path.GetFullPath(fixture), StringComparison.OrdinalIgnoreCase);
            Directory.Delete(fixture, recursive: true);
        }
    }
}
