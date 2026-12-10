using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.Controllers;
using SATAxis.Application.Agile;
using SATAxis.Application.Common;

namespace SATAxis.Application.Tests;

public sealed class AgilePutContractTests
{
    [Theory]
    [InlineData(typeof(PutAgileTribeRequest))]
    [InlineData(typeof(PutAgileSquadRequest))]
    [InlineData(typeof(PutAgileChapterRequest))]
    [InlineData(typeof(PutAgileGuildRequest))]
    [InlineData(typeof(PutAgileRoleRequest))]
    [InlineData(typeof(SaveAgileStructureRequest))]
    [InlineData(typeof(SaveAgileRoleModelRequest))]
    public void AgileModelStatusContractsOnlyAcceptActiveAndInactive(Type type)
    {
        var attribute = type.GetProperty("Status")!.GetCustomAttribute<RegularExpressionAttribute>()
            ?? type.GetConstructors().SelectMany(constructor => constructor.GetParameters())
                .SingleOrDefault(parameter => parameter.Name == "Status")?.GetCustomAttribute<RegularExpressionAttribute>();

        Assert.NotNull(attribute);
        Assert.True(attribute.IsValid("Activo"));
        Assert.True(attribute.IsValid("Inactivo"));
        Assert.True(attribute.IsValid("Active"));
        Assert.True(attribute.IsValid("Inactive"));
        Assert.False(attribute.IsValid("Pausado"));
        Assert.False(attribute.IsValid("Paused"));
        Assert.False(attribute.IsValid("Temporal"));
        Assert.False(attribute.IsValid("Draft"));
        Assert.False(attribute.IsValid("Archived"));
    }

    [Fact]
    public void AgileModelStatusGuardRejectsResidualStatusesOutsideTheHttpContract()
    {
        AgileModelStatuses.EnsureValid("Activo");
        AgileModelStatuses.EnsureValid("Inactivo");

        Assert.Throws<InvalidOperationException>(() => AgileModelStatuses.EnsureValid("Pausado"));
        Assert.Throws<InvalidOperationException>(() => AgileModelStatuses.EnsureValid("Paused"));
        Assert.Throws<InvalidOperationException>(() => AgileModelStatuses.EnsureValid("Temporal"));
        Assert.Throws<InvalidOperationException>(() => AgileModelStatuses.EnsureValid("Draft"));
    }

    [Fact]
    public void StructureRoleConfigurationOnlyAcceptsActiveAndInactive()
    {
        foreach (var type in new[]
                 {
                     typeof(SaveAgileStructureRoleConfigurationRequest),
                     typeof(PutAgileStructureRoleConfigurationRequest)
                 })
        {
            var attribute = type.GetProperty("Status")!.GetCustomAttribute<RegularExpressionAttribute>();

            Assert.NotNull(attribute);
            Assert.True(attribute.IsValid("Activo"));
            Assert.True(attribute.IsValid("Inactivo"));
            Assert.False(attribute.IsValid("Temporal"));
            Assert.False(attribute.IsValid("Active"));
            Assert.False(attribute.IsValid("Inactive"));
            Assert.False(attribute.IsValid("Draft"));
            Assert.False(attribute.IsValid("Archived"));
        }

        AgileStructureRoleConfigurationStatuses.EnsureValid("Activo");
        AgileStructureRoleConfigurationStatuses.EnsureValid("Inactivo");
        Assert.Throws<InvalidOperationException>(() => AgileStructureRoleConfigurationStatuses.EnsureValid("Temporal"));
        Assert.Throws<InvalidOperationException>(() => AgileStructureRoleConfigurationStatuses.EnsureValid("Active"));
        Assert.Throws<InvalidOperationException>(() => AgileStructureRoleConfigurationStatuses.EnsureValid("Archived"));
    }

