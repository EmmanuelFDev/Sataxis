using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Security;

public sealed class JwtTokenFactory : IJwtTokenFactory
{
    internal const string ExternalGroupAccountNameClaim = "ad_group_account";
    internal const string DirectoryAuthorizationSessionClaim = "ad_authorization_session";
    internal const string DirectoryRevisionClaim = "ad_revision";
    internal const string AdministrativeRecoveryRevisionClaim = "admin_recovery_revision";
    private readonly JwtOptions _options;

    public JwtTokenFactory(
        IOptions<JwtOptions> options
    )
    {
        _options = options.Value;
    }

    public LoginResponse CreateToken(
        SysUser user,
        IReadOnlyList<string> roles,
        int? expirationMinutes = null,
        string? externalDirectoryRevision = null,
        IReadOnlyList<string>? groups = null,
        IReadOnlyList<string>? externalGroupAccountNames = null,
        Guid? directoryAuthorizationSessionId = null,
        Guid? administrativeRecoveryRevision = null
    )
    {
        var effectiveExpirationMinutes = Math.Clamp(expirationMinutes ?? _options.ExpirationMinutes, 5, 10_080);
        var expiresAt = DateTimeOffset.UtcNow.AddMinutes(effectiveExpirationMinutes);
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.PublicId.ToString()),
            new(ClaimTypes.Name, user.Username),
            new(ClaimTypes.Email, user.Email),
            new("display_name", user.DisplayName),
            new("auth_source", user.AuthenticationSource),
            new("user_type", user.UserType)
        };
        claims.AddRange(roles.Select(role => new Claim(ClaimTypes.Role, role)));
        claims.AddRange((groups ?? Array.Empty<string>()).Select(group => new Claim("sys_group", group)));
        if (administrativeRecoveryRevision is Guid recoveryRevision)
            claims.Add(new(AdministrativeRecoveryRevisionClaim, recoveryRevision.ToString("D")));
        if (externalDirectoryRevision is not null)
        {
            claims.Add(new(DirectoryRevisionClaim, externalDirectoryRevision));
            claims.AddRange((externalGroupAccountNames ?? []).Select(accountName => new Claim(ExternalGroupAccountNameClaim, accountName)));
            if (directoryAuthorizationSessionId is Guid sessionId)
                claims.Add(new(DirectoryAuthorizationSessionClaim, sessionId.ToString("D")));
        }

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_options.Secret));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(_options.Issuer, _options.Audience, claims, expires: expiresAt.UtcDateTime, signingCredentials: credentials);
        var tokenValue = new JwtSecurityTokenHandler().WriteToken(token);
        var dto = new CurrentSysUserDto(user.PublicId, user.Username, user.Email, user.DisplayName, roles, user.AuthenticationSource, groups ?? Array.Empty<string>());
        return new LoginResponse(tokenValue, expiresAt, dto);
    }
}
