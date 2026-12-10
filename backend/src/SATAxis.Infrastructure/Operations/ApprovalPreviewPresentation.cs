using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static class ApprovalPreviewPresentation
{
    internal static async Task<ApprovalFlowPreviewDto> ReadAsync(SataxisDbContext db,
        string operation, string policy, int configuredLevels, ApprovalResolution resolution, CancellationToken ct)
    {
        var users = (await ReportUserPresentation.ReadAsync(db, publicIds: resolution.Obligations
            .Select(x => x.UserId).OfType<Guid>(), ct: ct)).ToDictionary(x => x.Id);
        var groupIds = resolution.Obligations.Select(x => x.GroupId).OfType<Guid>().ToArray();
        var groups = await db.SysGroups.AsNoTracking().Where(x => groupIds.Contains(x.PublicId))
            .ToDictionaryAsync(x => x.PublicId, x => x.Name, ct);
        var assignees = resolution.Obligations.Select(obligation =>
        {
            var user = obligation.UserId is Guid userId ? users.GetValueOrDefault(userId) : null;
            var group = obligation.GroupId is Guid groupId ? groups.GetValueOrDefault(groupId) : null;
            return new ApprovalAssigneePreviewDto(obligation.Level, obligation.Label, user?.Username, user?.PersonName, group)
            {
                IsAlternative = resolution.RequiresAny(obligation.Level)
            };
        }).ToArray();
        return new(operation, policy, configuredLevels, resolution.RequiredDecisions, resolution.AllowMultipleFunctions,
            resolution.BlockReason, assignees) { ResolutionDiagnostic = resolution.Diagnostic };
    }

    internal static async Task<long> RequireRequesterAsync(SataxisDbContext db, Guid requesterId, CancellationToken ct)
        => await db.SysUsers.AsNoTracking().Where(user => user.PublicId == requesterId && user.IsActive)
            .Select(user => (long?)user.Id).SingleOrDefaultAsync(ct)
            ?? throw new InvalidOperationException("Se necesita un Usuario del Sistema activo para simular la aprobación.");
}