    [Theory]
    [InlineData(typeof(PutAgileTribeRequest), "code,name,status,description,ownerPersonId,sponsorOrganizationUnitId,validFrom,validTo,businessProcessIds")]
    [InlineData(typeof(PutAgileSquadRequest), "code,name,status,objective,tribeId,productOwnerPersonId,technicalLeadPersonId,functionalOwnerPersonId,validFrom,validTo")]
    [InlineData(typeof(PutAgileChapterRequest), "code,name,status,description,ownerPersonId")]
    [InlineData(typeof(PutAgileGuildRequest), "code,name,status,description,ownerPersonId")]
    [InlineData(typeof(PutAgileRoleRequest), "name,description,status,validFrom,validTo")]
    public void EachEntityOwnsAllItsBusinessFieldsAndRequiresThemInPut(Type type, string members)
    {
        Assert.Equal(typeof(PutRequest), type.BaseType); // Sólo metadatos técnicos compartidos, no un DTO Agile padre.
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var declared = type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Select(property => JsonNamingPolicy.CamelCase.ConvertName(property.Name));
        Assert.Equal(members.Split(',').Order(), declared.Order());
        var json = JsonSerializer.SerializeToNode(Activator.CreateInstance(type), type, options)!.AsObject();
        foreach (var member in members.Split(','))
        {
            var missing = json.DeepClone().AsObject(); missing.Remove(member);
            Assert.Throws<JsonException>(() => missing.Deserialize(type, options));
        }
        var extra = json.DeepClone().AsObject(); extra["isDeleted"] = false;
        Assert.Throws<JsonException>(() => extra.Deserialize(type, options));
        extra = json.DeepClone().AsObject(); extra["updatedAt"] = null;
        Assert.Throws<JsonException>(() => extra.Deserialize(type, options));
    }

    [Theory]
    [InlineData("UpdateTribe", typeof(PutAgileTribeRequest))]
    [InlineData("UpdateSquad", typeof(PutAgileSquadRequest))]
    [InlineData("UpdateChapter", typeof(PutAgileChapterRequest))]
    [InlineData("UpdateGuild", typeof(PutAgileGuildRequest))]
    [InlineData("UpdateRoleModel", typeof(PutAgileRoleRequest))]
    [InlineData("UpdateStructureRoleConfiguration", typeof(PutAgileStructureRoleConfigurationRequest))]
    public void PublicPutActionsUseTheEntityDto(string method, Type expected)
    {
        var controller = method == "UpdateRoleModel" ? typeof(AgileGovernanceController) : typeof(AgileEnterpriseController);
        var action = controller.GetMethod(method)!;
        Assert.Equal(expected, action.GetParameters().Single(parameter => parameter.IsDefined(typeof(FromBodyAttribute))).ParameterType);
    }

