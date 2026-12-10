namespace SATAxis.Application.Operations;

public enum ChangeTaskAction
{
    Dispatch,
    RetryDispatch,
    Withdraw
}

public interface IChangeTaskAuthorization
{
    Task<bool> CanDecideAsync(string sourceType, Guid taskId, CancellationToken cancellationToken);
    Task<bool> CanDecideModelAsync(CancellationToken cancellationToken);
    Task<bool> CanOperateAsync(ChangeTaskAction action, CancellationToken cancellationToken);
}
