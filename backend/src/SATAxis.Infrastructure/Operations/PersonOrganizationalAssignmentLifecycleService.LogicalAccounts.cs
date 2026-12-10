using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class PersonOrganizationalAssignmentLifecycleService
{
    private async Task<(IReadOnlyList<AcceptedLogicalAccountDecision>? Decisions, UseCaseResponse? Error)> AcceptLogicalAccountDecisionsAsync(
        IReadOnlyList<LogicalAccountRequirementDecision> decisions,
        IReadOnlyList<LogicalAccountRequirementPreviewDto> requirements, CancellationToken ct)
    {
        try
        {
            return (await LogicalAccountDecisionValidation.AcceptAsync(_db, _currentSysUser?.SysUserPublicId,
                decisions, requirements, ct), null);
        }
        catch (ResourceVersionConflictException error) { return (null, UseCaseResponse.Conflict(error.Message)); }
        catch (ValidationException error) { return (null, UseCaseResponse.BadRequest(error.Message)); }
    }

    private Task<IReadOnlyList<LogicalAccountRequirementPreviewDto>> ReadAssignmentAccountRequirementsAsync(
        long personId, long pairId, CreatePersonOrganizationalAssignmentRequest request, CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        var effectiveAt = request.ValidFrom > now ? request.ValidFrom : now;
        return request.ValidTo <= effectiveAt
            ? Task.FromResult<IReadOnlyList<LogicalAccountRequirementPreviewDto>>([])
            : new LogicalAccountRequirementPlanner(_db).ForFormalAssignmentAsync(personId, effectiveAt,
                new(pairId, request.ValidTo), request.ValidFrom, ct, exclusions: request.Exclusions);
    }

    private async Task<IReadOnlyList<LogicalAccountRequirementPreviewDto>> ReadMovementAccountRequirementsAsync(
        PersonOrganizationalAssignment source, OrganizationalMovementProposal proposal, CancellationToken ct)
    {
        var planner = new LogicalAccountRequirementPlanner(_db);
        var start = await planner.ForFormalAssignmentAsync(source.PersonId, proposal.EffectiveAt,
            new(proposal.TargetOrganizationUnitPositionId, proposal.ReturnAt, source.Id),
            proposal.UseCurrentTime ? null : proposal.EffectiveAt, ct, exclusions: proposal.Exclusions);
        var returning = proposal.ReturnAt is DateTimeOffset returnAt
            ? await planner.ForFormalAssignmentAsync(source.PersonId, returnAt,
                new(source.OrganizationUnitPositionId, source.ValidTo, source.Id, source.Id), returnAt, ct, isReturn: true,
                previous: new(proposal.TargetOrganizationUnitPositionId, null, source.Id))
            : [];
        return start.Concat(returning).ToArray();
    }

    private async Task<IReadOnlyList<LogicalAccountRequirementPreviewDto>> ReadManualReturnAccountRequirementsAsync(
        PersonOrganizationalMovement movement, PersonOrganizationalAssignment target, DateTimeOffset effectiveAt,
        DateTimeOffset? requestedAt, CancellationToken ct)
    {
        var source = await _db.PersonOrganizationalAssignments.AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == movement.SourceAssignmentId, ct);
        if (source is null || !await MovementParentsActiveAsync(source.PersonId, source.OrganizationUnitPositionId, ct))
            throw new InvalidOperationException("La Unidad/Posición original ya no está disponible para el retorno.");
        return await new LogicalAccountRequirementPlanner(_db).ForFormalAssignmentAsync(source.PersonId, effectiveAt,
            new(source.OrganizationUnitPositionId, movement.OriginalValidTo, target.Id, source.Id),
            requestedAt, ct, isReturn: true);
    }
}