    [Fact]
    public void PartialTribeValidatesTheWholeResultAndReplacesItsCollection()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var dto = new PutAgileTribeRequest { Code = "TR", Name = "Tribe", Status = "Activo", OwnerPersonId = Guid.NewGuid(),
            RowVersion = new byte[8], BusinessProcessIds = [Guid.NewGuid()], ValidFrom = new(2030, 1, 1, 0, 0, 0, TimeSpan.Zero) };
        PatchRequest<PutAgileTribeRequest> Patch(string changes) => JsonSerializer.Deserialize<PatchRequest<PutAgileTribeRequest>>(
            "{\"rowVersion\":\"AAAAAAAAAAA=\",\"changes\":" + changes + "}", options)!;
        var cleared = PartialUpdateContract<PutAgileTribeRequest>.Apply(dto, Patch("{\"businessProcessIds\":[],\"description\":\"\"}"), options);
        Assert.Empty(cleared.BusinessProcessIds);
        Assert.Equal(dto.Name, cleared.Name);
        Assert.Equal(new[] { "businessProcessIds", "description" }, cleared.RequestedProperties);
        Assert.Throws<ValidationException>(() => PartialUpdateContract<PutAgileTribeRequest>.Apply(dto, Patch("{\"validTo\":\"2020-01-01T00:00:00Z\"}"), options));
        Assert.Throws<ValidationException>(() => PartialUpdateContract<PutAgileTribeRequest>.Apply(dto, Patch("{\"ownerPersonId\":\"00000000-0000-0000-0000-000000000000\"}"), options));
        var id = Guid.NewGuid();
        Assert.Throws<ValidationException>(() => PartialUpdateContract<PutAgileTribeRequest>.Apply(dto,
            Patch(JsonSerializer.Serialize(new { businessProcessIds = new[] { id, id } })), options));
    }

    [Fact]
    public void PartialConfigurationPreservesIdentityCompositionAndValidity()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var item = new AgileStructureRoleConfigurationItem(
            Guid.NewGuid(), Guid.NewGuid(), "ROLE", "Rol Agile", "Chapter", Guid.NewGuid(), "Chapter",
            new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), new(2035, 12, 31, 0, 0, 0, TimeSpan.Zero),
            "Activo", [Guid.NewGuid()], [Guid.NewGuid()], 0, null, "", 1)
        { RowVersion = "AAAAAAAAAAA=" };
        PatchRequest<PutAgileStructureRoleConfigurationRequest> Patch(string changes) =>
            JsonSerializer.Deserialize<PatchRequest<PutAgileStructureRoleConfigurationRequest>>(
                "{\"rowVersion\":\"AAAAAAAAAAA=\",\"operationReason\":\"Desactivación del listado\",\"changes\":" + changes + "}", options)!;
        var updated = PartialUpdateContract<PutAgileStructureRoleConfigurationRequest>.Apply(
            PutAgileStructureRoleConfigurationRequest.From(item),
            Patch("{\"status\":\"Inactivo\"}"), options);
        var saved = updated.ToSaveRequest();
        Assert.Equal("Inactivo", saved.Status);
        Assert.Equal(item.StructureType, saved.StructureType);
        Assert.Equal(item.StructureId, saved.StructureId);
        Assert.Equal(item.AgileRoleId, saved.AgileRoleId);
        Assert.Equal(item.ValidFrom, saved.ValidFrom);
        Assert.Equal(item.ValidTo, saved.ValidTo);
        Assert.Equal(item.TechnicalRoleIds, saved.TechnicalRoleIds);
        Assert.Equal(item.TechnicalPermissionIds, saved.TechnicalPermissionIds);
        Assert.Equal(item.RowVersion, saved.RowVersion);
        Assert.Equal("Desactivación del listado", saved.Reason);
        Assert.Throws<JsonException>(() => PartialUpdateContract<PutAgileStructureRoleConfigurationRequest>.Apply(
            PutAgileStructureRoleConfigurationRequest.From(item), Patch("{\"isDeleted\":false}"), options));
        Assert.Throws<ValidationException>(() => PartialUpdateContract<PutAgileStructureRoleConfigurationRequest>.Apply(
            PutAgileStructureRoleConfigurationRequest.From(item), Patch("{\"status\":\"Temporal\"}"), options));
    }

    [Fact]
    public void ConfigurationPatchUsesTheEntityContractAndResourcePermissions()
    {
        var action = typeof(AgileEnterpriseController).GetMethod("PatchStructureRoleConfiguration")!;
        Assert.Equal("structureroleconfigurations/{id}", action.GetCustomAttribute<HttpPatchAttribute>()!.Template);
        Assert.Equal(typeof(PatchRequest<PutAgileStructureRoleConfigurationRequest>),
            action.GetParameters().Single(parameter => parameter.IsDefined(typeof(FromBodyAttribute))).ParameterType);
        var requirements = action.GetCustomAttributes<ResourcePermissionAttribute>()
            .SelectMany(attribute => attribute.GetRequirements()).OfType<ResourcePermissionRequirement>().ToArray();
        Assert.Contains(requirements, requirement => requirement.AnyOf.SequenceEqual([AgileRolePermissions.Read]));
        Assert.Contains(requirements, requirement => requirement.AnyOf.Contains(AgileRolePermissions.ChangeTechnicalComposition));
    }

    [Fact]
    public void AgilePatchSeparatesTheOperationReasonFromModifiedFields()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var request = JsonSerializer.Deserialize<PatchRequest<PutAgileTribeRequest>>(
            "{\"rowVersion\":\"AAAAAAAAAAA=\",\"operationReason\":\"Cambio de nombre\",\"changes\":{\"name\":\"Tribe nueva\"}}",
            options)!;
        var original = new PutAgileTribeRequest
        {
            Code = "TR", Name = "Tribe", Status = "Activo", OwnerPersonId = Guid.NewGuid(),
            RowVersion = new byte[8], BusinessProcessIds = []
        };
        var result = PartialUpdateContract<PutAgileTribeRequest>.Apply(original, request, options);
        Assert.Equal("Cambio de nombre", result.OperationReason);
        Assert.Equal(new[] { "name" }, result.RequestedProperties);
        Assert.Equal("Tribe nueva", result.Name);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<PatchRequest<PutAgileTribeRequest>>(
            "{\"rowVersion\":\"AAAAAAAAAAA=\",\"changes\":{\"name\":\"Tribe nueva\",\"reason\":\"Motivo anterior\"}}",
            options));
    }
}
