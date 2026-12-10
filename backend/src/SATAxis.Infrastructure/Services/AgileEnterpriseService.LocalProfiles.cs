using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Agile;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class AgileEnterpriseService
{
    internal const string LocalStructureProfileVariant = "AgileStructureProfileEdit";

    internal static bool IsLocalStructureProfile(string entityType, UpdateIntent? intent) =>
        intent is { ChangedProperties.Count: > 0 } && entityType switch
        {
            nameof(AgileTribe) => intent.ChangedProperties.All(property => property is "code" or "name" or "description"
                or "ownerPersonId" or "sponsorOrganizationUnitId" or "businessProcessIds"),
            nameof(AgileSquad) => intent.ChangedProperties.All(property => property is "code" or "name" or "objective"
                or "productOwnerPersonId" or "technicalLeadPersonId" or "functionalOwnerPersonId"),
            _ => false
        };

    private async Task<AccessChangeTaskDto> PrepareLocalStructureProfileAsync(string kind, long id, AgileStructureModel before,
        SaveAgileStructureRequest request, UpdateIntent intent, Guid submissionKey, CancellationToken ct)
    {
        var entity = await ReadLocalStructureAsync(kind, id, ct);
        UpdateVersion.RequireMatch(request.RowVersion, entity.RowVersion);
        var oldProfile = NormalizeLocalStructureProfile(kind, AgileStructureUpdateContract.FromModel(before));
        var newProfile = NormalizeLocalStructureProfile(kind, request);
        var service = (AccessChangeTaskApplicationService)_tasks;
        var type = $"Agile{kind}";
        var command = new PrepareEntityAccessChangeTaskRequest(type, id, ExecutionQueueTypes.OperationalCatalogLifecycle,
            ExecutionOperationTypes.UpdateAttributes, $"Actualizar datos de {before.Name}", request.Reason,
            SerializeProfile(oldProfile), SerializeProfile(newProfile), [], OperationVariant: LocalStructureProfileVariant,
            UpdateIntent: intent, BaseRowVersion: before.RowVersion);
        var proposal = entity switch
        {
            AgileTribe tribe => await service.RegisterLocalAsync(tribe, command, submissionKey, ct),
            AgileSquad squad => await service.RegisterLocalAsync(squad, command, submissionKey, ct),
            _ => throw new InvalidOperationException("La estructura Agile no admite esta edición directa.")
        };
        await ValidateLocalStructureOwnersAsync(request, intent, ct);
        var receipt = await service.LocalDetailAsync(proposal, ct);
        await _audit!.WriteCapturedChangeAsync("RequestModelChange", type, entity.PublicId, oldProfile, newProfile,
            context: new { TaskId = receipt.Id }, justification: OperationReasonContextStorage.ReadReason(proposal.PayloadJson) ?? "",
            required: OperationReasonContextStorage.ReadReused(proposal.PayloadJson, proposal.PublicId)?.Required == true,
            cancellationToken: ct);
        return receipt;
    }

    internal async Task<string> ApplyLocalStructureProfileAsync(ModelChangeRequest request, CancellationToken ct)
    {
        using var payload = JsonDocument.Parse(request.PayloadJson);
        var intent = payload.RootElement.GetProperty("updateIntent").Deserialize<UpdateIntent>();
        if (request.OperationType != ExecutionOperationTypes.UpdateAttributes || !IsLocalStructureProfile(request.EntityType, intent)
            || payload.RootElement.GetProperty("operationVariant").GetString() != LocalStructureProfileVariant)
            throw new InvalidOperationException("La solicitud no corresponde a una edición local de estructura Agile.");

        await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
        await PersonFunctionPolicyPersistence.AcquireHierarchyAsync(_db, ct);
        var kind = request.EntityType == nameof(AgileTribe) ? AgileStructureKinds.Tribe : AgileStructureKinds.Squad;
        var entity = await ReadLocalStructureAsync(kind, request.EntityId, ct);
        var change = ModelDefinitionApplication.FromRequest(request);
        var delta = ModelFieldDelta.Enabled(payload.RootElement);
        if (!delta) change.RequireVersion(entity.RowVersion);
        var current = await GetStructureByInternalIdAsync(kind, entity.Id, ct)
            ?? throw new InvalidOperationException("No se encontró la estructura Agile seleccionada.");
        var before = NormalizeLocalStructureProfile(kind, AgileStructureUpdateContract.FromModel(current));
        if (!delta) GovernedModelUpdateIntent.RequireSameJson(SerializeProfile(before), change.BeforeJson);
        var after = JsonSerializer.Deserialize<SaveAgileStructureRequest>(change.AfterJson, GovernedCatalogCommand.Json)
            ?? throw new InvalidOperationException("La solicitud no conserva la definición Agile aprobada.");
        if (delta) after = ModelFieldDelta.MergeProfile(change.BeforeJson, after, before, intent!, GovernedCatalogCommand.Json, request.EntityType);
        GovernedModelUpdateIntent.RequireChangedProperties(intent!, AgileStructureUpdateContract.Describe(kind, current, after).ChangedProperties);
        ValidateStructureRequest(kind, after);
        var resolved = await ResolveStructureRequestAsync(kind, after, entity.Id, ct);
        await ValidateReferencesAsync(kind, resolved, ct);
        await ValidateLocalStructureOwnersAsync(resolved, intent!, ct);

        var responsibilityBefore = await CatalogResponsibilityNotice.ReadAsync(_db, entity, ct);
        var changed = intent!.ChangedProperties;
        if (entity is AgileTribe tribe)
        {
            if (changed.Contains("code")) tribe.Code = resolved.Code;
            if (changed.Contains("name")) tribe.Name = resolved.Name;
            if (changed.Contains("description")) tribe.Description = resolved.Description;
            if (changed.Contains("ownerPersonId"))
            {
                tribe.TribeOwnerPersonId = resolved.InternalOwnerPersonId;
                tribe.TribeOwnerDisplayName = await ReadLocalPersonNameAsync(resolved.InternalOwnerPersonId, ct);
            }
            if (changed.Contains("sponsorOrganizationUnitId"))
            {
                tribe.SponsorOrganizationUnitId = resolved.InternalSponsorOrganizationUnitId;
                tribe.SponsorOrganizationUnitName = await _db.OrganizationUnits.IgnoreQueryFilters().AsNoTracking()
                    .Where(unit => unit.Id == resolved.InternalSponsorOrganizationUnitId && !unit.IsDeleted)
                    .Select(unit => unit.Name).SingleOrDefaultAsync(ct);
            }
            if (changed.Contains("businessProcessIds"))
            {
                var currentLinks = await _db.AgileTribeBusinessProcesses.IgnoreQueryFilters()
                    .Where(link => link.AgileTribeId == tribe.Id && !link.IsDeleted).ToListAsync(ct);
                ReplaceTribeBusinessProcesses(_db, tribe.Id, currentLinks, resolved.InternalBusinessProcessIds);
            }
        }
        else if (entity is AgileSquad squad)
        {
            if (changed.Contains("code")) squad.Code = resolved.Code;
            if (changed.Contains("name")) squad.Name = resolved.Name;
            if (changed.Contains("objective")) squad.Objective = resolved.Objective;
            if (changed.Contains("productOwnerPersonId"))
            {
                squad.ProductOwnerPersonId = resolved.InternalProductOwnerPersonId;
                squad.ProductOwnerDisplayName = await ReadLocalPersonNameAsync(resolved.InternalProductOwnerPersonId, ct);
            }
            if (changed.Contains("technicalLeadPersonId"))
            {
                squad.TechnicalLeadPersonId = resolved.InternalTechnicalLeadPersonId;
                squad.TechnicalLeadDisplayName = await ReadLocalPersonNameAsync(resolved.InternalTechnicalLeadPersonId, ct);
            }
            if (changed.Contains("functionalOwnerPersonId"))
            {
                squad.FunctionalOwnerPersonId = resolved.InternalFunctionalOwnerPersonId;
                squad.FunctionalOwnerDisplayName = await ReadLocalPersonNameAsync(resolved.InternalFunctionalOwnerPersonId, ct);
            }
        }
        entity.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        var effective = await GetStructureByInternalIdAsync(kind, entity.Id, ct)
            ?? throw new InvalidOperationException("No se pudo recuperar la estructura Agile vigente.");
        var applied = NormalizeLocalStructureProfile(kind, AgileStructureUpdateContract.FromModel(effective));
        var reason = OperationReasonContinuation.FromPayload(request.PayloadJson, request.PublicId)
            ?? throw new InvalidOperationException("La solicitud no conserva la procedencia del Motivo.");
        await _audit!.WriteOperationChangeAsync(request.OperationType, request.EntityType, entity.PublicId,
            before, applied, new { UpdateIntent = intent }, reason.Reason ?? "", reason.Context, ct,
            message: "Se aplicó la edición de la estructura Agile.");
        await CatalogResponsibilityNotice.CaptureAppliedAsync(_db, entity, [request.OperationType], ct,
            before: responsibilityBefore, beforeValues: before, request: request, afterValues: applied);
        return SerializeProfile(applied);
    }

    private async Task<PublicEntity> ReadLocalStructureAsync(string kind, long id, CancellationToken ct) => kind switch
    {
        AgileStructureKinds.Tribe => await _db.AgileTribes.SingleAsync(row => row.Id == id && !row.IsDeleted, ct),
        AgileStructureKinds.Squad => await _db.AgileSquads.SingleAsync(row => row.Id == id && !row.IsDeleted, ct),
        _ => throw new InvalidOperationException("La estructura Agile no admite esta edición directa.")
    };

    private async Task ValidateLocalStructureOwnersAsync(SaveAgileStructureRequest request, UpdateIntent intent, CancellationToken ct)
    {
        var owners = new (string Field, long? PersonId)[]
        {
            ("ownerPersonId", request.InternalOwnerPersonId), ("productOwnerPersonId", request.InternalProductOwnerPersonId),
            ("technicalLeadPersonId", request.InternalTechnicalLeadPersonId), ("functionalOwnerPersonId", request.InternalFunctionalOwnerPersonId)
        };
        foreach (var person in owners.Where(owner => intent.ChangedProperties.Contains(owner.Field)).Select(owner => owner.PersonId).OfType<long>().Distinct())
            await PersonFunctionPolicyPersistence.ValidatePersonAsync(_db, person, ct);
    }

    private async Task<string?> ReadLocalPersonNameAsync(long? id, CancellationToken ct) => id is long personId
        ? (await _db.Persons.IgnoreQueryFilters().AsNoTracking().SingleAsync(person => person.Id == personId, ct)).FullName
        : null;

    private static SaveAgileStructureRequest NormalizeLocalStructureProfile(string kind, SaveAgileStructureRequest request)
    {
        // La versión pertenece a la ficha, no a los valores comparados del Antes/Después.
        var profile = kind == AgileStructureKinds.Tribe
            ? PutAgileTribeRequest.From(request).ToSaveRequest()
            : PutAgileSquadRequest.From(request).ToSaveRequest();
        return profile with { RowVersion = null, Reason = null };
    }

    private static string SerializeProfile(SaveAgileStructureRequest profile) => JsonSerializer.Serialize(profile, GovernedCatalogCommand.Json);

    internal static void ReplaceTribeBusinessProcesses(SataxisDbContext db, long tribeId,
        IReadOnlyList<AgileTribeBusinessProcess> current, IReadOnlyList<long> requestedIds)
    {
        var requested = requestedIds.ToHashSet();
        db.AgileTribeBusinessProcesses.RemoveRange(current.Where(link => !requested.Contains(link.BusinessProcessId)));
        var currentIds = current.Select(link => link.BusinessProcessId).ToHashSet();
        db.AgileTribeBusinessProcesses.AddRange(requested.Except(currentIds).Select(id =>
            new AgileTribeBusinessProcess { AgileTribeId = tribeId, BusinessProcessId = id }));
    }
}
