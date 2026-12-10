using SATAxis.Application.Agile;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Services;

public sealed partial class AgileEnterpriseService
{
    public async Task<IReadOnlyList<LogicalAccountRequirementPreviewDto>> PreviewAgileAssignmentAccountsAsync(
        SavePersonAgileRoleAssignmentRequest request, CancellationToken cancellationToken = default)
    {
        var type = AgileStructureKinds.Normalize(request.StructureType);
        await RequireAssignmentCreationAsync(type, request, cancellationToken);
        request = await ResolvePersonAgileRoleAssignmentRequestAsync(type, request, cancellationToken);
        var context = await ReadAssignmentContextAsync(_db, type, request.InternalStructureId, request.InternalAgileRoleId, cancellationToken)
            ?? throw new InvalidOperationException("La estructura y el Rol Agile deben tener una configuración disponible.");
        var from = request.ValidFrom ?? DateTimeOffset.UtcNow;
        var to = string.IsNullOrWhiteSpace(request.AssignmentMode) || request.AssignmentMode.Trim().Equals("Permanente", StringComparison.OrdinalIgnoreCase)
            ? null : request.ValidTo;
        ValidateDates(from, to);
        var validity = context.EffectiveValidity?.Intersect(new(from, to));
        return await ReadAgileAssignmentAccountRequirementsAsync(request, type, request.ValidFrom, validity, cancellationToken);
    }

    private Task<IReadOnlyList<LogicalAccountRequirementPreviewDto>> ReadAgileAssignmentAccountRequirementsAsync(
        SavePersonAgileRoleAssignmentRequest request, string type, DateTimeOffset? requestedStart, AgileValidityPeriod? validity, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var at = validity?.ValidFrom is { } start && start > now ? start : now;
        if (validity?.Contains(at) != true)
            return Task.FromResult<IReadOnlyList<LogicalAccountRequirementPreviewDto>>([]);
        var ids = RoleStructureIds(type, request.InternalStructureId);
        var proposed = new PersonAgileRoleAssignment
        {
            PersonId = request.InternalPersonId, AgileRoleId = request.InternalAgileRoleId,
            StructureType = type, TribeId = ids.TribeId, SquadId = ids.SquadId,
            ChapterId = ids.ChapterId, GuildId = ids.GuildId, StartDate = validity.Value.ValidFrom, EndDate = validity.Value.ValidTo
        };
        var intent = new { type, request.InternalStructureId, request.InternalAgileRoleId, proposed.EndDate };
        return new LogicalAccountRequirementPlanner(_db).ForRoleAssignmentAsync(request.InternalPersonId, at, null, proposed,
            intent, requestedStart ?? (at > now ? at : null), ct, exclusions: request.Exclusions);
    }
}
