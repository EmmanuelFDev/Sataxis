using System.DirectoryServices.Protocols;

namespace SATAxis.Infrastructure.Services;

internal sealed class ActiveDirectoryOperationConnection(LdapDirectoryIdentifier identifier, CancellationToken cancellationToken)
    : LdapConnection(identifier)
{
    public override DirectoryResponse SendRequest(DirectoryRequest request)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var completion = new TaskCompletionSource<DirectoryResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = BeginSendRequest(request, Timeout, PartialResultProcessing.NoPartialResultSupport, result =>
        {
            try { completion.TrySetResult(EndSendRequest(result)); }
            catch (Exception error)
            {
                if (cancellationToken.IsCancellationRequested) completion.TrySetCanceled(cancellationToken);
                else completion.TrySetException(error);
            }
        }, null);
        try
        {
            var response = completion.Task.WaitAsync(cancellationToken).GetAwaiter().GetResult();
            cancellationToken.ThrowIfCancellationRequested();
            return response;
        }
        catch (OperationCanceledException)
        {
            try { Abort(pending); }
            catch (ArgumentException) when (pending.IsCompleted) { }
            // Abandonar la espera no prueba que el servidor haya revertido una escritura.
            // El ejecutor conserva la evidencia y consulta el estado antes de reintentar.
            throw;
        }
    }
}
