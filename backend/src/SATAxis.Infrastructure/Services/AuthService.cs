using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Configuration;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Services;

public sealed class AuthService : IAuthService
{
    private readonly SataxisDbContext _db;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IJwtTokenFactory _tokenFactory;
    private readonly ICurrentSysUserService _currentSysUser;
    private readonly IAuditWriter _audit;
    private readonly IExternalDirectoryAuthenticator _externalDirectory;
    private readonly IConfiguration _configuration;

    public AuthService(
        SataxisDbContext db,
        IPasswordHasher passwordHasher,
        IJwtTokenFactory tokenFactory,
        ICurrentSysUserService currentSysUser,
        IAuditWriter audit,
        IExternalDirectoryAuthenticator externalDirectory,
        IConfiguration configuration
    )
    {
        _db = db;
        _passwordHasher = passwordHasher;
        _tokenFactory = tokenFactory;
        _currentSysUser = currentSysUser;
        _audit = audit;
        _externalDirectory = externalDirectory;
        _configuration = configuration;
    }

    public async Task<LoginResponse> LoginAsync(
        LoginRequest request,
        CancellationToken cancellationToken = default
    )
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await LoginCoreAsync(request, cancellationToken);
            }
            catch (DbUpdateConcurrencyException exception)
                when (attempt == 0 && exception.Entries.Count == 1 && exception.Entries[0].Entity is SysUser)
            {
                // Volver a leer y validar la cuenta completa. Su contraseña,
                // bloqueo o estado pudieron cambiar junto con RowVersion.
                _db.ChangeTracker.Clear();
            }
        }
    }

    private async Task<LoginResponse> LoginCoreAsync(
        LoginRequest request,
        CancellationToken cancellationToken
    )
    {
        var login = (request.Email ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(login))
        {
            throw new UnauthorizedAccessException("Ingrese usuario o correo.");
        }
        var normalizedLogin = Normalize(login);
        var parameters = await LoadAuthenticationParametersSafeAsync(cancellationToken);
        var allowInternalUsers = ParameterIsEnabled(parameters, "AllowInternalUsers", true);
        var allowExternalUsers = ParameterIsEnabled(parameters, "AllowExternalUsers", true);
        var activeDirectoryEnabled = ParameterIsEnabled(parameters, "ActiveDirectoryAuthentication", false);
        var resolveExternalGroups = ParameterIsEnabled(parameters, "ResolveExternalGroups", true);
        var autoProvisionExternalUsers = ParameterIsEnabled(parameters, "ExternalDirectoryAutoProvisionUsers", false);
        var sessionTimeoutMinutes = ParameterAsInt(parameters, "SessionTimeoutMinutes", 480, 5, 10_080);
        var user = await _db.SysUsers.IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.Email.ToLower() == normalizedLogin || x.Username.ToLower() == normalizedLogin, cancellationToken);

        if (user?.CreationPending == true)
        {
            await _audit.WriteAsync("LoginFailed", nameof(SysUser), user.PublicId, result: "Failed", justification: "Alta pendiente de aplicación", cancellationToken: cancellationToken);
            throw new UnauthorizedAccessException("El alta del Usuario del Sistema todavía está pendiente de aplicación.");
        }

        if (user?.IsDeleted == true)
        {
            await _audit.WriteAsync("LoginFailed", nameof(SysUser), user.PublicId, result: "Failed", justification: "Usuario eliminado", cancellationToken: cancellationToken);
            throw new UnauthorizedAccessException("El Usuario del Sistema fue eliminado y no puede iniciar sesión ni volver a aprovisionarse automáticamente.");
        }

        var existingExternalUser = user is not null && IsExternalUser(user);
        if (existingExternalUser && !activeDirectoryEnabled)
        {
            await _audit.WriteAsync("LoginFailed", nameof(SysUser), user?.PublicId, result: "Failed", justification: "Autenticación por directorio externo deshabilitada", cancellationToken: cancellationToken);
            throw new UnauthorizedAccessException("La autenticación externa está deshabilitada.");
        }

        var requiresExternalAuth = existingExternalUser || (user is null && activeDirectoryEnabled);

        if (requiresExternalAuth && !allowExternalUsers)
        {
            await _audit.WriteAsync("LoginFailed", nameof(SysUser), user?.PublicId, result: "Failed", justification: "Usuarios externos deshabilitados", cancellationToken: cancellationToken);
            throw new UnauthorizedAccessException("El ingreso de usuarios externos está deshabilitado.");
        }

        AdministrativeRecoveryState? recovery = null;
        if (user is not null)
        {
            var recoveryKey = AdministrativeRecoveryState.Key(user.PublicId);
            var recoveryValue = await _db.SystemParameters.AsNoTracking().Where(parameter => parameter.Key == recoveryKey)
                .Select(parameter => parameter.Value).SingleOrDefaultAsync(cancellationToken);
            recovery = AdministrativeRecoveryState.Read(recoveryValue);
        }
        var allowsRecoveryLogin = !requiresExternalAuth && !allowInternalUsers && recovery?.LocalLoginUntil > DateTimeOffset.UtcNow;
        if (!requiresExternalAuth && !allowInternalUsers && !allowsRecoveryLogin)
        {
            await _audit.WriteAsync("LoginFailed", nameof(SysUser), user?.PublicId, result: "Failed", justification: "Usuarios internos deshabilitados", cancellationToken: cancellationToken);
            throw new UnauthorizedAccessException("El ingreso de usuarios internos está deshabilitado.");
        }

        await using var directoryLease = requiresExternalAuth
            ? await ExternalDirectoryChangeLock.AcquireAsync(_db, false, cancellationToken) : null;
        var directoryState = requiresExternalAuth ? await ExternalDirectoryConfiguration.ReadStateAsync(_db, cancellationToken) : null;
        if (directoryState is { Enabled: false }) throw new UnauthorizedAccessException("La autenticación externa está deshabilitada.");
        ExternalDirectoryLoginResult? directoryResult = null;
        if (requiresExternalAuth)
        {
            directoryResult = await _externalDirectory.AuthenticateAsync(login, request.Password, cancellationToken);
            if (!directoryResult.Succeeded)
            {
                await _audit.WriteAsync("LoginFailed", nameof(SysUser), user?.PublicId, result: "Failed", justification: directoryResult.Error, cancellationToken: cancellationToken);
                throw new UnauthorizedAccessException("Credenciales inválidas o Active Directory no respondió.");
            }

            var canonicalName = Normalize(directoryResult.Username);
            if (canonicalName.Length == 0) throw new UnauthorizedAccessException("AD no devolvió el nombre de cuenta del usuario.");
            var matches = await _db.SysUsers.IgnoreQueryFilters().Where(x => x.Username.ToLower() == canonicalName).Take(2).ToListAsync(cancellationToken);
            if (matches.Count > 1 || matches.Any(x => !IsExternalUser(x)))
                throw new UnauthorizedAccessException("El nombre de cuenta AD coincide con una identidad de SATAxis incompatible o ambigua.");
            user = matches.SingleOrDefault();
            if (user is null && !autoProvisionExternalUsers)
            {
                await _audit.WriteAsync("LoginFailed", nameof(SysUser), null, result: "Failed", justification: "Alta automática de usuarios externos deshabilitada", cancellationToken: cancellationToken);
                throw new UnauthorizedAccessException("El usuario fue validado externamente, pero no está provisionado en SATAxis.");
            }

            user = await ResolveOrProvisionExternalUserAsync(user, directoryResult, cancellationToken);
        }
        else
        {
            if (user is null || !user.IsActive || (user.LockedUntil is not null && user.LockedUntil > DateTimeOffset.UtcNow))
            {
                await _audit.WriteAsync("LoginFailed", nameof(SysUser), null, result: "Failed", justification: "Credenciales incorrectas", cancellationToken: cancellationToken);
                throw new UnauthorizedAccessException("Credenciales inválidas o usuario bloqueado.");
            }

            if (!_passwordHasher.VerifyPassword(request.Password, user.PasswordHash))
            {
                user.FailedLoginAttempts += 1;
                if (user.FailedLoginAttempts >= 5)
                {
                    user.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(15);
                }
                await _db.SaveChangesAsync(cancellationToken);
                await _audit.WriteAsync("LoginFailed", nameof(SysUser), user.PublicId, result: "Failed", justification: "Contraseña incorrecta", cancellationToken: cancellationToken);
                throw new UnauthorizedAccessException("Credenciales inválidas.");
            }
        }

        if (!user.IsActive || (user.LockedUntil is not null && user.LockedUntil > DateTimeOffset.UtcNow))
        {
            await _audit.WriteAsync("LoginFailed", nameof(SysUser), user.PublicId, result: "Failed", justification: "Usuario inactivo o bloqueado", cancellationToken: cancellationToken);
            throw new UnauthorizedAccessException("Usuario inactivo o bloqueado.");
        }

        user.FailedLoginAttempts = 0;
        user.LockedUntil = null;
        var verifiedAt = DateTimeOffset.UtcNow;
        user.LastLoginAt = verifiedAt;
        if (directoryResult is not null)
        {
            user.LastDirectorySyncAt = verifiedAt;
        }
        if (directoryState is not null) await ExternalDirectoryChangeLock.EnsureHeldAsync(_db, false, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);

        var directoryGroups = resolveExternalGroups ? directoryResult?.Groups ?? Array.Empty<ExternalDirectoryGroupDto>() : Array.Empty<ExternalDirectoryGroupDto>();
        var effective = await GetEffectiveAuthorizationSafeAsync(user, directoryGroups, cancellationToken);

        if (effective.RoleCodes.Count == 0)
        {
            await _audit.WriteAsync(
                "LoginFailed",
                nameof(SysUser),
                user.PublicId,
                result: "Failed",
                justification: "Authenticated user has no active SATAxis roles",
                cancellationToken: cancellationToken,
                sysUserPublicIdOverride: user.PublicId,
                usernameOverride: user.Username);
            throw new UnauthorizedAccessException("El usuario fue autenticado, pero no tiene roles activos en SATAxis.");
        }

        if (directoryState is not null) await ExternalDirectoryChangeLock.EnsureHeldAsync(_db, false, cancellationToken);
        var directorySessionId = directoryState is null ? (Guid?)null : Guid.NewGuid();
        var response = _tokenFactory.CreateToken(user, effective.RoleCodes, sessionTimeoutMinutes, directoryState?.SessionRevision,
            effective.GroupNames, effective.ExternalGroupAccountNames, directorySessionId, recovery?.SessionRevision);
        if (directorySessionId.HasValue && directoryState is not null)
            await DirectoryAuthorizationSessions.RecordAsync(_db, directorySessionId.Value, user, directoryState.SessionRevision,
                BuildExternalGroupKeySet(directoryGroups), verifiedAt, response.ExpiresAt, cancellationToken);
        var roleCodes = effective.RoleCodes.ToArray();
        var grants = await _db.SysRoleResourcePermissions.AsNoTracking()
            .Where(grant => grant.Role.IsActive && roleCodes.Contains(grant.Role.Code))
            .Select(grant => grant.PermissionKey).Distinct().ToArrayAsync(cancellationToken);
        await _audit.WriteAsync("LoginSucceeded", nameof(SysUser), user.PublicId,
            newValues: new { user.AuthenticationSource, groups = effective.GroupNames, AdministrativeRecovery = allowsRecoveryLogin },
            cancellationToken: cancellationToken, sysUserPublicIdOverride: user.PublicId, usernameOverride: user.Username);
        if (directoryState is not null) await ExternalDirectoryChangeLock.EnsureHeldAsync(_db, false, cancellationToken);
        return response with
        {
            SysUser = response.SysUser with
            {
                DirectoryAuthorizationSessionId = directorySessionId,
                ResourcePermissionKeys = grants.Where(ResourcePermissionCatalog.IsAssignable).Order(StringComparer.Ordinal).ToArray()
            }
        };
    }

    public async Task<CurrentSysUserDto> GetCurrentSysUserAsync(
        CancellationToken cancellationToken = default
    )
    {
        if (_currentSysUser.SysUserPublicId is null)
        {
            throw new UnauthorizedAccessException("Usuario no autenticado.");
        }
        var user = await _db.SysUsers.AsNoTracking().FirstOrDefaultAsync(x => x.PublicId == _currentSysUser.SysUserPublicId, cancellationToken)
            ?? throw new UnauthorizedAccessException("Usuario no encontrado.");
        return new CurrentSysUserDto(user.PublicId, user.Username, user.Email, user.DisplayName, _currentSysUser.Roles, user.AuthenticationSource, _currentSysUser.Groups)
        { DirectoryAuthorizationSessionId = _currentSysUser.DirectoryAuthorizationSessionId };
    }

    private async Task<SysUser> ResolveOrProvisionExternalUserAsync(
        SysUser? existingUser,
        ExternalDirectoryLoginResult directoryResult,
        CancellationToken cancellationToken
    )
    {
        var username = directoryResult.Username;
        var normalizedUsername = Normalize(username);

        var user = existingUser;
        if (user is null)
        {
            user = await _db.SysUsers.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.Username.ToLower() == normalizedUsername, cancellationToken);
        }

        if (user?.IsDeleted == true)
        {
            throw new UnauthorizedAccessException("El Usuario del Sistema fue eliminado y no puede volver a aprovisionarse automáticamente.");
        }
        if (user?.CreationPending == true)
        {
            await _audit.WriteAsync("LoginFailed", nameof(SysUser), user.PublicId, result: "Failed", justification: "Alta pendiente de aplicación", cancellationToken: cancellationToken);
            throw new UnauthorizedAccessException("El alta del Usuario del Sistema todavía está pendiente de aplicación.");
        }

        if (user is null)
        {
            if (string.IsNullOrWhiteSpace(directoryResult.Email) || directoryResult.Email.Length > 320
                || !new EmailAddressAttribute().IsValid(directoryResult.Email)
                || string.IsNullOrWhiteSpace(directoryResult.DisplayName) || directoryResult.DisplayName.Length > 256)
                throw new UnauthorizedAccessException("Active Directory debe informar un correo válido y un nombre visible para aprovisionar el Usuario del Sistema.");
            user = new SysUser
            {
                Username = username,
                Email = directoryResult.Email.Trim(),
                DisplayName = directoryResult.DisplayName.Trim(),
                UserType = SysUserTypes.ExternalAd,
                AuthenticationSource = SysAuthenticationSources.ActiveDirectory,
                PasswordHash = string.Empty,
                PasswordMetadata = "AD",
                IsActive = true
            };
            _db.SysUsers.Add(user);
        }

        user.UserType = SysUserTypes.ExternalAd;
        user.AuthenticationSource = SysAuthenticationSources.ActiveDirectory;
        user.ExternalObjectId = directoryResult.ObjectId;
        user.ExternalDistinguishedName = directoryResult.DistinguishedName;
        user.ExternalSecurityIdentifier = directoryResult.SecurityIdentifier;
        // Los datos de contacto pertenecen a la Identidad vinculada o al perfil manual.
        // AD sólo los aporta al aprovisionar; un ingreso posterior no los reemplaza.
        return user;
    }

    private async Task<Dictionary<string, string>> LoadAuthenticationParametersSafeAsync(
        CancellationToken cancellationToken
    )
    {
        try
        {
            var parameterRows = await _db.SystemParameters.AsNoTracking().ToListAsync(cancellationToken);
            return parameterRows
                .Where(x => !string.IsNullOrWhiteSpace(x.Key))
                .GroupBy(x => x.Key.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.UpdatedAt ?? x.CreatedAt).First().Value ?? string.Empty, StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            // Si la tabla de parametros quedo parcial, el login debe seguir con defaults seguros.
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private async Task<EffectiveAuthorization> GetEffectiveAuthorizationSafeAsync(
        SysUser user,
        IReadOnlyList<ExternalDirectoryGroupDto> directoryGroups,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var effective = await GetEffectiveAuthorizationAsync(user.Id, directoryGroups, cancellationToken);
            if (effective.RoleCodes.Count > 0)
            {
                return effective;
            }
        }
        catch
        {
            // Recovery is intentionally limited to the configured local bootstrap
            // administrator; every other account fails closed.
        }

        return IsConfiguredBootstrapAdministrator(user)
            ? new EffectiveAuthorization([SysRoleCodes.SuperAdministrator], [], [])
            : new EffectiveAuthorization([], [], []);
    }

    private bool IsConfiguredBootstrapAdministrator(
        SysUser user
    )
    {
        if (IsExternalUser(user))
        {
            return false;
        }

        // El bypass de emergencia solo puede existir durante el bootstrap explícito.
        // En operación normal, una inconsistencia de roles debe fallar cerrada.
        var emergencyFallbackRaw = _configuration["SATAxis:Bootstrap:EnableEmergencyRoleFallback"]
                                   ?? Environment.GetEnvironmentVariable("SATAXIS_BOOTSTRAP_ENABLE_EMERGENCY_ROLE_FALLBACK");
        var emergencyFallbackEnabled = bool.TryParse(emergencyFallbackRaw, out var enabled) && enabled;
        var bootstrapSecret = _configuration["SATAxis:SeedPassword"]
                              ?? Environment.GetEnvironmentVariable("SATAXIS_SEED_PASSWORD");
        if (!emergencyFallbackEnabled || string.IsNullOrWhiteSpace(bootstrapSecret))
        {
            return false;
        }

        var configuredUsername = (_configuration["SATAxis:SeedAdmin:Username"]
                                  ?? Environment.GetEnvironmentVariable("SATAXIS_SEED_ADMIN_USERNAME")
                                  ?? string.Empty).Trim();
        var configuredEmail = (_configuration["SATAxis:SeedAdmin:Email"]
                               ?? Environment.GetEnvironmentVariable("SATAXIS_SEED_ADMIN_EMAIL")
                               ?? string.Empty).Trim();
        if (configuredUsername.Length == 0 && configuredEmail.Length == 0)
        {
            return false;
        }

        return configuredUsername.Length > 0
                   && string.Equals(user.Username?.Trim(), configuredUsername, StringComparison.OrdinalIgnoreCase)
               || configuredEmail.Length > 0
                   && string.Equals(user.Email?.Trim(), configuredEmail, StringComparison.OrdinalIgnoreCase);
    }

    private async Task<EffectiveAuthorization> GetEffectiveAuthorizationAsync(
        long sysUserId,
        IReadOnlyList<ExternalDirectoryGroupDto> directoryGroups,
        CancellationToken cancellationToken
    )
    {
        var directRoleIds = await _db.SysUserRoles
            .Where(x => x.SysUserId == sysUserId)
            .Select(x => x.SysRoleId)
            .ToListAsync(cancellationToken);

        var internalGroupIds = await (
                from membership in _db.SysUserGroups
                join sysGroup in _db.SysGroups on membership.SysGroupId equals sysGroup.Id
                where membership.SysUserId == sysUserId && sysGroup.IsActive && sysGroup.GroupSource == SysGroupSources.Internal && membership.Source == SysGroupSources.Internal
                select membership.SysGroupId)
            .ToListAsync(cancellationToken);

        var externalGroupKeys = BuildExternalGroupKeySet(directoryGroups);
        var matchedExternalGroups = externalGroupKeys.Count == 0
            ? new List<SysGroup>()
            : await _db.SysGroups
                .Where(x => x.IsActive && x.GroupSource == SysGroupSources.ActiveDirectory)
                .ToListAsync(cancellationToken);

        matchedExternalGroups.RemoveAll(group => !MatchesExternalGroup(group, externalGroupKeys));
        var allGroupIds = internalGroupIds.Concat(matchedExternalGroups.Select(group => group.Id)).Distinct().ToList();
        var groupRoleIds = allGroupIds.Count == 0
            ? new List<long>()
            : await _db.SysGroupRoles
                .Where(x => allGroupIds.Contains(x.SysGroupId))
                .Select(x => x.SysRoleId)
                .ToListAsync(cancellationToken);

        var roleIds = directRoleIds.Concat(groupRoleIds).Distinct().ToList();
        var roles = roleIds.Count == 0
            ? new List<string>()
            : await _db.SysRoles
                .Where(x => roleIds.Contains(x.Id) && x.IsActive)
                .Select(x => x.Code)
                .Distinct()
                .ToListAsync(cancellationToken);

        var groupNames = allGroupIds.Count == 0
            ? new List<string>()
            : await _db.SysGroups
                .Where(x => allGroupIds.Contains(x.Id))
                .Select(x => x.Name)
                .ToListAsync(cancellationToken);

        return new EffectiveAuthorization(roles, groupNames, matchedExternalGroups.Select(group => group.ExternalAccountName.Trim()).ToArray());
    }

    internal static HashSet<string> BuildExternalGroupKeySet(
        IReadOnlyList<ExternalDirectoryGroupDto> groups
    )
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in groups)
            if (!string.IsNullOrWhiteSpace(group.ExternalKey)) set.Add(group.ExternalKey.Trim());
        return set;
    }

    internal static bool MatchesExternalGroup(SysGroup group, HashSet<string> externalGroupKeys)
        => group.GroupSource == SysGroupSources.ActiveDirectory && !string.IsNullOrWhiteSpace(group.ExternalAccountName)
            && externalGroupKeys.Contains(group.ExternalAccountName.Trim());

    private static bool IsExternalUser(
        SysUser user
    )
    {
        return string.Equals(user.UserType, SysUserTypes.ExternalAd, StringComparison.OrdinalIgnoreCase)
           || string.Equals(user.AuthenticationSource, SysAuthenticationSources.ActiveDirectory, StringComparison.OrdinalIgnoreCase);
    }

    private static bool ParameterIsEnabled(
        IReadOnlyDictionary<string, string> parameters,
        string key,
        bool defaultValue
    )
    {
        if (!parameters.TryGetValue(key, out var value))
        {
            return defaultValue;
        }

        return !string.IsNullOrWhiteSpace(value)
            && (value.Equals(
                    "true",
                    StringComparison.OrdinalIgnoreCase
                )
                || value.Equals(
                    "1",
                    StringComparison.OrdinalIgnoreCase
                )
                || value.Equals(
                    "yes",
                    StringComparison.OrdinalIgnoreCase
                )
                || value.Equals(
                    "si",
                    StringComparison.OrdinalIgnoreCase
                )
                || value.Equals(
                    "sí",
                    StringComparison.OrdinalIgnoreCase
                ));
    }

    private static int ParameterAsInt(
        IReadOnlyDictionary<string, string> parameters,
        string key,
        int defaultValue,
        int minimum,
        int maximum
    )
    {
        return parameters.TryGetValue(key, out var value) && int.TryParse(value, out var parsed)
            ? Math.Clamp(parsed, minimum, maximum)
            : defaultValue;
    }

    private static string Normalize(
        string value
    )
    {
        return value.Trim().ToLowerInvariant();
    }

    private sealed record EffectiveAuthorization(
        IReadOnlyList<string> RoleCodes,
        IReadOnlyList<string> GroupNames,
        IReadOnlyList<string> ExternalGroupAccountNames
    );
}

