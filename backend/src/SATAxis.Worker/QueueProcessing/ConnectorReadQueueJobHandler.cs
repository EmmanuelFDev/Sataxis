using SATAxis.Application.Connectors;
using SATAxis.Application.Operations;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Domain.Entities;

namespace SATAxis.Worker.QueueProcessing;

/// <summary>
/// Las capturas de plataforma son procesos batch y siempre se ejecutan en el
/// servicio Windows SATAxisWorker. La API solamente encola la solicitud.
/// </summary>
public sealed class ConnectorReadQueueJobHandler : IExecutionQueueJobHandler
{
    private readonly IConnectorCaptureService _capture;
    private readonly IAccountDiscoveryReviewService? _discovery;
    private readonly IAccountPolicyService? _policies;

    public ConnectorReadQueueJobHandler(
        IConnectorCaptureService capture, IAccountDiscoveryReviewService? discovery = null, IAccountPolicyService? policies = null
    )
    {
        _capture = capture;
        _discovery = discovery; _policies = policies;
    }

    public bool IsFallback => false;

    public bool CanHandle(
        string jobType
    )
    {
        return string.Equals(jobType, ExecutionQueueTypes.ConnectorRead, StringComparison.OrdinalIgnoreCase);
    }

    public async Task<object> HandleAsync(
        ExecutionQueueJobContext context,
        CancellationToken cancellationToken
    )
    {
        var connectorText = context.Payload.GetString("connectorId", string.Empty);
        if (!Guid.TryParse(connectorText, out var connectorId))
        {
            throw new InvalidOperationException("El trabajo batch no contiene un connectorId válido.");
        }

        if (context.Payload.GetString("operationVariant", "") == AccountDiscoveryPreviewQueue.OperationVariant)
        {
            if (_discovery is null || _policies is null || !Guid.TryParse(context.Payload.GetString("personId", ""), out var personId))
                throw new InvalidOperationException("La tarea no identifica una prueba de descubrimiento válida.");
            await _discovery.RequirePreviewRequesterAsync(context.Item.Id, cancellationToken);
            var policy = await _policies.ReadAsync(connectorId, cancellationToken);
            if (policy.Revision != context.Payload.GetString("policyRevision", ""))
                throw new InvalidOperationException("La política cambió desde la solicitud. Inicie una prueba nueva.");
            await context.EnsureCanContinueAsync(cancellationToken);
            await context.UpdateProgressAsync(5, 0, 1, "Leyendo identidades mínimas para probar la política", cancellationToken);
            var preview = await context.RunWithCancellationControlAsync(
                token => _discovery.PreviewExternalAsync(connectorId, personId, token), cancellationToken);
            if (preview.Policy.Revision != policy.Revision)
                throw new InvalidOperationException("La política cambió durante la preparación. Inicie una prueba nueva.");
            return preview;
        }

        var dryRun = context.Payload.GetBool("dryRun", false);
        var triggeredBy = context.Payload.GetString("triggeredBy", "WindowsService");
        await context.UpdateProgressAsync(5, 0, 1, "Conectando con la plataforma en modo de solo lectura", cancellationToken);
        await context.EnsureCanContinueAsync(cancellationToken);

        var result = await _capture.CaptureAsync(connectorId, new RunConnectorRequest(dryRun, triggeredBy), cancellationToken)
            ?? throw new KeyNotFoundException("No se encontró el conector solicitado.");

        return result;
    }
}
