using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Nodes;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class GovernedProfileUpdateContractTests
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
    private const string Version = "AQIDBAUGBwg=";

    [Theory]
    [InlineData(typeof(PutPersonRequest))]
    [InlineData(typeof(PutPersonProfileRequest))]
    [InlineData(typeof(PutOrganizationUnitRequest))]
    [InlineData(typeof(PutOrganizationTreeNodeRequest))]
    public void PutRequiresEveryMemberIncludingNullablePropertiesAndVersion(Type type)
    {
        var complete = JsonSerializer.SerializeToNode(Activator.CreateInstance(type), type, Options)!.AsObject();
        var optional = new HashSet<string> { "operationReason" };
        if (type == typeof(PutPersonRequest) || type == typeof(PutPersonProfileRequest)) optional.Add("linkedUserAction");
        if (type == typeof(PutPersonProfileRequest)) optional.Add("terminationDate");
        var withoutCommandOptions = complete.DeepClone().AsObject();
        foreach (var name in optional) withoutCommandOptions.Remove(name);
        Assert.NotNull(JsonSerializer.Deserialize(withoutCommandOptions.ToJsonString(), type, Options));
        foreach (var name in complete.Select(x => x.Key).Where(name => !optional.Contains(name)).ToArray())
        {
            var missing = complete.DeepClone().AsObject();
            missing.Remove(name);
            Assert.Throws<JsonException>(() => JsonSerializer.Deserialize(missing.ToJsonString(), type, Options));
        }
        complete["isDeleted"] = true;
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize(complete.ToJsonString(), type, Options));
    }

    [Theory]
    [InlineData("id")]
    [InlineData("fullName")]
    [InlineData("isDeleted")]
    [InlineData("rowVersion")]
    [InlineData("roles")]
    public void PersonPatchDoesNotExposeIdentityAuditOrAssignments(string field)
        => Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<PatchRequest<PutPersonRequest>>(
            $$$"""{"rowVersion":"{{{Version}}}","changes":{"{{{field}}}":null}}""", Options));

    [Fact]
    public void PersonPatchMergesNullableClearWithoutChangingOmittedFields()
    {
        var current = new PutPersonRequest
        {
            RowVersion = Convert.FromBase64String(Version), EmployeeNumber = "D1", FirstName = "Nombre",
            LastName = "Apellido", EmploymentType = "Employee", EmploymentStatus = "Active", Notes = "Notas"
        };
        var patch = JsonSerializer.Deserialize<PatchRequest<PutPersonRequest>>(
            $$$"""{"rowVersion":"{{{Version}}}","changes":{"notes":null,"employmentStatus":"Inactive"}}""", Options)!;
        var merged = PartialUpdateContract<PutPersonRequest>.Apply(current, patch, Options);
        Assert.Null(merged.Notes);
        Assert.Equal(current.FirstName, merged.FirstName);
        Assert.Equal("Inactive", merged.EmploymentStatus);
        Assert.Equal(new[] { "notes", "employmentStatus" }, patch.RequestedProperties);
    }

    [Fact]
    public void UnitPatchCannotClearRequiredNameButCanClearParentAndResponsible()
    {
        var current = new PutOrganizationUnitRequest
        {
            RowVersion = Convert.FromBase64String(Version), Code = "D1", Name = "Unidad", Status = "Active",
            OrganizationUnitTypeId = Guid.NewGuid(), ParentId = Guid.NewGuid(), ResponsiblePersonId = Guid.NewGuid()
        };
        var clear = JsonSerializer.Deserialize<PatchRequest<PutOrganizationUnitRequest>>(
            $$$"""{"rowVersion":"{{{Version}}}","changes":{"parentId":null,"responsiblePersonId":null}}""", Options)!;
        var merged = PartialUpdateContract<PutOrganizationUnitRequest>.Apply(current, clear, Options);
        Assert.Null(merged.ParentId);
        Assert.Null(merged.ResponsiblePersonId);
        Assert.Equal(current.OrganizationUnitTypeId, merged.OrganizationUnitTypeId);
        var invalid = JsonSerializer.Deserialize<PatchRequest<PutOrganizationUnitRequest>>(
            $$$"""{"rowVersion":"{{{Version}}}","changes":{"name":null}}""", Options)!;
        Assert.Throws<ValidationException>(() => PartialUpdateContract<PutOrganizationUnitRequest>.Apply(current, invalid, Options));
    }

    [Fact]
    public void UnitPatchDistinguishesOmittedPositionsFromExplicitNullOrEmpty()
    {
        var current = new PutOrganizationUnitRequest
        {
            RowVersion = Convert.FromBase64String(Version), Code = "D1", Name = "Unidad", Status = "Active",
            OrganizationUnitTypeId = Guid.NewGuid(), Positions = null, PositionVersions = null
        };
        PutOrganizationUnitRequest Apply(string changes)
        {
            var patch = JsonSerializer.Deserialize<PatchRequest<PutOrganizationUnitRequest>>(
                "{\"rowVersion\":\"" + Version + "\",\"changes\":" + changes + "}", Options)!;
            return PartialUpdateContract<PutOrganizationUnitRequest>.Apply(current, patch, Options);
        }
        Assert.Null(Apply("{\"name\":\"Otra\"}").Positions);
        Assert.Empty(Apply("{\"positions\":null}").Positions!);
        Assert.Empty(Apply("{\"positions\":[]}").Positions!);
        var position = Guid.NewGuid();
        var nested = Apply("{\"positions\":[{\"positionId\":\"" + position + "\",\"laborRoleIds\":null}]}");
        Assert.Equal(position, Assert.Single(nested.Positions!).PositionId);
        Assert.Empty(nested.Positions![0].LaborRoleIds);
    }
}
