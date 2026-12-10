using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Operations.ModelDefinitions;

namespace SATAxis.Application.Tests;

public sealed class ModelDefinitionContractTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Theory]
    [InlineData("Ausentes")]
    [InlineData("Nulos")]
    [InlineData("Vacíos")]
    [InlineData("Explícitos")]
    public async Task RestoredGovernanceDefinitionsPreserveSharedAndExplicitApprovalRules(string flowsState)
    {
        var level = new ApprovalLevelDefinition { UserId = Guid.NewGuid() };
        var flowId = Guid.NewGuid();
        var accessSnapshot = JsonSerializer.SerializeToNode(AccessGovernancePolicyDefinition.From(new()
        {
            Code = "PA", Name = "Política de acceso", RequiredApprovalCount = 1,
            AppliesToGrant = true, ApprovalLevels = [level],
            Flows = [new(flowId, "Alta de acceso", ["Grant"], [level])], Status = "Inactive"
        }), Json)!.AsObject();
        var actionSnapshot = JsonSerializer.SerializeToNode(ActionGovernancePolicyDefinition.From(new()
        {
            Code = "CM", Name = "Política de cambios", EntityType = nameof(Position), OperationTypes = ["Create"],
            ExecutionMode = "Governed", RequiredApprovalCount = 1, ApprovalLevels = [level],
            Flows = [new(flowId, "Alta de Posición", ["Create"], [level])], Status = "Inactive"
        }), Json)!.AsObject();
        foreach (var snapshot in new[] { accessSnapshot, actionSnapshot })
        {
            if (flowsState == "Ausentes") snapshot.Remove("flows");
            else if (flowsState == "Nulos") snapshot["flows"] = null;
            else if (flowsState == "Vacíos") snapshot["flows"] = new JsonArray();
        }

        var access = accessSnapshot.Deserialize<AccessGovernancePolicyDefinition>(Json)!.ToRequest(new byte[8]);
        var action = actionSnapshot.Deserialize<ActionGovernancePolicyDefinition>(Json)!.ToRequest(new byte[8]);
        Assert.NotNull(access.Flows);
        Assert.NotNull(action.Flows);
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var resolvedAccess = await new AccessCatalogPublicBoundaryService(db).ResolveAsync(access.ToSave());
        Assert.Equal(OperationStatus.Success, resolvedAccess.Status);
        var accessPolicy = Assert.IsType<AccessGovernancePolicy>(resolvedAccess.Value);
        var actionPolicy = new ActionGovernancePolicy();
        ActionGovernancePolicyDefinitionRules.Apply(actionPolicy, action.ToSave(), isNew: true);

        foreach (var flow in new[] { Assert.Single(accessPolicy.Flows), Assert.Single(actionPolicy.Flows) })
        {
            Assert.Equal(flowsState == "Explícitos" ? flowId : Guid.Empty, flow.Id);
            Assert.Equal(level.UserId, Assert.Single(flow.Levels).UserId);
        }
        Assert.Equal(1, accessPolicy.RequiredApprovalCount);
        Assert.Equal(1, actionPolicy.RequiredApprovalCount);
    }

    [Fact]
    public void ConnectorConfigurationRejectsReasonMetadataInsideChanges()
    {
        var current = new PutConnectorRequest { RowVersion = new byte[8], Code = "CON", Name = "Conector",
            TechnicalConnectionId = Guid.NewGuid(), Status = "Active", Configuration = new() };
        var patch = JsonSerializer.Deserialize<PatchRequest<PutConnectorRequest>>(
            "{\"rowVersion\":\"AAAAAAAAAAA=\",\"operationReason\":\"Motivo del guardado\",\"changes\":{\"configuration\":{\"nativeOperationsReason\":\"No es un atributo\"}}}", Json)!;
        Assert.Throws<JsonException>(() => PartialUpdateContract<PutConnectorRequest>.Apply(current, patch, Json));
        var configuration = JsonSerializer.SerializeToNode(current.Configuration, Json)!.AsObject();
        configuration["nativeOperationsReason"] = "No es un atributo";
        Assert.Throws<JsonException>(() => configuration.Deserialize<PutConnectorConfigurationRequest>(Json));
    }

    [Theory]
    [InlineData("{\"name\":\"Grupo\"}")]
    [InlineData("{\"name\":\"Grupo\",\"description\":\"\",\"rowVersion\":\"AQIDBAUGBwg=\"}")]
    public void InvalidDefinitionIsRejectedWithADomainErrorWithoutRelaxingItsSchema(string json)
    {
        const string message = "La definición del Grupo no es válida.";
        var error = Assert.Throws<InvalidOperationException>(() =>
            GovernedModelDefinitionJson.Read<MatrixGroupDefinition>(json, message, Json));
        Assert.Equal(message, error.Message); Assert.IsType<JsonException>(error.InnerException);
    }

    [Fact]
    public void RegistrationFailurePreservesTheRejectedContractExplanation()
    {
        const string cause = "La fotografía no conserva los atributos aprobados.";
        var error = Assert.Throws<InvalidOperationException>(() => GovernedCatalogCommand.RequireTask(
            UseCaseResponse.BadRequest(cause), "No se pudo registrar la propuesta."));
        Assert.Equal($"No se pudo registrar la propuesta. {cause}", error.Message);
    }

    [Fact]
    public void DefinitionGraphsDoNotDependOnHttpRequestsOrTheirMetadata()
    {
        var definitions = typeof(ConnectorDefinition).Assembly.GetTypes()
            .Where(type => type.Namespace == typeof(ConnectorDefinition).Namespace && type.Name.EndsWith("Definition"))
            .Concat([typeof(SecurityMatrixHeaderDefinition), typeof(OrganizationalAssignmentCreationDefinition),
                typeof(OrganizationalAssignmentPrimaryDefinition)]).ToArray();
        Assert.NotEmpty(definitions);
        var visited = new HashSet<Type>();
        foreach (var definition in definitions) Inspect(definition);

        void Inspect(Type type)
        {
            if (!visited.Add(type)) return;
            Assert.False(typeof(PutRequest).IsAssignableFrom(type), type.FullName);
            Assert.False(type.Name.EndsWith("Request"), type.FullName);
            if (type.IsArray) { Inspect(type.GetElementType()!); return; }
            foreach (var argument in type.GenericTypeArguments) Inspect(argument);
            if (type.Namespace?.StartsWith("SATAxis.", StringComparison.Ordinal) != true) return;
            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                Assert.DoesNotContain(property.Name, new[] { "OperationReason", "RowVersion", "RequestedProperties" });
                Inspect(property.PropertyType);
            }
        }
    }

    [Fact]
    public void ChangingTransportMetadataDoesNotChangeTheCapturedDefinition()
    {
        Verify(new PutMatrixGroupRequest { RowVersion = new byte[8], Name = "Grupo", Description = "", OperationReason = "Motivo inicial" }, MatrixGroupDefinition.From);
        Verify(new PutSysUserRequest { RowVersion = new byte[8], Username = "usuario", OperationReason = "Motivo inicial" }, SysUserDefinition.From);
        Verify(new PutSysGroupRequest { RowVersion = new byte[8], Code = "grupo", Name = "Grupo", GroupSource = "Internal", OperationReason = "Motivo inicial" }, SysGroupDefinition.From);
        Verify(new PutSysRoleRequest { RowVersion = new byte[8], Code = "rol", Name = "Rol", OperationReason = "Motivo inicial" }, SysRoleDefinition.From);

        static void Verify<TPut, TDefinition>(TPut request, Func<TPut, TDefinition> definition) where TPut : PutRequest
        {
            var changed = JsonSerializer.SerializeToNode(request, Json)!.AsObject();
            changed["rowVersion"] = Convert.ToBase64String([0, 0, 0, 0, 0, 0, 0, 2]);
            changed["operationReason"] = "Otro motivo humano";
            var other = changed.Deserialize<TPut>(Json)!;
            var snapshot = JsonSerializer.Serialize(definition(request), Json);
            Assert.Equal(snapshot, JsonSerializer.Serialize(definition(other), Json));
            var corrupt = JsonNode.Parse(snapshot)!.AsObject(); corrupt["operationReason"] = "No es un atributo";
            Assert.Throws<JsonException>(() => corrupt.Deserialize<TDefinition>(Json));
        }
    }

    [Fact]
    public void ConnectionDefinitionKeepsCredentialMarkersAndRestoresOnlyTheCapturedVersion()
    {
        var original = new byte[] { 0, 0, 0, 0, 0, 0, 0, 1 };
        var definition = TechnicalConnectionDefinition.From(new PutTechnicalConnectionRequest
        {
            RowVersion = original, Code = "SQL", Name = "Laboratorio", Type = "SqlServer", Status = "Active",
            TechnicalPlatformId = Guid.NewGuid(), Configuration = JsonSerializer.SerializeToElement(new { server = "localhost" }),
            Credentials = new() { ["password"] = "secreto-ficticio-de-prueba" }, OperationReason = "Rotación humana"
        });
        var snapshot = JsonSerializer.Serialize(definition, Json);
        Assert.DoesNotContain("secreto-ficticio-de-prueba", snapshot); Assert.DoesNotContain("Rotación humana", snapshot);
        Assert.DoesNotContain("rowVersion", snapshot);
        var restored = JsonSerializer.Deserialize<TechnicalConnectionDefinition>(snapshot, Json)!.ToRequest(original);
        Assert.Equal(original, restored.RowVersion); Assert.NotSame(original, restored.RowVersion);
        Assert.Equal("[REPLACEMENT_PENDING]", restored.Credentials!["password"]);
        Assert.Null(restored.OperationReason);
        var configured = TechnicalConnectionDefinition.From(new PutTechnicalConnectionRequest
        {
            RowVersion = original, Code = restored.Code, Name = restored.Name, Type = restored.Type,
            TechnicalPlatformId = restored.TechnicalPlatformId, Status = restored.Status, Description = restored.Description,
            Configuration = restored.Configuration, Credentials = new() { ["password"] = "[CONFIGURED]" }
        });
        Assert.Equal("[CONFIGURED]", configured.Credentials["password"]);
        Assert.NotEqual(JsonSerializer.Serialize(configured, Json), snapshot);
    }

    [Fact]
    public void ApplicationProposalKeepsNestedVersionsAndReasonsInItsCommandMetadata()
    {
        var key = Guid.NewGuid(); var app = new SaveBusinessApplicationRequest("APP", "Aplicación", "", "Medium", null, null, "Active", "Quarterly");
        var request = new SaveBusinessApplicationDefinitionRequest(app, "versión-aplicación", [],
            [new(key, null, "Create", new("ROL", "Rol", null, null, "", "Medium", "Active", [], "versión-definición", "Motivo del rol"), "versión-cambio")], "Motivo del agregado");
        var definition = BusinessApplicationDefinition.From(request);
        var metadata = ApplicationDefinitionCommandMetadata.From(request);
        var snapshot = JsonSerializer.Serialize(definition, Json);
        Assert.DoesNotContain("Motivo", snapshot); Assert.DoesNotContain("versión", snapshot);
        var restored = JsonSerializer.Deserialize<BusinessApplicationDefinition>(snapshot, Json)!.ToRequest(request.RowVersion, metadata);
        Assert.Equal(request.Reason, restored.Reason); Assert.Equal(request.RowVersion, restored.RowVersion);
        Assert.Equal(request.Roles[0].RowVersion, restored.Roles[0].RowVersion);
        Assert.Equal(request.Roles[0].Definition!.RowVersion, restored.Roles[0].Definition!.RowVersion);
        Assert.Equal(request.Roles[0].Definition!.Reason, restored.Roles[0].Definition!.Reason);
    }
}
