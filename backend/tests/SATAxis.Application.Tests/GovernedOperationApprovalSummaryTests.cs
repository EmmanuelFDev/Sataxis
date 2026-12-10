using System.Text.Json;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed class GovernedOperationApprovalSummaryTests
{
    [Theory]
    [InlineData(1, 0, "Pending")]
    [InlineData(0, 1, "Pending")]
    [InlineData(1, 1, "Pending")]
    [InlineData(0, 0, "NotRequired")]
    [InlineData(1, 0, "Approved")]
    [InlineData(0, 1, "Approved")]
    [InlineData(1, 0, "Rejected")]
    [InlineData(0, 1, "Rejected")]
    public void EachOperationKeepsItsOwnApprovalRequirement(int deactivation, int attributes, string status)
    {
        var (task, requirements) = Proposal(deactivation, attributes);
        var flows = requirements.Where(item => item.RequiredApprovalCount > 0).Select(item => Flow(task, item, status)).ToArray();
        var summaries = GovernedOperationApprovalSummaryFactory.Create(task, requirements, flows);
        Assert.Equal(2, summaries.Count);
        foreach (var summary in summaries)
        {
            var required = summary.OperationType == "Deactivate" ? deactivation : attributes;
            Assert.Equal(required, summary.RequiredApprovalCount);
            Assert.Equal(required == 0 ? "NotRequired" : status, summary.Status);
            Assert.Equal(required > 0 && status == "Approved" ? required : 0, summary.ApprovalCount);
        }
        Assert.Equal("Desactivación", summaries[0].OperationLabel);
        Assert.Equal("Edición", summaries[1].OperationLabel);
    }

    [Fact]
    public void PartialApprovalAndLaterRejectionPreserveTheEarlierVote()
    {
        var (task, requirements) = Proposal(1, 2);
        var first = Flow(task, requirements[0], "Approved");
        var second = Flow(task, requirements[1], "Pending"); second.CurrentLevel = 2;
        var pending = GovernedOperationApprovalSummaryFactory.Create(task, requirements, [first, second]);
        Assert.Equal("Approved", pending[0].Status);
        Assert.Equal("Pending", pending[1].Status); Assert.Equal(1, pending[1].ApprovalCount);
        second.Status = "Rejected";
        var rejected = GovernedOperationApprovalSummaryFactory.Create(task, requirements, [first, second]);
        Assert.Equal("Approved", rejected[0].Status);
        Assert.Equal("Rejected", rejected[1].Status); Assert.Equal(1, rejected[1].ApprovalCount);
    }

    [Fact]
    public void MissingHistoricalStaleAndDuplicatedWorkflowsNeverBecomeApprovedOrNotRequired()
    {
        var (task, requirements) = Proposal(1, 0);
        var stale = Flow(task, requirements[0], "Approved"); stale.ProposalHash = "otra-propuesta";
        var previous = Flow(task, requirements[0], "Approved"); previous.IsCurrent = false;
        var deleted = Flow(task, requirements[0], "Approved"); deleted.IsDeleted = true;
        var unrelated = Flow(task, requirements[0], "Approved"); unrelated.SourceId = Guid.NewGuid();
        var missing = GovernedOperationApprovalSummaryFactory.Create(task, requirements, [stale, previous, deleted, unrelated]);
        Assert.Equal("Unavailable", missing[0].Status); Assert.Equal(0, missing[0].ApprovalCount);
        Assert.Equal("NotRequired", missing[1].Status);
        var duplicated = GovernedOperationApprovalSummaryFactory.Create(task, requirements,
            [Flow(task, requirements[0], "Approved"), Flow(task, requirements[0], "Approved")]);
        Assert.Equal("Unavailable", duplicated[0].Status);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("{\"operationTypes\":[\"Deactivate\",\"UpdateAttributes\"]}")]
    [InlineData("{\"approvalRequirements\":[],\"operationTypes\":[\"Deactivate\",\"UpdateAttributes\"]}")]
    public void InvalidOrIncompleteHistoryDoesNotInventPerOperationApprovalStates(string payload)
        => Assert.Empty(GovernedOperationApprovalSummaryFactory.ReadRequirements(payload));

    private static (ExecutionQueueItem Task, IReadOnlyList<ModelChangeApprovalRequirement> Requirements) Proposal(int deactivation, int attributes)
    {
        var requirements = new[] { Requirement("Deactivate", deactivation), Requirement("UpdateAttributes", attributes) };
        var payload = JsonSerializer.Serialize(new { entityType = "Person", governanceEntityType = "Person",
            operationTypes = new[] { "Deactivate", "UpdateAttributes" },
            businessPolicyScopes = new[] { new ModelChangePolicyScope("Person", "Deactivate"), new ModelChangePolicyScope("Person", "UpdateAttributes") },
            approvalRequirements = requirements }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        return (new ExecutionQueueItem { EntityType = "Person", JobType = "AgilePersonLifecycle", PayloadJson = payload },
            GovernedOperationApprovalSummaryFactory.ReadRequirements(payload));
    }
    private static ModelChangeApprovalRequirement Requirement(string operation, int count) => new(operation, Guid.NewGuid(), operation,
        null, "Governed", count, false, Enumerable.Range(0, count).Select(_ => new ApprovalLevelDefinition { UserId = Guid.NewGuid() }).ToArray(), "Person");
    private static ApprovalWorkflow Flow(ExecutionQueueItem task, ModelChangeApprovalRequirement requirement, string status)
        => new() { SourceType = "Model", SourceId = task.PublicId, OperationType = requirement.FlowKey,
            ProposalHash = AccessChangeTaskApprovalState.ComputePayloadHash(task.PayloadJson), Status = status,
            CurrentLevel = status == "Approved" ? requirement.RequiredApprovalCount + 1 : 1, Levels = requirement.ApprovalLevels.ToList() };
}
