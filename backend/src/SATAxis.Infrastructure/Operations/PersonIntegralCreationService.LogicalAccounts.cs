using SATAxis.Infrastructure.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Agile;
using SATAxis.Application.Auth;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class PersonIntegralCreationService
{
    public async Task<UseCaseResponse> PreviewLogicalAccountsAsync(CreateIntegralPersonRequest request, CancellationToken cancellationToken = default)
    {
        if (request.Person is null)
            return UseCaseResponse.BadRequest("La Identidad es obligatoria para consultar Cuentas.");
        await RequireCreationPermissionsAsync(request, cancellationToken);
        var resolution = await _personBoundary.ResolveWriteAsync(request.Person, cancellationToken);
        if (resolution.Error is not null) return resolution.Error;
        var person = resolution.Person!;
        var validation = await _lifecycle.ValidatePersonCostCenterAsync(person.CompanyId, person.CostCenterId, cancellationToken);
        if (validation is not null) return validation;
        try { return UseCaseResponse.Ok(await ReadLogicalAccountRequirementsAsync(person, request, cancellationToken)); }
        catch (IntegralPersonCreationRejectedException exception) { return exception.Response; }
    }

    private async Task<IReadOnlyList<string>?> RequireCreationPermissionsAsync(CreateIntegralPersonRequest request, CancellationToken ct)
    {
        if (_permissions is null) return null;
        var keys = new HashSet<string>(StringComparer.Ordinal) { PersonPermissions.Read, PersonPermissions.Create };
        if (request.Person?.CostCenterId is not null) keys.Add(CostCenterPermissions.UpdateMembership);
        if (request.OrganizationalAssignments is { Count: > 0 }) keys.Add(PersonPermissions.AssignOrganizationalPosition);
        if (request.LaborRoleIds is { Count: > 0 }) keys.Add(PersonPermissions.AddAdditionalLaborRole);
        foreach (var assignment in request.AgileRoleAssignments ?? [])
        {
            keys.Add(ResourcePermissionCatalog.Key(nameof(Person), "AssignAgileRoleIn" + AgileStructureKinds.Normalize(assignment.StructureType)));
            if (assignment.Exclusions is not null) keys.Add(PersonPermissions.ManageAccessExclusions);
        }
        if (request.OrganizationalAssignments?.Any(assignment => assignment.Exclusions is not null) == true)
            keys.Add(PersonPermissions.ManageAccessExclusions);
        keys.UnionWith(CatalogResourcePermissions.ForLogicalAccountDecisions(request.LogicalAccountDecisions));
        await _permissions.RequireAsync(keys, ct);
        return keys.ToArray();
    }

    private async Task<IReadOnlyList<LogicalAccountRequirementPreviewDto>> ReadLogicalAccountRequirementsAsync(
        Person person, CreateIntegralPersonRequest request, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var planner = new LogicalAccountRequirementPlanner(_db);
        var needs = new List<LogicalAccountRequirementPreviewDto>();
        var identity = request.Person with { OperationReason = null };
        foreach (var position in request.OrganizationalAssignments ?? [])
        {
            var at = position.ValidFrom > now ? position.ValidFrom : now;
            if (position.ValidTo <= at) continue;
            var pair = await _db.OrganizationUnitPositions.AsNoTracking().Where(row => row.PublicId == position.OrganizationUnitPositionId)
                .Select(row => (long?)row.Id).SingleOrDefaultAsync(ct);
            if (!pair.HasValue) throw new IntegralPersonCreationRejectedException(UseCaseResponse.BadRequest("No se encontró la combinación de unidad y posición."));
            needs.AddRange(await planner.ForNewIdentitySourceAsync(person, at, new(pair.Value, position.ValidTo), null, null,
                new { identity, position }, position.ValidFrom, ct, position.Exclusions));
        }
        foreach (var publicId in request.LaborRoleIds?.Distinct() ?? [])
        {
            var role = await _db.LaborRoles.AsNoTracking().OperationallyEffective().Where(row => row.PublicId == publicId)
                .Select(row => (long?)row.Id).SingleOrDefaultAsync(ct);
            if (!role.HasValue) throw new IntegralPersonCreationRejectedException(UseCaseResponse.BadRequest("No se encontró el Rol Laboral adicional."));
            needs.AddRange(await planner.ForNewIdentitySourceAsync(person, now, null, role, null, new { identity, publicId }, null, ct));
        }
        foreach (var agile in request.AgileRoleAssignments ?? [])
        {
            var assignment = await ReadProposedAgileAssignmentAsync(agile, now, ct);
            var (_, period) = await AgileEnterpriseService.ReadAssignmentValidityAsync(_db, assignment, ct);
            var at = period?.ValidFrom is { } start && start > now ? start : now;
            if (period?.Contains(at) != true) continue;
            needs.AddRange(await planner.ForNewIdentitySourceAsync(person, at, null, null, assignment,
                new { identity, Source = agile with { Reason = null }, End = period.Value.ValidTo },
                agile.ValidFrom ?? (at > now ? at : null), ct, agile.Exclusions));
        }

        return needs.GroupBy(row => (row.ApplicationId, row.ConnectorId)).Select(group =>
        {
            var first = group.OrderBy(row => row.EffectiveAt).First();
            var versions = group.Select(row => row.PreviewVersion).Order(StringComparer.Ordinal).ToArray();
            return first with { PreviewVersion = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(versions))) };
        }).OrderBy(row => row.EffectiveAt).ThenBy(row => row.ApplicationName).ThenBy(row => row.ConnectorName).ToArray();
    }

    private async Task<PersonAgileRoleAssignment> ReadProposedAgileAssignmentAsync(
        CreateIntegralPersonAgileRoleAssignmentRequest input, DateTimeOffset now, CancellationToken ct)
    {
        var kind = AgileStructureKinds.Normalize(input.StructureType);
        var role = await _db.AgileRoles.AsNoTracking().Where(row => row.PublicId == input.AgileRoleId)
            .Select(row => (long?)row.Id).SingleOrDefaultAsync(ct);
        var structure = kind switch
        {
            AgileStructureKinds.Tribe => await _db.AgileTribes.AsNoTracking().Where(row => row.PublicId == input.StructureId)
                .Select(row => (long?)row.Id).SingleOrDefaultAsync(ct),
            AgileStructureKinds.Squad => await _db.AgileSquads.AsNoTracking().Where(row => row.PublicId == input.StructureId)
                .Select(row => (long?)row.Id).SingleOrDefaultAsync(ct),
            AgileStructureKinds.Chapter => await _db.AgileChapters.AsNoTracking().Where(row => row.PublicId == input.StructureId)
                .Select(row => (long?)row.Id).SingleOrDefaultAsync(ct),
            _ => await _db.AgileGuilds.AsNoTracking().Where(row => row.PublicId == input.StructureId)
                .Select(row => (long?)row.Id).SingleOrDefaultAsync(ct)
        };
        if (!role.HasValue || !structure.HasValue)
            throw new IntegralPersonCreationRejectedException(UseCaseResponse.BadRequest("No se encontró la estructura o el Rol Agile solicitado."));
        return new PersonAgileRoleAssignment
        {
            StructureType = kind, AgileRoleId = role.Value, StartDate = input.ValidFrom ?? now,
            EndDate = string.IsNullOrWhiteSpace(input.AssignmentMode) || input.AssignmentMode.Trim().Equals("Permanente", StringComparison.OrdinalIgnoreCase)
                ? null : input.ValidTo,
            TribeId = kind == AgileStructureKinds.Tribe ? structure : null,
            SquadId = kind == AgileStructureKinds.Squad ? structure : null,
            ChapterId = kind == AgileStructureKinds.Chapter ? structure : null,
            GuildId = kind == AgileStructureKinds.Guild ? structure : null
        };
    }
}
