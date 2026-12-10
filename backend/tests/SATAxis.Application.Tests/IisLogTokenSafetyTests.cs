using Xunit;

namespace SATAxis.Application.Tests;

public sealed class IisLogTokenSafetyTests
{
    [Fact]
    public void InstallerRemovesUriQueryLoggingOnlyFromItsOwnSites()
    {
        var root = Directory.GetCurrentDirectory();
        while (!File.Exists(Path.Combine(root, "SATAxis.All.sln")))
        {
            root = Directory.GetParent(root)?.FullName
                ?? throw new InvalidOperationException("No se encontró la raíz del repositorio de prueba.");
        }
        var script = File.ReadAllText(Path.Combine(root, "installer", "internal", "Invoke-SATAxisEnterpriseInstall.ps1"));
        Assert.Contains("foreach ($site in $sites)", script, StringComparison.Ordinal);
        Assert.Contains("$sitePath = \"IIS:\\Sites\\$($site.Name)\"", script, StringComparison.Ordinal);
        Assert.Contains("Where-Object { $_ -and $_ -ne 'UriQuery' }", script, StringComparison.Ordinal);
        Assert.Contains("Set-ItemProperty -Path $sitePath -Name logFile -Value @{ logExtFileFlags = $safeLogFlags }", script, StringComparison.Ordinal);
        Assert.Contains("$configuredFlags -split ','", script, StringComparison.Ordinal);
    }
}
