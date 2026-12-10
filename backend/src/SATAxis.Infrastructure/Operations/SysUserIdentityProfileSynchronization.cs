using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Conserva el correo y nombre del Usuario vinculado dentro de la transacción de su Identidad.</summary>
internal static class SysUserIdentityProfileSynchronization
{
    public static async Task<string?> ValidateAsync(
        SataxisDbContext db, long personId, string email, string displayName, CancellationToken ct)
    {
        var userId = await db.SysUsers.Where(x => x.PersonId == personId && !x.IsDeleted)
            .Select(x => (long?)x.Id).SingleOrDefaultAsync(ct);
        if (!userId.HasValue) return null;
        email = email.Trim();
        displayName = displayName.Trim();
        if (email.Length == 0 || email.Length > 320 || !new EmailAddressAttribute().IsValid(email))
            return "La Identidad tiene un Usuario del Sistema relacionado y debe conservar un correo electrónico válido.";
        if (displayName.Length == 0 || displayName.Length > 256)
            return "La Identidad tiene un Usuario del Sistema relacionado y su nombre visible debe tener entre 1 y 256 caracteres.";
        if (await db.SysUsers.IgnoreQueryFilters().AnyAsync(x => x.Id != userId && x.Email == email, ct))
            return "El correo de la Identidad ya pertenece o perteneció a otro Usuario del Sistema.";
        return null;
    }

    public static async Task<string?> ApplyAsync(
        SataxisDbContext db, long personId, string email, string displayName, CancellationToken ct)
    {
        var error = await ValidateAsync(db, personId, email, displayName, ct);
        if (error is not null) return error;
        var user = await db.SysUsers.SingleOrDefaultAsync(x => x.PersonId == personId && !x.IsDeleted, ct);
        if (user is not null && (user.Email != email.Trim() || user.DisplayName != displayName.Trim()))
        {
            user.Email = email.Trim();
            user.DisplayName = displayName.Trim();
            user.UpdatedAt = DateTimeOffset.UtcNow;
        }
        return null;
    }
}
