using System.Text.Json;
using System.Text.Json.Nodes;
using SATAxis.Application.Notifications;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Tests;

public sealed class OrganizationalNoticeApprovalHashTests
{
    [Fact]
    public void NotificationContextDoesNotRedefineTheApprovedBusinessOperation()
    {
        var original = JsonSerializer.Serialize(new { entityId = 17, operationType = "Move", modelDefinitionJson = "{\"target\":1}", reason = "Prueba" });
        var payload = JsonNode.Parse(original)!.AsObject();
        payload[OrganizationalNoticeContext.ProposalPayloadKey] = new JsonObject { ["PersonName"] = "Nombre congelado", ["Version"] = 1 };
        payload[OrganizationalNoticeContext.PayloadKey] = new JsonObject { ["Action"] = "CancelReturn", ["RestoredReturnAt"] = "2026-11-20T12:00:00Z" };
        Assert.Equal(AccessChangeTaskApprovalState.ComputePayloadHash(original), AccessChangeTaskApprovalState.ComputePayloadHash(payload.ToJsonString()));
        Assert.True(AccessChangeTaskApprovalState.PayloadsEquivalent(original, payload.ToJsonString()));
        payload["modelDefinitionJson"] = "{\"target\":2}";
        Assert.NotEqual(AccessChangeTaskApprovalState.ComputePayloadHash(original), AccessChangeTaskApprovalState.ComputePayloadHash(payload.ToJsonString()));
        Assert.False(AccessChangeTaskApprovalState.PayloadsEquivalent(original, payload.ToJsonString()));
    }

    [Fact]
    public void ANotificationNamedBusinessFieldInsideTheDefinitionStillChangesTheHash()
    {
        var original = JsonSerializer.Serialize(new { afterJson = new { organizationalNotice = "valor de negocio" } });
        var changed = JsonSerializer.Serialize(new { afterJson = new { organizationalNotice = "otro valor de negocio" } });
        Assert.NotEqual(AccessChangeTaskApprovalState.ComputePayloadHash(original), AccessChangeTaskApprovalState.ComputePayloadHash(changed));
    }

    [Fact]
    public void MalformedLegacyPayloadDoesNotBecomeAnEquivalentEmptyOperation()
    {
        var malformed = "historia inválida \"organizationalNotice\"";
        Assert.NotEqual(AccessChangeTaskApprovalState.ComputePayloadHash("{}"), AccessChangeTaskApprovalState.ComputePayloadHash(malformed));
        Assert.False(AccessChangeTaskApprovalState.PayloadsEquivalent("{}", malformed));
    }
}
