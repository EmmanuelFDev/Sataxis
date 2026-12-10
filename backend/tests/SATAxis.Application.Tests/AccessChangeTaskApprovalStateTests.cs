using SATAxis.Application.Operations;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class AccessChangeTaskApprovalStateTests
{
    [Fact]
    public void EquivalentPayloadsIgnoreWhitespaceAndPropertyOrder()
    {
        const string current = "{\"entityId\":7,\"changes\":[1,2]}";
        const string incoming = "{ \"changes\": [1, 2], \"entityId\": 7 }";

        Assert.True(AccessChangeTaskApprovalState.PayloadsEquivalent(current, incoming));
    }

    [Fact]
    public void ChangedPayloadInvalidatesEquivalence()
    {
        const string current = "{\"entityId\":7,\"changes\":[1,2]}";
        const string incoming = "{\"entityId\":7,\"changes\":[1,3]}";

        Assert.False(AccessChangeTaskApprovalState.PayloadsEquivalent(current, incoming));
    }

    [Fact]
    public void PayloadHashIsStableForThePersistedPayload()
    {
        const string payload = "{\"entityId\":7,\"changes\":[1,2]}";

        var first = AccessChangeTaskApprovalState.ComputePayloadHash(payload);
        var second = AccessChangeTaskApprovalState.ComputePayloadHash(payload);
        var changed = AccessChangeTaskApprovalState.ComputePayloadHash("{\"entityId\":7,\"changes\":[1,3]}");

        Assert.Equal(first, second);
        Assert.NotEqual(first, changed);
    }
}
