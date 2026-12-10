using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class OperationReasonContextContinuationTests
{
    [Fact]
    public void DeviationReasonProvenanceIsInternalAndCannotBeProvidedByJson()
    {
        const string json = """
            {"comment":"Revisión","rowVersion":"AAAAAAAAAAA=","internalOperationReasonContext":{"origin":"HumanReused"}}
            """;
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var request = JsonSerializer.Deserialize<AccessDeviationActionRequest>(json, options)!;
        Assert.Null(request.InternalOperationReasonContext);
        var context = new OperationReasonContext("HumanReused", "Human", Guid.NewGuid(), "Human", Guid.NewGuid(), Guid.NewGuid(), true);
        var serialized = JsonSerializer.Serialize(request with { InternalOperationReasonContext = context }, options);
        using var document = JsonDocument.Parse(serialized);
        Assert.False(document.RootElement.TryGetProperty("internalOperationReasonContext", out _));
    }

    [Fact]
    public async Task CopiesReasonAndAuthorThroughExplicitContinuations()
    {
        var author = Guid.NewGuid();
        var rootId = Guid.NewGuid();
        var context = new OperationReasonContext("HumanCaptured", "Human", author, "Human", author, null, false);
        var payload = JsonSerializer.Serialize(new { reason = "Pedido del área", reasonContext = context });

        var first = OperationReasonContinuation.FromPayload(payload, rootId)!;
        var request = new AccessModelPersonReconciliationRequest(1, "ReconcileAccess", null, true, false,
            first.Reason, "request-1", ReasonContext: first.Context);
        var individualPayload = JsonSerializer.Serialize(request);
        var individual = OperationReasonContinuation.FromPayload(individualPayload, Guid.NewGuid())!;

        Assert.Equal("Pedido del área", individual.Reason);
        Assert.Equal("HumanReused", individual.Context.Origin);
        Assert.Equal(author, individual.Context.AuthorUserId);
        Assert.Equal(rootId, individual.Context.OriginTaskId);

        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"ReasonContinuation-{Guid.NewGuid():N}").Options;
        await using var db = new SataxisDbContext(options);
        var job = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            PayloadJson = individualPayload };
        db.ExecutionQueueItems.Add(job);
        await db.SaveChangesAsync();
        var actual = await OperationReasonContextStorage.FromOriginAsync(db, job.Id, first.Reason, true, default);
        Assert.Equal(author, actual!.AuthorUserId);
        Assert.Equal(rootId, actual.OriginTaskId);
        Assert.True(actual.Required);

        var different = await OperationReasonContextStorage.FromOriginAsync(db, job.Id, "Otro motivo", true, default);
        Assert.Equal("Unknown", different!.Origin);
        Assert.Null(different.AuthorUserId);
    }

    [Fact]
    public async Task DoesNotInferAnAuthorFromAnAncestorWithoutExplicitContext()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"ReasonWithoutContext-{Guid.NewGuid():N}").Options;
        await using var db = new SataxisDbContext(options);
        var author = Guid.NewGuid();
        var root = new ExecutionQueueItem { JobType = ExecutionQueueTypes.FormalOrganizationLifecycle,
            PayloadJson = JsonSerializer.Serialize(new { reason = "Pedido", reasonContext =
                new OperationReasonContext("HumanCaptured", "Human", author, "Human", author, null, false) }) };
        db.ExecutionQueueItems.Add(root);
        await db.SaveChangesAsync();
        var child = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            ParentExecutionQueueItemId = root.Id, PayloadJson = "{\"Reason\":\"Pedido\"}" };
        db.ExecutionQueueItems.Add(child);
        await db.SaveChangesAsync();

        var result = await OperationReasonContextStorage.FromOriginAsync(db, child.Id, "Pedido", false, default);
        Assert.Equal("Unknown", result!.Origin);
        Assert.Null(result.AuthorUserId);
    }

    [Fact]
    public void KeepsAbsentReasonAndInitiatorWithoutInventingAnAuthor()
    {
        var initiator = Guid.NewGuid();
        var context = new OperationReasonContext("Absent", "Human", initiator, "None", null, null, false);
        var payload = JsonSerializer.Serialize(new { reason = "", reasonContext = context });
        var result = OperationReasonContinuation.FromPayload(payload, Guid.NewGuid())!;
        Assert.Equal("", result.Reason);
        Assert.Equal("Absent", result.Context.Origin);
        Assert.Equal(initiator, result.Context.InitiatorUserId);
        Assert.Null(result.Context.AuthorUserId);
        var nullPayload = JsonSerializer.Serialize(new { reason = (string?)null, reasonContext = context });
        var missing = OperationReasonContinuation.FromPayload(nullPayload, Guid.NewGuid())!;
        Assert.Equal("", missing.Reason);
        Assert.Equal(initiator, missing.Context.InitiatorUserId);
    }

    [Fact]
    public async Task MissingOptionalReasonRemainsAbsentThroughOriginAndCanWaitForLaterApproval()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"ReasonAbsentOrigin-{Guid.NewGuid():N}").Options;
        await using var db = new SataxisDbContext(options);
        var initiator = Guid.NewGuid();
        var context = new OperationReasonContext("Absent", "Human", initiator, "None", null, null, false);
        var origin = new ExecutionQueueItem { JobType = ExecutionQueueTypes.PositionModelApplication,
            PayloadJson = JsonSerializer.Serialize(new { reason = (string?)null, reasonContext = context }) };
        db.ExecutionQueueItems.Add(origin);
        await db.SaveChangesAsync();

        var inherited = OperationReasonContinuation.FromPayload(origin.PayloadJson, origin.PublicId)!;
        Assert.Equal(string.Empty, inherited.Reason);
        Assert.Equal("Absent", inherited.Context.Origin);
        var derived = await OperationReasonContextStorage.FromOriginAsync(db, origin.Id, inherited.Reason, true, default);
        Assert.Equal("Absent", derived!.Origin);
        Assert.Null(derived.AuthorUserId);
        var waiting = OperationReasonContextStorage.Waiting([new ApprovalLevelDefinition { UserId = Guid.NewGuid() }],
            derived, origin.PublicId, initiator);
        Assert.True(waiting.Required);
        Assert.NotNull(waiting.DeferredApprovalLevels);
        Assert.Null(waiting.AuthorUserId);
    }

    [Fact]
    public void RejectsAnInvalidHumanContextInsteadOfInventingProvenance()
    {
        var context = new OperationReasonContext("HumanCaptured", "Human", null, "Human", null, null, false);
        var payload = JsonSerializer.Serialize(new { reason = "Pedido", reasonContext = context });
        Assert.Throws<InvalidOperationException>(() => OperationReasonContinuation.FromPayload(payload, Guid.NewGuid()));
    }
}
