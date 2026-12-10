using SATAxis.Application.Operations;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class PolicyActivationPopulationCheckpointTests
{
    [Fact]
    public void RoundTripNormalizesPopulationAndPreservesOtherResultProperties()
    {
        var json = new PolicyActivationPopulationCheckpoint("TechnicalRole", 7, [12, 9, 12])
            .Write("{\"progress\":25}");

        var checkpoint = PolicyActivationPopulationCheckpoint.Read(json)!;

        Assert.Equal("TechnicalRole", checkpoint.EntityType);
        Assert.Equal(7, checkpoint.EntityId);
        Assert.Equal(new long[] { 9, 12 }, checkpoint.PersonIds);
        Assert.Contains("\"progress\":25", json, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("{\"policyActivationPopulationCheckpoint\":null}")]
    [InlineData("{\"policyActivationPopulationCheckpoint\":{\"EntityType\":\"TechnicalRole\",\"EntityId\":0,\"PersonIds\":[]}}")]
    [InlineData("{\"policyActivationPopulationCheckpoint\":{\"EntityType\":\"TechnicalRole\",\"EntityId\":7,\"PersonIds\":[0]}}")]
    public void InvalidCheckpointFailsClosed(string json)
    {
        Assert.Throws<InvalidOperationException>(() => PolicyActivationPopulationCheckpoint.Read(json));
    }
}
