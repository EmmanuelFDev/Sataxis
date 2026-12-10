using SATAxis.Application.Abstractions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

internal sealed class LocalModelChangeTestActor(SysUser user) : ICurrentSysUserService
{
    public long? SysUserId => user.Id;
    public Guid? SysUserPublicId => user.PublicId;
    public Guid? ModelSubmissionKey { get; init; }
    public string Username => user.Username;
    public IReadOnlyList<string> Roles => [SysRoleCodes.SuperAdministrator];
    public string IpAddress => "127.0.0.1";
    public string UserAgent => "Prueba SQL de aplicación local";
    public string CorrelationId => "aplicacion-local";
    public string RequestPath => "/api";
    public string HttpMethod => "POST";

    internal LocalModelChangeTestActor ForSubmission() => new(user) { ModelSubmissionKey = Guid.NewGuid() };

    internal static async Task<LocalModelChangeTestActor> CreateAsync(SataxisDbContext db)
    {
        var actor = new SysUser
        {
            Username = "solicitante-local", Email = "solicitante-local@example.invalid",
            DisplayName = "Solicitante local", IsActive = true
        };
        db.SysUsers.Add(actor);
        await db.SaveChangesAsync();
        return new(actor) { ModelSubmissionKey = Guid.NewGuid() };
    }
}
