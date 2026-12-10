using System.Reflection;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.Controllers;
using SATAxis.Application.Operations;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class AuditRetentionContractTests
{
    [Fact]
    public void AuditApiDoesNotExposePurgeWithoutAnApprovedArchivePolicy()
    {
        Assert.DoesNotContain(typeof(AuditLogsController).GetMethods(BindingFlags.Public | BindingFlags.Instance),
            method => method.GetCustomAttributes<HttpPostAttribute>()
                .Any(route => route.Template?.Equals("purge", StringComparison.OrdinalIgnoreCase) == true));
        Assert.Null(typeof(IAuditLogApplicationService).GetMethod("PurgeAsync"));
    }

    [Fact]
    public void InstallerDoesNotRequireRetentionSettingsWithoutAnExecutor()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "backend", "SATAxis.sln")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        var installer = File.ReadAllText(Path.Combine(directory!.FullName, "installer", "internal", "Invoke-SATAxisEnterpriseInstall.ps1"));
        var validationStart = installer.IndexOf("function Test-EnterpriseConfigurationConsole", StringComparison.Ordinal);
        var validationEnd = installer.IndexOf("function ConvertFrom-SATAxisJsonResponse", validationStart, StringComparison.Ordinal);
        Assert.True(validationStart >= 0 && validationEnd > validationStart);
        var validation = installer[validationStart..validationEnd];

        Assert.DoesNotContain("EvidenceRetentionDays", validation, StringComparison.Ordinal);
        Assert.DoesNotContain("AuditLogRetentionDays", validation, StringComparison.Ordinal);
        Assert.DoesNotContain("WorkerLogRetentionDays", validation, StringComparison.Ordinal);
    }
}
