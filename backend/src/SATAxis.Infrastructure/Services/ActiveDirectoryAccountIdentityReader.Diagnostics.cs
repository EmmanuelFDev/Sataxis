using System.Runtime.CompilerServices;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Infrastructure.AccountDiscovery;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ActiveDirectoryAccountIdentityReader
{
    private readonly ExternalOperationErrorDiagnostics? _externalErrors;
    private readonly Guid? _connectorId;
    public ActiveDirectoryAccountIdentityReader(ExternalOperationErrorDiagnostics? externalErrors = null, Guid? connectorId = null)
        => (_externalErrors, _connectorId) = (externalErrors, connectorId);

    public async IAsyncEnumerable<EnumeratedAccountIdentity> EnumerateAsync(IReadOnlyDictionary<string, string> configuration,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await using var enumerator = EnumerateCoreAsync(configuration, cancellationToken).GetAsyncEnumerator(cancellationToken);
        while (true)
        {
            bool next;
            try { next = await enumerator.MoveNextAsync(); }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception error)
            {
                if (_externalErrors is not null)
                    await _externalErrors.CaptureAsync(error, new("LDAP", "Enumerar Cuentas externas", ConnectorId: _connectorId),
                        ExternalOperationErrorRedactor.Secrets(configuration));
                throw;
            }
            if (!next) yield break;
            yield return enumerator.Current;
        }
    }

    internal async Task<bool> VerifyAsync(IReadOnlyDictionary<string, string> configuration,
        EnumeratedAccountIdentity identity, CancellationToken cancellationToken)
        => (await VerifyWithEvidenceAsync(configuration, identity, cancellationToken)).Verified;

    internal Task<AccountIdentityVerification> VerifyWithEvidenceAsync(IReadOnlyDictionary<string, string> configuration,
        EnumeratedAccountIdentity identity, CancellationToken cancellationToken,
        ActiveDirectoryAccountIdentityVerificationSession? session = null)
        => _externalErrors is null ? VerifyCoreAsync(configuration, identity, cancellationToken, session)
            : _externalErrors.RunAsync(new("LDAP", "Verificar identidad de Cuenta enumerada"),
                () => VerifyCoreAsync(configuration, identity, cancellationToken, session), ExternalOperationErrorRedactor.Secrets(configuration));
}
