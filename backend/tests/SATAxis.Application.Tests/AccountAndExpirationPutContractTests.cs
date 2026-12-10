using System.Text.Json;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Tests;

public sealed class AccountAndExpirationPutContractTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Theory]
    [InlineData("personId")]
    [InlineData("technicalPlatformId")]
    [InlineData("accountType")]
    [InlineData("isDeleted")]
    [InlineData("externalAccountId")]
    public void AccountPatchDoesNotAdmitOwnershipLifecycleOrExternalIdentity(string field)
        => Assert.Throws<JsonException>(() => PartialUpdateContract<PutAccountRequest>.Read(
            JsonSerializer.SerializeToElement(new { rowVersion = "AAAAAAAAAAE=", changes = new Dictionary<string, object?> { [field] = null } }), Json));

    [Theory]
    [InlineData("sourceType")]
    [InlineData("sourceId")]
    [InlineData("isOverride")]
    [InlineData("requiredApprovalCount")]
    [InlineData("endDate")]
    public void ExpirationPolicyDoesNotAdmitSourceMovementOrExpirationCommands(string field)
        => Assert.Throws<JsonException>(() => PartialUpdateContract<PutAgileExpirationPolicyRequest>.Read(
            JsonSerializer.SerializeToElement(new { rowVersion = "AAAAAAAAAAE=", changes = new Dictionary<string, object?> { [field] = null } }), Json));

    [Fact]
    public void ContractsOnlyShareTechnicalMetadataAndRequireCompletePut()
    {
        Assert.Equal(typeof(PutRequest), typeof(PutAccountRequest).BaseType);
        Assert.Equal(typeof(PutRequest), typeof(PutAgileExpirationPolicyRequest).BaseType);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<PutAccountRequest>("{\"rowVersion\":\"AAAAAAAAAAE=\",\"username\":\"cuenta\"}", Json));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<PutAgileExpirationPolicyRequest>("{\"rowVersion\":\"AAAAAAAAAAE=\",\"policy\":\"Automatic\"}", Json));
    }

    [Fact]
    public void AccountPatchKeepsReasonOutsideChangesAndPreservesOmittedMembers()
    {
        var before = new PutAccountRequest { RowVersion = LogicalResourceVersion.Encode(1), Username = "cuenta", Domain = "DOM",
            IsPrivileged = true, Notes = "Notas", Status = "Active" };
        var patch = PartialUpdateContract<PutAccountRequest>.Read(JsonSerializer.SerializeToElement(new
            { rowVersion = before.RowVersion, operationReason = "Revisión", changes = new { isPrivileged = false, notes = (string?)null } }), Json);
        var after = PartialUpdateContract<PutAccountRequest>.Apply(before, patch, Json);
        Assert.False(after.IsPrivileged); Assert.Null(after.Notes); Assert.Equal("DOM", after.Domain); Assert.Equal("cuenta", after.Username);
        Assert.Equal("Revisión", after.OperationReason);
        var missingReason = PartialUpdateContract<PutAccountRequest>.Read(JsonSerializer.SerializeToElement(new
            { rowVersion = before.RowVersion, changes = new { notes = "Nueva" } }), Json);
        Assert.Null(PartialUpdateContract<PutAccountRequest>.Apply(before, missingReason, Json).OperationReason);
        Assert.Throws<JsonException>(() => PartialUpdateContract<PutAccountRequest>.Read(JsonSerializer.SerializeToElement(new
            { rowVersion = before.RowVersion, changes = new { reason = "No es un atributo" } }), Json));
    }

    [Fact]
    public void AccountPatchAcceptsStatusAndPreservesOmittedMembers()
    {
        var before = new PutAccountRequest
        {
            RowVersion = LogicalResourceVersion.Encode(1),
            Username = "cuenta",
            Domain = "DOM",
            IsPrivileged = true,
            Notes = "Notas",
            Status = "Active"
        };
        var patch = PartialUpdateContract<PutAccountRequest>.Read(JsonSerializer.SerializeToElement(new
        {
            rowVersion = before.RowVersion,
            operationReason = "Baja operativa",
            changes = new { status = "Inactive" }
        }), Json);

        var after = PartialUpdateContract<PutAccountRequest>.Apply(before, patch, Json);

        Assert.Equal("Inactive", after.Status);
        Assert.Equal("Baja operativa", after.OperationReason);
        Assert.Equal("cuenta", after.Username);
        Assert.Equal("DOM", after.Domain);
        Assert.True(after.IsPrivileged);
        Assert.Equal("Notas", after.Notes);
    }
}
