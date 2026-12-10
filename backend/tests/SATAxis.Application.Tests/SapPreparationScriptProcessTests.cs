using System.Diagnostics;
using System.Text;

namespace SATAxis.Application.Tests;

public sealed class SapPreparationScriptProcessTests
{
    [Theory]
    [InlineData("Demo", true, false)]
    [InlineData("default", true, false)]
    [InlineData("Demo", false, false)]
    [InlineData("default", false, false)]
    [InlineData("Demo", false, true)]
    [InlineData("default", false, true)]
    public async Task BothEntryScriptsKeepPreparationCredentialsInPrivateInputAndPreserveSpanish(
        string set, bool readOnly, bool explicitCredential)
    {
        if (!OperatingSystem.IsWindows()) return;
        var repository = new DirectoryInfo(AppContext.BaseDirectory);
        while (repository is not null && !File.Exists(Path.Combine(repository.FullName, "tools", "SapTestDataSetup", "Program.cs")))
            repository = repository.Parent;
        Assert.NotNull(repository);
        var parent = Path.GetFullPath(Path.Combine(repository.FullName, "artifacts", "tests"));
        var root = Path.Combine(parent, "SapPreparationProcess-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(9));
        try
        {
            var scripts = Path.Combine(root, "scripts", "utilities", "development");
            Directory.CreateDirectory(scripts);
            foreach (var name in new[] { "Invoke-SATAxisTestPhysicalDrift.ps1", "Invoke-SATAxisDemoPhysicalDrift.ps1", "Invoke-SATAxisSapTestAccess.ps1", "Read-SATAxisSapPreparationCredential.ps1" })
                File.Copy(Path.Combine(repository.FullName, "scripts", "utilities", "development", name), Path.Combine(scripts, name));
            // Esta prueba comprueba exclusivamente el canal de credenciales.
            // La preparación SQL real tiene su prueba aislada; nunca conectar
            // este proceso simulado a la instalación de Mauro.
            File.WriteAllText(Path.Combine(scripts, "Set-SATAxisPhysicalDriftModel.ps1"),
                "function Initialize-SATAxisSapDriftModel { param($SetIdentifier,[switch]$SoloValidar) }", Encoding.UTF8);
            var binary = Path.Combine(root, "tools", "SapTestDataSetup", "bin", "Debug", "net48");
            Directory.CreateDirectory(binary);
            var source = Path.Combine(root, "FakePreparation.cs");
            await File.WriteAllTextAsync(source, FakePreparation, Encoding.UTF8, deadline.Token);
            var csc = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Microsoft.NET", "Framework64", "v4.0.30319", "csc.exe");
            var executable = Path.Combine(binary, "SATAxis.Sap.TestDataSetup.exe");
            var compilation = await Run(csc, ["/nologo", "/codepage:65001", "/r:System.Web.Extensions.dll", "/out:" + executable, source], deadline.Token);
            Assert.True(compilation.ExitCode == 0, compilation.Error);
            var nco = Path.Combine(root, "nco");
            Directory.CreateDirectory(nco);
            File.WriteAllBytes(Path.Combine(nco, "sapnco.dll"), []);
            File.WriteAllBytes(Path.Combine(nco, "sapnco_utils.dll"), []);
            var entry = set == "Demo" ? "Invoke-SATAxisDemoPhysicalDrift.ps1" : "Invoke-SATAxisTestPhysicalDrift.ps1";
            var invocation = readOnly ? "-SoloValidar" : "-Confirmacion 'APLICAR DESVIOS'" +
                (explicitCredential ? " -CredencialPreparacionSap $global:fixtureCredential" : "");
            // Sólo credenciales sintéticas. El auxiliar simulado no consulta SQL ni SAP.
            var wrapper = $$"""
                $ErrorActionPreference = 'Stop'
                [Console]::OutputEncoding = New-Object Text.UTF8Encoding($false)
                $global:promptCount = 0
                $global:fixtureCredential = New-Object Management.Automation.PSCredential('SAP*', (ConvertTo-SecureString 'Sintética-á-漢字-!' -AsPlainText -Force))
                function global:Get-Credential { throw 'No usar el diálogo de credenciales Windows para SAP.' }
                function global:Read-Host {
                    param([string]$Prompt, [switch]$AsSecureString)
                    $global:promptCount++
                    if ($AsSecureString) { return $global:fixtureCredential.Password }
                    return $global:fixtureCredential.UserName
                }
                function global:dotnet { $global:LASTEXITCODE = 0 }
                $PSDefaultParameterValues['*:SapNcoDirectory'] = '{{Quote(nco)}}'
                & '{{Quote(Path.Combine(scripts, entry))}}' -SoloSap {{invocation}}
                Write-Output "Consultas administrativas: $global:promptCount"
                """;
            var wrapperPath = Path.Combine(root, "Run.ps1");
            await File.WriteAllTextAsync(wrapperPath, wrapper, new UTF8Encoding(true), deadline.Token);
            var powershell = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");
            var result = await Run(powershell, ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", wrapperPath], deadline.Token);
            Assert.True(result.ExitCode == 0, result.Error + result.Output);
            Assert.Equal(4, result.Output.Split("Canal privado correcto", StringSplitOptions.None).Length - 1);
            foreach (var account in new[] { "JGARCIA", "LSOSA", "CSUAREZ", "FALVAREZ" })
                Assert.Contains("Canal privado correcto: " + set + " / " + account + (set == "default" ? "_PR1" : "") + ";", result.Output);
            Assert.Contains("Sólo lectura", result.Output);
            Assert.Contains("Consultas administrativas: " + (!readOnly && !explicitCredential ? "2" : "0"), result.Output);
            Assert.DoesNotContain("Sintética-á-漢字-!", result.Output + result.Error);
            Assert.DoesNotContain("Conexi¢n", result.Output + result.Error);
            if (!readOnly) Assert.Contains("[protegido]", result.Output);
        }
        finally
        {
            var resolved = Path.GetFullPath(root);
            Assert.StartsWith(parent + Path.DirectorySeparatorChar + "SapPreparationProcess-", resolved, StringComparison.OrdinalIgnoreCase);
            if (Directory.Exists(resolved)) Directory.Delete(resolved, recursive: true);
        }
    }

    private static string Quote(string value) => value.Replace("'", "''");

    private static async Task<(int ExitCode, string Output, string Error)> Run(string executable, string[] arguments, CancellationToken token)
    {
        using var process = new Process { StartInfo = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
            RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        } };
        foreach (var argument in arguments) process.StartInfo.ArgumentList.Add(argument);
        // Windows PowerShell debe resolver sus propios módulos, aunque dotnet
        // test haya sido lanzado desde PowerShell 7.
        process.StartInfo.Environment.Remove("PSModulePath");
        Assert.True(process.Start());
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(token);
            var error = process.StandardError.ReadToEndAsync(token);
            await process.WaitForExitAsync(token);
            return (process.ExitCode, await output, await error);
        }
        finally
        {
            if (!process.HasExited) { process.Kill(entireProcessTree: true); process.WaitForExit(2000); }
        }
    }

