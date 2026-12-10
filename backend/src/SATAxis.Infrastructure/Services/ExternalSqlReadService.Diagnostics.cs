using System.Runtime.CompilerServices;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Application.Connectors;
using SATAxis.Application.Diagnostics;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ExternalSqlReadService
{
    private readonly ExternalOperationErrorDiagnostics? _externalErrors;

    private readonly bool _odbc;
    private string ProviderName => _odbc ? "ODBC" : "SQL Server";

    public ExternalSqlReadService(ExternalOperationErrorDiagnostics? externalErrors = null)
        : this(false, externalErrors) { }

    internal ExternalSqlReadService(bool odbc, ExternalOperationErrorDiagnostics? externalErrors)
    {
        _odbc = odbc;
        _externalErrors = externalErrors;
    }

    public Task<ExternalSqlPreviewResult> PreviewAsync(IReadOnlyDictionary<string, object?> configuration,
        CancellationToken cancellationToken = default)
    {
        var secrets = configuration.Where(pair => ExternalOperationErrorRedactor.IsSensitiveKey(pair.Key))
            .Select(pair => Convert.ToString(pair.Value) ?? string.Empty).ToArray();
        return _externalErrors is null ? PreviewCoreAsync(configuration, cancellationToken)
            : _externalErrors.RunAsync(new(ProviderName, "Probar conexión y consultar vista previa"),
                () => PreviewCoreAsync(configuration, cancellationToken), secrets, cancellationToken);
    }

    private Task<IReadOnlyList<ExternalSqlAccessObservation>> ReadAccessesCoreAsync(string configurationJson,
        IReadOnlyList<string>? externalAccountIds, CancellationToken cancellationToken)
        => _externalErrors is null ? ReadAccessesUnrecordedAsync(configurationJson, externalAccountIds, cancellationToken)
            : _externalErrors.RunAsync(new(ProviderName, "Consultar inventario de accesos"),
                () => ReadAccessesUnrecordedAsync(configurationJson, externalAccountIds, cancellationToken),
                ExternalOperationErrorRedactor.Secrets(ParseConfiguration(configurationJson)), cancellationToken);

    public async IAsyncEnumerable<EnumeratedAccountIdentity> EnumerateAccountIdentitiesAsync(string configurationJson,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await using var enumerator = EnumerateAccountIdentitiesCoreAsync(configurationJson, cancellationToken).GetAsyncEnumerator(cancellationToken);
        while (true)
        {
            bool next;
            try { next = await enumerator.MoveNextAsync(); }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception error)
            {
                if (_externalErrors is not null)
                    await _externalErrors.CaptureAsync(error, new(ProviderName, "Enumerar Cuentas externas"),
                        ExternalOperationErrorRedactor.Secrets(ParseConfiguration(configurationJson)));
                throw;
            }
            if (!next) yield break;
            yield return enumerator.Current;
        }
    }

    internal Task<bool> VerifyEnumeratedIdentityAsync(IReadOnlyDictionary<string, string> configuration,
        string lookupById, string expectedIdType, EnumeratedAccountIdentity identity, CancellationToken cancellationToken)
        => _externalErrors is null ? VerifyEnumeratedIdentityCoreAsync(configuration, lookupById, expectedIdType, identity, cancellationToken)
            : _externalErrors.RunAsync(new(ProviderName, "Verificar identidad de Cuenta enumerada"),
                () => VerifyEnumeratedIdentityCoreAsync(configuration, lookupById, expectedIdType, identity, cancellationToken),
                ExternalOperationErrorRedactor.Secrets(configuration), cancellationToken);
}
