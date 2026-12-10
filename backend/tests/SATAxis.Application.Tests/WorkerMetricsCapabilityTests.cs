using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using SATAxis.Api.Controllers;
using SATAxis.Api.Security;
using SATAxis.Application.Auth;

namespace SATAxis.Application.Tests;

public sealed class WorkerMetricsCapabilityTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void SessionCapabilityMatchesTheMetricsEndpointAuthorization(bool canRead, bool canReadMetrics)
    {
        var type = typeof(ExecutionQueueController);
        var grants = new List<string>();
        if (canRead) grants.Add(WorkerPermissions.Read);
        if (canReadMetrics) grants.Add(WorkerPermissions.ReadMetrics);

        var requirements = type.GetCustomAttributes<ResourcePermissionAttribute>()
            .Concat(type.GetMethod(nameof(ExecutionQueueController.Metrics))!.GetCustomAttributes<ResourcePermissionAttribute>())
            .SelectMany(attribute => attribute.GetRequirements()).OfType<ResourcePermissionRequirement>().ToArray();
        Assert.Equal(2, requirements.Length);
        var allowed = requirements.All(requirement => requirement.AnyOf.Any(grants.Contains));
        var user = new CurrentSysUserDto(Guid.NewGuid(), "prueba", "prueba@example.invalid", "Prueba", [])
            { ResourcePermissionKeys = grants };
        Assert.Equal(canRead && canReadMetrics, allowed);
        Assert.Equal(allowed, user.CanReadWorkerMetrics);
        var json = JsonSerializer.SerializeToElement(user, new JsonSerializerOptions(JsonSerializerDefaults.Web)
            { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault });
        Assert.Equal(allowed, json.GetProperty("canReadWorkerMetrics").GetBoolean());
    }
}
