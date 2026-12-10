using System.Text.Json;
using System.Text.Json.Nodes;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed class GovernancePolicyPutContractTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Theory]
    [InlineData("entityType")]
    [InlineData("executionMode")]
    [InlineData("createdAt")]
    [InlineData("isDeleted")]
    public void AccessPolicyRejectsForeignOrCommandFields(string field)
        => Assert.Throws<JsonException>(() => PartialUpdateContract<PutAccessGovernancePolicyRequest>.Read(
            JsonSerializer.SerializeToElement(new { rowVersion = "AAAAAAAAAAE=", changes = new Dictionary<string, object?> { [field] = "ajeno" } }), Json));

    [Theory]
    [InlineData("connectorId")]
    [InlineData("requiresEvidence")]
    [InlineData("appliesToGrant")]
    [InlineData("createdAt")]
    [InlineData("isDeleted")]
    public void ActionPolicyRejectsForeignFields(string field)
        => Assert.Throws<JsonException>(() => PartialUpdateContract<PutActionGovernancePolicyRequest>.Read(
            JsonSerializer.SerializeToElement(new { rowVersion = "AAAAAAAAAAE=", changes = new Dictionary<string, object?> { [field] = "ajeno" } }), Json));

    [Fact]
    public void PutRequiresEveryEditableMemberAndEachContractHasOnlyTheTechnicalBase()
    {
        foreach (var type in new[] { typeof(PutAccessGovernancePolicyRequest), typeof(PutActionGovernancePolicyRequest), typeof(PutActionGovernanceSettingsRequest) })
        {
            Assert.Equal(typeof(PutRequest), type.BaseType);
            var json = (JsonObject)JsonSerializer.SerializeToNode(Activator.CreateInstance(type), type, Json)!;
            json["rowVersion"] = "AAAAAAAAAAE=";
            if (type == typeof(PutActionGovernancePolicyRequest)) json["operationTypes"] = new JsonArray("Create");
            foreach (var field in json.Select(pair => pair.Key).ToArray())
            {
                if (field is "operationReason" || type == typeof(PutActionGovernancePolicyRequest)
                    && field is "operationType" or "operationTypes" or "executionMode") continue;
                var missing = (JsonObject)json.DeepClone(); missing.Remove(field);
                Assert.Throws<JsonException>(() => JsonSerializer.Deserialize(missing.ToJsonString(), type, Json));
            }
            json["unknown"] = true;
            Assert.Throws<JsonException>(() => JsonSerializer.Deserialize(json.ToJsonString(), type, Json));
        }
    }

    [Fact]
    public void ActionPolicyPutRequiresAnExplicitOperationSelection()
    {
        var put = new PutActionGovernancePolicyRequest
        {
            RowVersion = new byte[8], Code = "CM", Name = "Política", EntityType = "Position",
            ExecutionMode = "Governed", Status = "Active"
        };
        var json = JsonSerializer.SerializeToNode(put, Json)!.AsObject();
        json.Remove("operationType");
        json.Remove("operationTypes");
        Assert.Throws<JsonException>(() => json.Deserialize<PutActionGovernancePolicyRequest>(Json));
        json["operationType"] = "Create";
        Assert.Equal(new[] { "Create" }, json.Deserialize<PutActionGovernancePolicyRequest>(Json)!.ToSave().SelectedOperations());
        json.Remove("operationType");
        json["operationTypes"] = new JsonArray("Activate", "Create");
        Assert.Equal(new[] { "Activate", "Create" }, json.Deserialize<PutActionGovernancePolicyRequest>(Json)!.ToSave().SelectedOperations());
    }

    [Theory]
    [InlineData("{\"name\":\"Nueva\"}", "Activate,Create")]
    [InlineData("{\"operationTypes\":[\"Delete\",\"Create\"]}", "Delete,Create")]
    [InlineData("{\"operationTypes\":null}", "")]
    [InlineData("{\"operationTypes\":[]}", "")]
    [InlineData("{\"operationType\":\"Delete\"}", "Delete")]
    public void ActionPolicyPatchReplacesOnlyAnExplicitOperationSelection(string changes, string expected)
    {
        var current = new PutActionGovernancePolicyRequest
        {
            Code = "A", Name = "Política", EntityType = "Position", OperationTypes = ["Activate", "Create"],
            ExecutionMode = "Governed", Status = "Active"
        };
        using var payload = JsonDocument.Parse("{\"rowVersion\":\"AAAAAAAAAAE=\",\"changes\":" + changes + "}");
        var patch = PartialUpdateContract<PutActionGovernancePolicyRequest>.Read(payload.RootElement, Json);
        var after = PartialUpdateContract<PutActionGovernancePolicyRequest>.Apply(current, patch, Json);

        Assert.Equal(expected, string.Join(',', after.ToSave().SelectedOperations()));
        Assert.Equal(new[] { "Activate", "Create" }, current.OperationTypes);
    }

    [Fact]
    public void ActionPolicyPatchAppliesNewLevelsToAnExistingSharedFlow()
    {
        var previous = new ApprovalLevelDefinition { UserId = Guid.NewGuid() };
        var next = new ApprovalLevelDefinition { UserId = Guid.NewGuid() };
        var current = new PutActionGovernancePolicyRequest
        {
            Code = "CM", Name = "Política", EntityType = "Position", OperationTypes = ["Create"],
            ExecutionMode = "Governed", Status = "Inactive", RequiredApprovalCount = 1,
            ApprovalLevels = [previous], Flows = ApprovalPolicyFlows.FromSharedLevels([previous])
        };
        var payload = JsonSerializer.SerializeToElement(new
        {
            rowVersion = "AAAAAAAAAAE=", changes = new { approvalLevels = new[] { next } }
        }, Json);

        var patch = PartialUpdateContract<PutActionGovernancePolicyRequest>.Read(payload, Json);
        var after = PartialUpdateContract<PutActionGovernancePolicyRequest>.Apply(current, patch, Json).ToSave();

        Assert.Equal(next.UserId, Assert.Single(after.ApprovalLevels!).UserId);
        Assert.Empty(after.Flows!);
        Assert.Equal(previous.UserId, Assert.Single(Assert.Single(current.Flows).Levels).UserId);
    }

    [Fact]
    public void ActionPolicyPatchPreservesBaseReasonModeAndCommandReasonSeparately()
    {
        var current = new PutActionGovernancePolicyRequest
        {
            RowVersion = Convert.FromBase64String("AAAAAAAAAAE="), Code = "A", Name = "Política",
            EntityType = "Position", OperationType = "Create", ExecutionMode = "Governed",
            OperationReasonMode = "Required", Status = "Inactive"
        };
        var payload = JsonSerializer.SerializeToElement(new
        {
            rowVersion = "AAAAAAAAAAE=", operationReason = "Cambio solicitado", changes = new { name = "Nueva" }
        });
        var patch = PartialUpdateContract<PutActionGovernancePolicyRequest>.Read(payload, Json);
        var after = PartialUpdateContract<PutActionGovernancePolicyRequest>.Apply(current, patch, Json);
        Assert.Equal("Required", after.OperationReasonMode);
        Assert.Equal("Cambio solicitado", after.OperationReason);
        Assert.Equal("Required", after.ToSave().OperationReasonMode);
        Assert.Equal(new[] { "name" }, patch.RequestedProperties);
    }

    [Fact]
    public void PatchPreservesUnsentFieldsAndAcceptsFalseZeroAndExplicitNull()
    {
        var current = new PutAccessGovernancePolicyRequest
        {
            RowVersion = Convert.FromBase64String("AAAAAAAAAAE="), Code = "A", Name = "Política",
            Status = "Inactive",
            RequiresEvidence = true, RequiredApprovalCount = 2,
            AppliesToGrant = true, AppliesToRevoke = true, ConnectorId = Guid.NewGuid()
        };
        var request = PartialUpdateContract<PutAccessGovernancePolicyRequest>.Read(JsonSerializer.SerializeToElement(new
        { rowVersion = "AAAAAAAAAAE=", changes = new { requiresEvidence = false, requiredApprovalCount = 0, connectorId = (Guid?)null } }), Json);
        var after = PartialUpdateContract<PutAccessGovernancePolicyRequest>.Apply(current, request, Json);
        Assert.False(after.RequiresEvidence);
        Assert.Equal(0, after.RequiredApprovalCount);
        Assert.Null(after.ConnectorId);
        Assert.NotNull(current.ConnectorId);
        Assert.True(current.RequiresEvidence);
        Assert.Throws<JsonException>(() => PartialUpdateContract<PutAccessGovernancePolicyRequest>.Read(
            JsonSerializer.SerializeToElement(new { rowVersion = "AAAAAAAAAAE=", changes = new { requiresJustification = false } }), Json));
    }

    [Fact]
    public void AccessPolicyPatchAcceptsStatusAndGlobalScopeConfirmation()
    {
        var current = new PutAccessGovernancePolicyRequest
        {
            RowVersion = Convert.FromBase64String("AAAAAAAAAAE="), Code = "A", Name = "Política",
            Status = "Inactive", RequiresEvidence = true,
            RequiredApprovalCount = 2, AppliesToGrant = true, AppliesToRevoke = true
        };
        var request = PartialUpdateContract<PutAccessGovernancePolicyRequest>.Read(JsonSerializer.SerializeToElement(new
        {
            rowVersion = "AAAAAAAAAAE=",
            changes = new { status = "Active", confirmGlobalScope = true }
        }), Json);

        var after = PartialUpdateContract<PutAccessGovernancePolicyRequest>.Apply(current, request, Json);

        Assert.Equal("Active", after.Status);
        Assert.True(after.ConfirmGlobalScope);
        Assert.Equal("A", after.Code);
        Assert.Equal("Política", after.Name);
    }
}
