using System.Text.Json;
using SATAxis.Application.Notifications;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class NotificationResultMetricsTests
{
    [Fact]
    public void FrozenMetricsDoNotReplaceTheCapturedContextOrChangeItsText()
    {
        const string original = "{\"Version\":1,\"Context\":{\"Operation\":\"Crear\",\"Resource\":\"A: B; C · D\"}}";
        var captured = NotificationResultMetricsStorage.Capture(original, [new("Trabajos derivados",3,1,2)]);
        using var parsed = JsonDocument.Parse(captured!);
        Assert.Equal("A: B; C · D", parsed.RootElement.GetProperty("Context").GetProperty("Resource").GetString());
        var metric = Assert.Single(NotificationResultMetricsStorage.Read(captured));
        Assert.Equal(3, metric.Total); Assert.Equal(2, metric.Failed);
        Assert.Empty(NotificationResultMetricsStorage.Read(original));
        Assert.Equal(original, NotificationResultMetricsStorage.Capture(original, []));
        Assert.Equal("{malformado", NotificationResultMetricsStorage.Capture("{malformado", [new("Tareas",1)]));
    }

    [Fact]
    public void AccessClassesStaySeparateAndAdministrativeClosureIsNotPhysicalVerification()
    {
        var rows = new[] {
            new AccessRemediationTask {Id=1,AccountId=10,RemediationType="UnverifiedExternalIdentity",Status="Failed"},
            new AccessRemediationTask {Id=2,AccountId=10,RemediationType="GrantPermission",Status="Verified",IsDryRunOnly=false},
            new AccessRemediationTask {Id=3,AccountId=10,RemediationType="GrantPermission",Status="Closed"},
            new AccessRemediationTask {Id=4,AccountId=10,RemediationType="GrantPermission",Status="Verified",IsDryRunOnly=true},
        };
        var metrics = NotificationResultCounts.AccessMetrics(rows);
        Assert.Equal(1, metrics.Single(row=>row.Label=="Cuentas del alcance").Total);
        Assert.Equal(1, metrics.Single(row=>row.Label=="Comprobaciones de identidad externa").Failed);
        var access = metrics.Single(row=>row.Label=="Tareas de acceso");
        Assert.Equal(3,access.Total); Assert.Equal(1,access.Completed); Assert.Equal(2,access.Warnings);
    }

    [Theory]
    [InlineData(null)] [InlineData("[]")] [InlineData("{malformado")] [InlineData("{\"ResultMetrics\":[null]}")]
    public void MissingOrUnreadableHistoricalMetricsDoNotInventCounts(string? json)
        => Assert.Empty(NotificationResultMetricsStorage.Read(json));
}
