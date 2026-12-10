using System.Text.Json;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Application.Tests;

public sealed class ModelFieldDeltaTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private sealed record Profile(string Name, string? Description);

    [Theory]
    [InlineData("{}", 1655, true)]
    [InlineData("", 1655, true)]
    [InlineData("{}", 0, false)]
    [InlineData("{\"accessRemediationTaskId\":1655,\"isDryRun\":false}", 1655, true)]
    [InlineData("{\"accessRemediationTaskId\":\"1655\"}", 1655, true)]
    [InlineData("{\"accessRemediationTaskId\":1656}", 1655, false)]
    [InlineData("{\"accessRemediationTaskId\":null}", 1655, false)]
    [InlineData("{\"accessRemediationTaskId\":1656,\"accessRemediationTaskId\":1655}", 1655, false)]
    [InlineData("null", 1655, false)]
    [InlineData("{", 1655, false)]
    public void AccountContinuationRequiresTheSameRemediationAsTheWorker(string payload, long entityId, bool matches)
    {
        var child = new ExecutionQueueItem { EntityId = entityId, PayloadJson = payload };
        Assert.Equal(matches, ModelChangeAdmissionGuard.MatchesRemediationTarget(child));
    }

    [Fact]
    public void TemplateFieldsAreIndependentOnlyForNewLabelsAndNeverForAnotherReplacement()
    {
        var description = new UpdateIntent(["description"], ["description"]);
        var fields = new UpdateIntent(["fields"], ["fields"]);
        string Payload(UpdateIntent change, bool parts) => JsonSerializer.Serialize(new
            { fieldDeltaVersion = 1, templateParts = parts, updateIntent = change });
        Assert.True(ModelFieldDelta.IndependentTemplate(Payload(description, true), fields));
        Assert.True(ModelFieldDelta.IndependentTemplate(Payload(fields, true), description));
        Assert.False(ModelFieldDelta.IndependentTemplate(Payload(fields, true), fields));
        Assert.False(ModelFieldDelta.IndependentTemplate(Payload(description, false), fields));
        Assert.False(ModelFieldDelta.IndependentTemplate(Payload(fields, true), new(["matrixType"], ["matrixType"])));
        Assert.False(ModelFieldDelta.IndependentTemplate("{}", description));
    }

    [Fact]
    public void AReturnMustStillBelongToTheSameMovementAndNotHaveStarted()
    {
        var at = DateTimeOffset.Parse("2026-12-15T12:00:00+00:00");
        var movement = new PersonOrganizationalMovement { Id = 17, TargetAssignmentId = 22, ReturnAssignmentId = 31 };
        var next = new ExecutionQueueItem
        {
            EntityId = 31, OperationType = ExecutionOperationTypes.Move, Status = ExecutionQueueStatuses.Scheduled,
            PayloadJson = JsonSerializer.Serialize(new { movementId = 17, previousAssignmentId = 22, transitionAt = at, isReturn = true })
        };
        Assert.True(ModelChangeAdmissionGuard.MatchesReturn(next, movement, at));
        Assert.False(ModelChangeAdmissionGuard.MatchesReturn(next, movement, at.AddSeconds(1)));
        next.Attempts = 1;
        Assert.False(ModelChangeAdmissionGuard.MatchesReturn(next, movement, at));
        next.Attempts = 0;
        next.Status = ExecutionQueueStatuses.Running;
        Assert.False(ModelChangeAdmissionGuard.MatchesReturn(next, movement, at));
        next.Status = ExecutionQueueStatuses.Paused;
        movement.ReturnAssignmentId = 32;
        Assert.False(ModelChangeAdmissionGuard.MatchesReturn(next, movement, at));
        movement.ReturnAssignmentId = 31;
        next.PayloadJson = "{";
        Assert.False(ModelChangeAdmissionGuard.MatchesReturn(next, movement, at));
    }

    [Theory]
    [InlineData("description", "campaignName", "Name")]
    [InlineData("campaignName", "description", "Description")]
    public void DraftLabelsKeepTheOtherEditAndValidateTheWholeScope(string field, string peer, string peerProperty)
    {
        const string before = """{"Name":"C","Description":"D","OwnerPersonId":7,"Scope":{"campaignName":"C","description":"D","targets":[1,2]}}""";
        var current = System.Text.Json.Nodes.JsonNode.Parse(before)!;
        current[peerProperty] = "actual";
        current["Scope"]![peer] = "actual";
        CertificationWorkbenchApplicationService.RequireDraftEvidence(before, current.ToJsonString(), field);
        var draft = new CertificationCampaign { Name = current["Name"]!.GetValue<string>(),
            Description = current["Description"]!.GetValue<string>(), ScopeJson = current["Scope"]!.ToJsonString() };
        CertificationWorkbenchApplicationService.SetDraftLabel(draft, new() { CampaignName = "nuevo", Description = null }, field);
        Assert.Equal("actual", field == "description" ? draft.Name : draft.Description);
        using var persisted = JsonDocument.Parse(draft.ScopeJson);
        Assert.Equal("actual", persisted.RootElement.GetProperty(peer).GetString());
        Assert.Equal(2, persisted.RootElement.GetProperty("targets").GetArrayLength());
        Assert.Equal(field == "description" ? null : "nuevo", persisted.RootElement.GetProperty(field).GetString());
        void Rejected() => Assert.Throws<ResourceVersionConflictException>(() =>
            CertificationWorkbenchApplicationService.RequireDraftEvidence(before, current.ToJsonString(), field));
        current["OwnerPersonId"] = 8;
        Rejected();
        current["OwnerPersonId"] = 7;
        current["Scope"]!["targets"]![0] = 3;
        Rejected();
        current["Scope"]!["targets"]![0] = 1;
        current["Scope"]![field] = "otro";
        Rejected();
    }

    [Fact]
    public void PersonNotesAndContactPreserveOneAnotherButNeverReplaceAConcurrentContact()
    {
        var person = new Person { FirstName = "Ana", LastName = "Paz", EmployeeNumber = "17", Notes = "uno", RowVersion = new byte[8] };
        var original = PersonUpdateSnapshot.Capture(person);
        var note = original with { Notes = "dos" };
        var contact = original with { FirstName = "María" };
        var notesIntent = new UpdateIntent(["notes"], ["notes"]);
        var nameIntent = new UpdateIntent(["firstName"], ["firstName"]);
        var expected = contact with { Notes = "dos" };
        Assert.Equal(expected, ModelFieldDelta.MergePerson(original, note, contact, notesIntent));
        Assert.Equal(expected, ModelFieldDelta.MergePerson(original, contact, note, nameIntent));
        Assert.Throws<ResourceVersionConflictException>(() => ModelFieldDelta.MergePerson(original, contact, original with { Email = "otro@example.invalid" }, nameIntent));
        Assert.Throws<ResourceVersionConflictException>(() => ModelFieldDelta.MergePerson(original, note, original with { CompanyId = 7 }, notesIntent));
        var payload = JsonSerializer.Serialize(new { fieldDeltaVersion = 1, operationVariant = "LocalPersonProfile", updateIntent = nameIntent });
        Assert.True(ModelFieldDelta.IndependentPersonProfile(payload, notesIntent));
        Assert.False(ModelFieldDelta.IndependentPersonProfile(payload, new UpdateIntent(["email"], ["email"])));
    }

    [Fact]
    public void EditSignalUsesTheSameIntentAsAdmissionInBothSerializations()
    {
        var proposal = new { fieldDeltaVersion = 1, updateIntent = new UpdateIntent(["description"], ["description"]) };
        Assert.True(ModelFieldDelta.AllowsProfileEdit(JsonSerializer.SerializeToElement(proposal)));
        Assert.True(ModelFieldDelta.AllowsProfileEdit(JsonSerializer.SerializeToElement(proposal, Web)));
        Assert.False(ModelFieldDelta.AllowsProfileEdit(JsonSerializer.SerializeToElement(new { proposal.updateIntent })));
        Assert.False(ModelFieldDelta.AllowsProfileEdit(JsonSerializer.SerializeToElement(new { fieldDeltaVersion = 1, updateIntent = "bad" })));
        Assert.False(ModelFieldDelta.AllowsProfileEdit(JsonSerializer.SerializeToElement(new
        {
            fieldDeltaVersion = 1, updateIntent = new UpdateIntent(["name", "description"], ["name", "description"])
        })));
    }

    [Fact]
    public void IndependentChangesPreserveActualValuesAndRejectOverlappingWrites()
    {
        var before = new Profile("Anterior", "Texto");
        var edit = new UpdateIntent(["name", "description"], ["description"]);
        var actual = before with { Name = "Vigente" };
        Assert.Equal(new Profile("Vigente", null), ModelFieldDelta.Merge(before, before with { Description = null }, actual, edit, Web));
        Assert.Throws<ResourceVersionConflictException>(() =>
            ModelFieldDelta.Merge(before, before with { Description = null }, actual with { Description = "Otro" }, edit, Web));
        var payload = JsonSerializer.Serialize(new { fieldDeltaVersion = 1, updateIntent = edit });
        Assert.True(ModelFieldDelta.Independent(payload, new(["name"], ["name"]), ["name", "description"]));
        Assert.False(ModelFieldDelta.Independent(payload, edit, ["name", "description"]));
        Assert.False(ModelFieldDelta.Independent("{}", edit, ["name", "description"]));
    }

    [Fact]
    public void ReplayedPersonMustKeepOperationScopeAndIdempotency()
    {
        var scope = new PolicyAccessReconciliationScope([], [], [12]);
        var request = new AccessModelPersonReconciliationRequest(21, "Reconcile", null, true, false, "Motivo", "k", ReconciliationScope: scope);
        static ExecutionQueueItem Child(AccessModelPersonReconciliationRequest operation)
            => new() { EntityId = 21, ParentExecutionQueueItemId = 74, PayloadJson = JsonSerializer.Serialize(operation) };
        var stored = Child(request);
        ExecutionQueueModelRegistration.RequireSameContinuation(stored, Child(request with { PersonName = "Etiqueta nueva" }));
        foreach (var change in new[] { request with { PersonId = 22 }, request with { IdempotencyKey = "otro" },
            request with { DryRun = true }, request with { Execute = false }, request with { ReconciliationScope = null },
            request with { ReconciliationScope = scope with { TechnicalPermissionIds = [13] } } })
            Assert.Throws<InvalidOperationException>(() => ExecutionQueueModelRegistration.RequireSameContinuation(stored, Child(change)));
        stored.PayloadJson = "{";
        Assert.Throws<InvalidOperationException>(() => ExecutionQueueModelRegistration.RequireSameContinuation(stored, Child(request)));
    }

    [Fact]
    public void OnlyMatchingPersonAndFrozenTargetsCanReleaseReferences()
    {
        var scope = new PolicyAccessReconciliationScope([], [], [12]);
        var checkpoint = new PolicyAccessReconciliationCheckpoint(nameof(OrganizationUnit), 74,
            new Dictionary<long, PolicyAccessReconciliationScope> { [21] = scope });
        var operation = new AccessModelPersonReconciliationRequest(21, "Reconcile", null, true, false, "", "k", ReconciliationScope: scope);
        var child = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            EntityType = nameof(Person), EntityId = 21, PayloadJson = JsonSerializer.Serialize(operation) };
        Assert.True(ModelChangeAdmissionGuard.MatchesContinuation(child, checkpoint));
        Assert.False(ModelChangeAdmissionGuard.MatchesContinuation(child, checkpoint with { PopulationResolved = false }));
        child.PayloadJson = JsonSerializer.Serialize(operation with { PersonId = 22 });
        Assert.False(ModelChangeAdmissionGuard.MatchesContinuation(child, checkpoint));
        child.PayloadJson = JsonSerializer.Serialize(operation with { ReconciliationScope = scope with { TechnicalPermissionIds = [13] } });
        Assert.False(ModelChangeAdmissionGuard.MatchesContinuation(child, checkpoint));
        child.PayloadJson = "{}";
        Assert.False(ModelChangeAdmissionGuard.MatchesContinuation(child, checkpoint));
    }
}
