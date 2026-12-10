using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;
using System.Text;
using SATAxis.Application.Auth;
using SATAxis.Application.Common;
using SATAxis.Application.Notifications;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class UserNotificationCenterService
{
    internal const string GeneralOwnerKey = "NotificationsGeneralTechnicalOwnerPersonId";
    internal const string RetentionKey = "NotificationsRetentionDays";

    public async Task<NotificationSettingsDto> GetSettingsAsync(CancellationToken ct)
    {
        await RequireConfigurationAsync(ct);
        var parameters = await db.SystemParameters.AsNoTracking().Where(x => x.Key == GeneralOwnerKey || x.Key == RetentionKey).ToListAsync(ct);
        Guid? owner = Guid.TryParse(parameters.FirstOrDefault(x => x.Key == GeneralOwnerKey)?.Value, out var id) ? id : null;
        var days = int.TryParse(parameters.FirstOrDefault(x => x.Key == RetentionKey)?.Value, out var value) ? value : 180;
        var person = owner.HasValue ? await db.Persons.AsNoTracking().SingleOrDefaultAsync(value => value.PublicId == owner, ct) : null;
        return new(owner, days, SettingsVersion(parameters), person is null ? "" : person.FirstName + " " + person.LastName);
    }

    public Task<NotificationSettingsDto> SaveSettingsAsync(PutNotificationSettingsRequest settings, CancellationToken ct) => SataxisEfTransaction.ExecuteAsync(db, async token =>
    {
        await RequireConfigurationAsync(token);
        var existing = await db.SystemParameters.Where(value => value.Key == GeneralOwnerKey || value.Key == RetentionKey).ToListAsync(token);
        if (Convert.ToBase64String(settings.RowVersion) != SettingsVersion(existing)) throw new ResourceVersionConflictException("La configuración cambió. Recargue antes de guardar.");
        var previous = existing.ToDictionary(value => value.Key, value => value.Value);
        if (settings.RetentionDays < 1 || settings.RetentionDays > 3650)
            throw new InvalidOperationException("El plazo de conservación debe estar entre 1 y 3650 días.");
        if (settings.GeneralTechnicalOwnerPersonId.HasValue
            && !await db.Persons.AnyAsync(x => x.PublicId == settings.GeneralTechnicalOwnerPersonId, token))
            throw new InvalidOperationException("La Persona seleccionada como responsable técnico general no existe.");
        var proposedOwner = settings.GeneralTechnicalOwnerPersonId?.ToString("D") ?? string.Empty;
        var proposedRetention = settings.RetentionDays.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (previous.GetValueOrDefault(GeneralOwnerKey, string.Empty) == proposedOwner
            && previous.GetValueOrDefault(RetentionKey, string.Empty) == proposedRetention)
            return await GetSettingsAsync(token);
        foreach (var pair in new[] { (GeneralOwnerKey, settings.GeneralTechnicalOwnerPersonId?.ToString("D") ?? ""), (RetentionKey, settings.RetentionDays.ToString(System.Globalization.CultureInfo.InvariantCulture)) })
        {
            var row = existing.SingleOrDefault(x => x.Key == pair.Item1);
            if (row is null) db.SystemParameters.Add(new SystemParameter { Key = pair.Item1, Value = pair.Item2 });
            else row.Value = pair.Item2;
        }
        await db.SaveChangesAsync(token);
        if (audit is not null) await audit.WriteAsync("UpdateNotificationSettings", nameof(SystemParameter), null,
            oldValues: previous, newValues: new { settings.GeneralTechnicalOwnerPersonId, settings.RetentionDays },
            cancellationToken: token, module: "Configuración", category: "Configuración", message: "Se guardaron el responsable técnico general y la conservación de avisos.");
        return await GetSettingsAsync(token);
    }, ct, System.Data.IsolationLevel.Serializable);

    private static string SettingsVersion(IEnumerable<SystemParameter> values) => Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(
        string.Join("|", values.OrderBy(value => value.Key).Select(value => value.Key + ":" + Convert.ToBase64String(value.RowVersion) + ":" + value.Value)))).AsSpan(0, 8));

    private Task RequireConfigurationAsync(CancellationToken ct) => new ResourcePermissionEvaluator(db, current)
        .RequireAsync([NotificationAdministrationPermissions.ManageSettings], ct);

    public async Task<ApproverSearchPageDto> SearchApproversAsync(string? search, string type, int page, int pageSize, CancellationToken ct)
    {
        await UserIdAsync(ct);
        if (page < 1 || pageSize < 1 || pageSize > 100 || type is not ("All" or "User" or "Group"))
            throw new InvalidOperationException("La búsqueda de aprobadores no es válida.");
        var term = search?.Trim() ?? "";
        if (term.Length > 200) throw new InvalidOperationException("La búsqueda no puede superar los 200 caracteres.");
        var userSource = db.SysUsers.AsNoTracking().Where(x => type != "Group" && x.IsActive);
        if (term.Length > 0)
            userSource = SqlServerTextSearch.WhereContains(userSource, term, db.Database.IsSqlServer(),
                x => x.DisplayName == "" ? x.Username : x.DisplayName);
        var users = userSource
            .Select(x => new { Id = x.PublicId, Type = "User", Name = x.DisplayName == "" ? x.Username : x.DisplayName, Description = x.Username, IsActive = x.IsActive });
        var groupSource = db.SysGroups.AsNoTracking().Where(x => type != "User" && x.IsActive);
        if (term.Length > 0)
            groupSource = SqlServerTextSearch.WhereContains(groupSource, term, db.Database.IsSqlServer(), x => x.Name);
        var groups = groupSource
            .Select(x => new { Id = x.PublicId, Type = "Group", Name = x.Name, Description = x.Code, IsActive = x.IsActive });
        var query = users.Concat(groups);
        var count = await query.CountAsync(ct);
        var rows = await query.OrderBy(x => x.Name).ThenBy(x => x.Type).ThenBy(x => x.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new ApproverSearchItemDto(x.Id, x.Type, x.Name, x.Description, x.IsActive)).ToArrayAsync(ct);
        return new(rows, count, page, pageSize);
    }

    public async Task<IReadOnlyList<ApproverSearchItemDto>> ApproverSelectionAsync(ApproverSelectionRequest request, CancellationToken ct)
    {
        await UserIdAsync(ct);
        if (request.Ids is null || request.Ids.Count > 1000) throw new InvalidOperationException("La selección no es válida.");
        var ids = request.Ids;
        var grants = await new ResourcePermissionEvaluator(db, current).ReadCurrentAsync(ct);
        if (!grants.Contains(ScheduledJobPermissions.Create) && !grants.Contains(ScheduledJobPermissions.UpdateAttributes))
        {
            var recipients = await db.ScheduledJobs.AsNoTracking()
                .Where(job => job.PublicId == request.ScheduledJobId)
                .Select(job => job.NotificationRecipientUserIds).SingleOrDefaultAsync(ct);
            ids = recipients?.Intersect(ids).ToArray() ?? [];
        }
        return await db.SysUsers.AsNoTracking().Where(user => ids.Contains(user.PublicId))
            .Select(user => new ApproverSearchItemDto(user.PublicId, "User", user.DisplayName == "" ? user.Username : user.DisplayName, user.Username, user.IsActive)).ToArrayAsync(ct);
    }
}
