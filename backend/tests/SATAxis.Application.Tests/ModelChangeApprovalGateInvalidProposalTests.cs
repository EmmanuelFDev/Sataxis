using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class ModelChangeApprovalGateInvalidProposalTests
{
    [Theory]
    [InlineData("JSON inválido")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("{\"requiredApprovalCount\":\"uno\"}")]
    [InlineData("{\"requiredApprovalCount\":-1}")]
    [InlineData("{\"policyScopes\":{}}")]
    [InlineData("{\"businessPolicyScopes\":[{\"entityType\":\"Person\",\"operationType\":\"UpdateAttributes\"}]}")]
    public void InvalidProposalCannotAuthorizeApplicationEvenWithoutPersistedFlows(string payload)
    {
        Assert.False(ModelChangeApprovalGate.IsSatisfied(new ExecutionQueueItem { PayloadJson = payload }, []));
    }
}
