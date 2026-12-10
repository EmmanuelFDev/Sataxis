using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class AuthController : ControllerBase
{
    private readonly IAuthService _authService;

    public AuthController(
        IAuthService authService
    )
    {
        _authService = authService;
    }

    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting("login")]
    public async Task<ActionResult<LoginResponse>> Login(
        [FromBody] LoginRequest request,
        CancellationToken cancellationToken
    )
    {
        return Ok(await _authService.LoginAsync(request, cancellationToken));
    }

    [HttpGet("me")]
    [Authorize]
    public async Task<ActionResult<CurrentSysUserDto>> Me(
        [FromServices] IResourcePermissionEvaluator permissions,
        CancellationToken cancellationToken
    )
    {
        var user = await _authService.GetCurrentSysUserAsync(cancellationToken);
        return Ok(user with { ResourcePermissionKeys = await permissions.ReadCurrentAsync(cancellationToken) });
    }
}