    private const string FakePreparation = """
        using System;
        using System.Collections;
        using System.Collections.Generic;
        using System.IO;
        using System.Text;
        using System.Web.Script.Serialization;
        internal static class Program
        {
            private static int Main(string[] args)
            {
                Console.OutputEncoding = new UTF8Encoding(false);
                const string secret = "Sintética-á-漢字-!";
                try
                {
                    foreach (string arg in args) if (arg.Contains(secret)) throw new Exception();
                    foreach (DictionaryEntry item in Environment.GetEnvironmentVariables())
                        if (Convert.ToString(item.Value).Contains(secret)) throw new Exception();
                    if (args.Length != 3 || !Console.IsInputRedirected) throw new Exception();
                    using (var input = new BinaryReader(Console.OpenStandardInput()))
                    {
                        int length = input.ReadInt32();
                        if (length <= 0 || length > 1048576) throw new Exception();
                        var data = input.ReadBytes(length);
                        var values = new JavaScriptSerializer().Deserialize<Dictionary<string,string>>(new UTF8Encoding(false, true).GetString(data));
                        bool readOnly = args[2] == "--validate";
                        if (values["username"] != (readOnly ? "" : "SAP*") || values["password"] != (readOnly ? "" : secret)) throw new Exception();
                        Console.WriteLine("Canal privado correcto: " + args[0] + " / " + args[1] + "; Sólo lectura: " + readOnly);
                        // Comprueba la redacción defensiva del PowerShell real.
                        if (!readOnly) Console.WriteLine("Diagnóstico sintético: " + secret);
                    }
                    return 0;
                }
                catch { Console.Error.WriteLine("Falló el contrato privado de preparación SAP."); return 1; }
            }
        }
        """;
}
