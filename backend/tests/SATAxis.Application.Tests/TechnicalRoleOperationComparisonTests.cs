using System.Text.Json;
using System.Text.Json.Nodes;
using SATAxis.Application.TechnicalAccess;

namespace SATAxis.Application.Tests;

public sealed class TechnicalRoleOperationComparisonTests
{
    [Fact]
    public void OnlyImplicitInheritedDefaultsCanBeIgnoredWhenComparingRoleOperations()
    {
        var inherited = new PutTechnicalRoleOperationRequest { OperationType = "Grant", ConfigurationSource = "Inherited" };
        Assert.True(PutTechnicalRoleOperationRequest.IsInheritedDefault(inherited));
        foreach (var (field, value) in new (string, JsonNode?)[]
        {
            ("ConfigurationSource", JsonValue.Create("Override")),
            ("ConfigurationSource", JsonValue.Create("Disabled")),
            ("Status", JsonValue.Create("Inactive")),
            ("ExecutionMode", JsonValue.Create("Automatic")),
            ("TargetScope", JsonValue.Create("RoleAndContents")),
            ("CommandTemplate", JsonValue.Create("comando")),
            ("TimeoutSeconds", JsonValue.Create(60)),
            ("MaxRetries", JsonValue.Create(0)),
            ("IdempotencyMode", JsonValue.Create("VerifyBeforeRetry"))
        })
        {
            var changed = JsonSerializer.SerializeToNode(inherited)!;
            changed[field] = value;
            Assert.False(PutTechnicalRoleOperationRequest.IsInheritedDefault(changed.Deserialize<PutTechnicalRoleOperationRequest>()!));
        }
    }
}
