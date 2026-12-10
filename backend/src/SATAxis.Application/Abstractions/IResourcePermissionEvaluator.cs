namespace SATAxis.Application.Abstractions;

public interface IResourcePermissionEvaluator
{
    Task<IReadOnlyList<string>> ReadCurrentAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<string>> ReadForSessionAsync(ICurrentSysUserService actor, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<string>>([]);

    Task RequireAsync(IEnumerable<string> keys, CancellationToken cancellationToken);
}
