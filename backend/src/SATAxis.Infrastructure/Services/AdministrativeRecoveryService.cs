using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed class AdministrativeRecoveryService(SataxisDbContext db, IPasswordHasher passwords, IAuditWriter audit)
{
    public Task RestoreAsync(string windowsOperator, string password, string reason, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(windowsOperator);
        if (string.IsNullOrWhiteSpace(password) || password.Length is < 12 or > 1024)
            throw new ValidationException("La contraseña de recuperación debe tener entre 12 y 1024 caracteres.");
        var justification = OperationReasonRules.NormalizeAndValidate(reason, OperationReasonMode.Required)!;
        var passwordHash = passwords.HashPassword(password);
        var recovery = new AdministrativeRecoveryState(Guid.NewGuid(), DateTimeOffset.UtcNow.AddMinutes(30));

        return SataxisEfTransaction.ExecuteAsync(db, async token =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(db, token);
            var links = await db.SysUserRoles.IgnoreQueryFilters()
                .Include(link => link.SysUser).Include(link => link.SysRole)
                .Where(link => link.IsSystemAssignment && link.SysRole!.Code == SysRoleCodes.SuperAdministrator && link.SysRole.IsSystemRole)
                .Take(2).ToArrayAsync(token);

            if (links is not [{ SysUser: { } user, SysRole: { } role } link]
                || user.UserType != SysUserTypes.Internal || user.AuthenticationSource != SysAuthenticationSources.Internal
                || user.CreationPending)
                throw new ValidationException("No se pudo identificar de forma inequívoca al administrador inicial interno mediante su asignación obligatoria.");

            // El inicio de sesión admite correo o usuario. Una colisión impediría garantizar quién se autentica.
            if (await db.SysUsers.IgnoreQueryFilters().AnyAsync(other => other.Id != user.Id
                && (other.Username.ToLower() == user.Username.ToLower() || other.Email.ToLower() == user.Username.ToLower()
                    || other.Username.ToLower() == user.Email.ToLower() || other.Email.ToLower() == user.Email.ToLower()), token))
                throw new ValidationException("El nombre o correo del administrador inicial coincide con otro Usuario del Sistema.");

            var existingGrants = await db.SysRoleResourcePermissions.IgnoreQueryFilters().Where(grant => grant.SysRoleId == role.Id)
                .Select(grant => grant.PermissionKey).ToArrayAsync(token);
            var missing = SecurityAdministrationPermissions.RecoveryGrants.Except(existingGrants, StringComparer.Ordinal).ToArray();
            var previous = new { user.IsActive, user.IsDeleted, WasLocked = user.LockedUntil.HasValue,
                RoleActive = role.IsActive, RoleDeleted = role.IsDeleted, AssignmentDeleted = link.IsDeleted, MissingGrants = missing };

            user.IsDeleted = false;
            user.IsActive = true;
            user.FailedLoginAttempts = 0;
            user.LockedUntil = null;
            user.PasswordHash = passwordHash;
            user.PasswordMetadata = "PBKDF2-SHA256";
            user.MustChangePassword = true;
            role.IsActive = true;
            role.IsDeleted = false;
            link.IsDeleted = false;
            foreach (var key in missing)
                db.SysRoleResourcePermissions.Add(new SysRoleResourcePermission
                {
                    SysRoleId = role.Id, PermissionKey = key, GrantedAt = DateTimeOffset.UtcNow
                });

            var stateKey = AdministrativeRecoveryState.Key(user.PublicId);
            var state = await db.SystemParameters.IgnoreQueryFilters().SingleOrDefaultAsync(parameter => parameter.Key == stateKey, token);
            if (state is null)
            {
                state = new SystemParameter { Key = stateKey, Group = "Security", IsEditable = false,
                    Description = "Revocación de sesiones e ingreso temporal del administrador recuperado." };
                db.SystemParameters.Add(state);
            }
            state.IsDeleted = false;
            state.Value = JsonSerializer.Serialize(recovery);

            await db.SaveChangesAsync(token);
            await audit.WriteAsync("RecoverAdministrator", nameof(SysUser), user.PublicId,
                oldValues: previous, newValues: new { user.IsActive, user.IsDeleted, Role = role.Code,
                    RestoredGrants = missing, CredentialReplaced = true, SessionsRevoked = true, recovery.LocalLoginUntil },
                justification: justification, cancellationToken: token, module: "Seguridad interna", category: "Autorización",
                eventType: "AdministrativeRecovery", message: "Se recuperó el acceso del administrador inicial.",
                source: "SATAxis.DbInstaller", usernameOverride: windowsOperator);
        }, ct, IsolationLevel.Serializable, retryOperation: false);
    }
}

internal sealed record AdministrativeRecoveryState(Guid SessionRevision, DateTimeOffset LocalLoginUntil)
{
    internal static string Key(Guid publicId) => $"AdministrativeRecovery:{publicId:N}";

    internal static AdministrativeRecoveryState? Read(string? value)
        => value is null ? null : JsonSerializer.Deserialize<AdministrativeRecoveryState>(value)
            ?? throw new InvalidOperationException("El estado de recuperación administrativa no es válido.");
}
