using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal static class PersonDefinitionModelCommand
{
    internal const string Creation = "PersonCreationModel";
    internal const string OrganizationalAssignment = "PersonOrganizationalAssignmentCreation";
    internal const string PrimaryAssignment = "PersonOrganizationalAssignmentPrimary";
    internal const string AdditionalRole = "PersonAdditionalLaborRoleCreation";
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal static bool IsPersonScope(string? variant, string entity, string operation) => variant switch
    {
        Creation => entity == nameof(Person) && operation == ExecutionOperationTypes.Create
            || entity is nameof(PersonOrganizationalAssignment) or nameof(PersonAdditionalLaborRoleAssignment) or nameof(PersonAgileRoleAssignment)
                && operation == ExecutionOperationTypes.AssignRelation,
        OrganizationalAssignment => entity == nameof(PersonOrganizationalAssignment) && operation == ExecutionOperationTypes.AssignRelation,
        AdditionalRole => entity == nameof(PersonAdditionalLaborRoleAssignment) && operation == ExecutionOperationTypes.AssignRelation,
        PersonDeletionDefinition.Variant => entity == nameof(Person) && operation == ExecutionOperationTypes.Delete
            || entity == nameof(Account) && operation is ExecutionOperationTypes.Delete or ExecutionOperationTypes.Deactivate,
        _ => false
    };

    internal static async Task<AccessChangeTaskDto> PrepareAsync<TEntity, TDefinition>(SataxisDbContext db,
        IAccessChangeTaskApplicationService tasks, TEntity entity, long personId, string variant,
        TDefinition definition, string beforeJson, string dependencies, IReadOnlyList<ModelChangePolicyScope> scopes,
        string label, CancellationToken ct, IReadOnlyList<AccessChangeExecutionResource>? resources = null, string? reason = null,
        IReadOnlyList<string>? requiredPermissions = null) where TEntity : PublicEntity
    {
        var first = scopes[0];
        var result = await tasks.PrepareEntityAsync(new(typeof(TEntity).Name, entity.Id,
            ExecutionQueueTypes.FormalOrganizationLifecycle, first.OperationType, label, reason,
            beforeJson, JsonSerializer.Serialize(definition, Json), [personId], OperationVariant: variant,
            Resources: resources, ModelDefinitionJson: dependencies, OperationTypes: scopes.Select(x => x.OperationType).Distinct().ToArray(),
            GovernanceEntityType: first.EntityType == typeof(TEntity).Name ? null : first.EntityType,
            PolicyScopes: variant == PrimaryAssignment ? null : scopes, RequiredResourcePermissionKeys: requiredPermissions), ct);
        var task = GovernedCatalogCommand.RequireTask(result, "No se pudo registrar el cambio completo de Identidad y sus asignaciones.");
        var id = await ExecutionQueueDependencyQuery.ReadCommitted(db).Where(x => x.PublicId == task.Id).Select(x => x.Id).SingleAsync(ct);
        await GovernedCommandApplicationCheckpoint.CaptureAsync<TEntity>(db, id, entity.Id, ct);
        return task;
    }

    internal static void RequireScopes(JsonElement payload, IReadOnlyList<ModelChangePolicyScope> scopes)
    {
        var declared = ModelChangeApprovalRequirements.Read(payload);
        if (declared.Count == 0 && scopes.Count == 1)
        {
            var entity = payload.TryGetProperty("governanceEntityType", out var governance) && governance.ValueKind == JsonValueKind.String
                ? governance.GetString() : payload.GetProperty("entityType").GetString();
            if (entity == scopes[0].EntityType && payload.GetProperty("operationType").GetString() == scopes[0].OperationType) return;
        }
        var expected = payload.TryGetProperty("businessPolicyScopes", out _)
            ? ModelBusinessActionScopes.Resolve(scopes, payload) : scopes;
        if (!declared.Select(x => x.FlowKey).ToHashSet(StringComparer.Ordinal).SetEquals(expected.Select(x => x.Key)))
            throw new InvalidOperationException("Las aprobaciones no cubren todas las operaciones del guardado completo de la Identidad.");
    }

    internal static async Task RequireNoPendingAsync(SataxisDbContext db, long personId, CancellationToken ct, long? exceptTask = null)
    {
        if (await GovernedCatalogCommand.PendingAsync(db, nameof(Person), personId, ct, exceptTask))
            throw new ResourceVersionConflictException("La Identidad tiene un cambio pendiente; resuélvalo antes de registrar otra definición.");
    }

    internal static async Task RequireAssignmentAdmissionAsync(SataxisDbContext db, long personId,
        Guid? pairId, Guid? roleId, CancellationToken ct)
    {
        var dependencies = await PersonDefinitionDependencies.AssignmentAsync(db, personId, pairId, roleId, ct);
        await ModelChangeAdmissionGuard.RequireProposalAsync(db, new(nameof(Person), personId, "",
            ExecutionOperationTypes.AssignRelation, "Comprobar asignación de Identidad", null, "{}", "{}", [personId],
            OperationVariant: PrimaryAssignment, ModelDefinitionJson: dependencies), ct);
    }
}
