using SATAxis.Application.Abstractions;

namespace SATAxis.Worker;

public sealed class WorkerCurrentSysUserService : ICurrentSysUserService
{
    public long? SysUserId => null;
    public Guid? SysUserPublicId => null;
    public string Username => "SATAxis.Worker";
    public IReadOnlyList<string> Roles => Array.Empty<string>();
    public string IpAddress => "127.0.0.1";
    public string UserAgent => "SATAxis.Worker";
    public string CorrelationId => Guid.NewGuid().ToString("N");
    public string RequestPath => "worker://execution-queue";
    public string HttpMethod => "WORKER";
}
