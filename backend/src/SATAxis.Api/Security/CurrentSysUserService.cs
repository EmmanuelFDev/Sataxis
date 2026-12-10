using System.Security.Claims;
using SATAxis.Application.Abstractions;

namespace SATAxis.Api.Security;

public sealed class CurrentSysUserService : ICurrentSysUserService
{
    internal const string SysUserIdItemKey = "SATAxis.CurrentSysUserId";

    private readonly IHttpContextAccessor? _httpContextAccessor;
    private readonly ClaimsPrincipal? _principal;

    public CurrentSysUserService(
        IHttpContextAccessor httpContextAccessor
    )
    {
        _httpContextAccessor = httpContextAccessor;
    }

    private CurrentSysUserService(ClaimsPrincipal principal) => _principal = principal;

    internal static CurrentSysUserService ForConnection(ClaimsPrincipal principal) => new(principal);

    private HttpContext? HttpContext => _httpContextAccessor?.HttpContext;
    private ClaimsPrincipal? Principal => _principal ?? HttpContext?.User;

    private Guid? _modelSubmissionKey;
    internal static readonly object ProofKey = new();
    internal static readonly object LocalSubmission = new();

    public void MarkLocalSubmission(string entityType)
    {
        if (HttpContext is { } http) http.Items[LocalSubmission] = entityType;
    }

    public string? ModelSubmissionProof => HttpContext?.Items[ProofKey] as string;

    public Guid? ModelSubmissionKey
    {
        get
        {
            if (HttpContext is not { } http || http.Request.Method is not ("POST" or "PUT" or "PATCH" or "DELETE"))
                return null;
            if (_modelSubmissionKey.HasValue) return _modelSubmissionKey;
            if (http.Request.Headers.TryGetValue("Idempotency-Key", out var header))
            {
                if (header.Count != 1 || !Guid.TryParseExact(header[0], "D", out var key) || key == Guid.Empty)
                    throw new ArgumentException("La clave de envío debe ser un identificador válido.");
                _modelSubmissionKey = key;
            }
            else _modelSubmissionKey = Guid.NewGuid();
            http.Response.Headers["Idempotency-Key"] = _modelSubmissionKey.Value.ToString("D");
            return _modelSubmissionKey;
        }
    }

    public long? SysUserId
        => HttpContext?.Items.TryGetValue(SysUserIdItemKey, out var value) == true && value is long id
            ? id
            : null;

    public Guid? SysUserPublicId
    {
        get
        {
            var value = Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
            return Guid.TryParse(value, out var id) ? id : null;
        }
    }

    public string Username => Principal?.Identity?.Name ?? "anonymous";

    public IReadOnlyList<string> Roles => Principal?.Claims
        .Where(x => x.Type == ClaimTypes.Role)
        .Select(x => x.Value)
        .Distinct()
        .ToArray() ?? Array.Empty<string>();

    public string IpAddress => HttpContext?.Connection.RemoteIpAddress?.ToString() ?? string.Empty;
    public IReadOnlyList<string> Groups => Principal?.FindAll("sys_group").Select(x => x.Value).Distinct().ToArray() ?? Array.Empty<string>();
    public IReadOnlyList<string> ExternalGroupAccountNames => Principal?.FindAll(JwtTokenFactory.ExternalGroupAccountNameClaim)
        .Select(claim => claim.Value).Distinct(StringComparer.OrdinalIgnoreCase).ToArray() ?? [];
    public Guid? DirectoryAuthorizationSessionId =>
        Guid.TryParse(Principal?.FindFirstValue(JwtTokenFactory.DirectoryAuthorizationSessionClaim), out var id) ? id : null;
    public string? DirectoryAuthorizationRevision => Principal?.FindFirstValue(JwtTokenFactory.DirectoryRevisionClaim);
    public string UserAgent => HttpContext?.Request.Headers.UserAgent.ToString() ?? string.Empty;
    public string CorrelationId => HttpContext?.TraceIdentifier ?? string.Empty;
    public string RequestPath => HttpContext?.Request.Path.Value ?? string.Empty;
    public string HttpMethod => HttpContext?.Request.Method ?? string.Empty;
}
