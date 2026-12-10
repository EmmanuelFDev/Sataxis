using System.Runtime.CompilerServices;
using System.Text.Json;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Application.Diagnostics;
using SATAxis.Sap.Contracts;

namespace SATAxis.Infrastructure.Services.Sap;

/// <summary>Inventario de nombres en un mandante; nunca interpreta BNAME como ID de instancia.</summary>
internal sealed class SapAccountIdentityReader(SapRoleClient client,
    ExternalOperationErrorDiagnostics? diagnostics = null, Guid? connectorId = null, string provider = "SapRoles")
{
    internal async IAsyncEnumerable<EnumeratedAccountIdentity> EnumerateAsync(
        IReadOnlyDictionary<string, string> configuration, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var settings = SapRoleClient.CreateSettings(configuration);
        settings.Password = "";
        var result = await client.ReadAccountInventoryAsync(configuration, cancellationToken);
        if (!result.Success || !result.AccountInventoryComplete || !SapAccountInventoryValidation.IsValid(result.AccountNames))
        {
            var error = new SapOperationException(result.Diagnostic ?? new SapFailureDiagnostic
            {
                Operation = SapBridgeProtocol.OperationLabel(SapBridgeProtocol.ReadAccountNames),
                Phase = "Interpretar respuesta del RFC", NativeCode = result.ErrorCode,
                Message = "No se obtuvo un inventario completo de Cuentas SAP. " + result.Message,
                TechnicalErrorType = result.TechnicalErrorType
            }, provider, connectorId);
            if (diagnostics is not null)
                await diagnostics.CaptureAsync(error, new ExternalOperationErrorContext(provider,
                    error.Diagnostic.Operation, ConnectorId: connectorId));
            throw error;
        }
        // Validar el mensaje completo antes de publicar la primera identidad.
        var observedAt = DateTimeOffset.UtcNow;
        foreach (var name in result.AccountNames!)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return new(settings.Client + ":" + name, name)
            {
                ContinuityEvidenceJson = JsonSerializer.Serialize(new { provider = "SapAbap", client = settings.Client,
                    accountName = name, identityKind = "NaturalKey", accountRecreationDetected = false, observedAt })
            };
        }
    }

    internal async Task<bool> VerifyAsync(IReadOnlyDictionary<string, string> configuration,
        EnumeratedAccountIdentity identity, CancellationToken cancellationToken)
    {
        if (!SapAccountInventoryValidation.IsValidName(identity.Name)) return false;
        var settings = SapRoleClient.CreateSettings(configuration);
        settings.Password = "";
        if (identity.ExternalId != settings.Client + ":" + identity.Name) return false;
        // La enumeración no basta para atribuir una Cuenta; confirmar ahora con la BAPI estándar.
        var read = await client.ReadUserRolesAsync(configuration, identity.Name, cancellationToken);
        return SapRoleChangePrecondition.IsCompleteRead(read, identity.Name);
    }
}
