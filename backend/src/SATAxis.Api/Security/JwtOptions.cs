using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Security;

public sealed class JwtOptions
{
    public string Issuer { get; set; } = "SATAxis";
    public string Audience { get; set; } = "SATAxis.Api";
    public string Secret { get; set; } = string.Empty;
    public int ExpirationMinutes { get; set; } = 480;
}
