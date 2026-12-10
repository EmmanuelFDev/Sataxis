using System.Text.Json.Nodes;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Worker.QueueProcessing;

public sealed class AccountRecipientRetentionReviewQueueJobHandler(IApplicationConnectorAccountRecipientAccessService recipients)
    : IExecutionQueueJobHandler
{
    public bool IsFallback => false;
    public bool CanHandle(string jobType) => jobType == ExecutionQueueTypes.AccountRecipientRetentionReview;

    public async Task<object> HandleAsync(ExecutionQueueJobContext context, CancellationToken cancellationToken)
    {
        RecipientRetentionReviewPageResult result;
        do
        {
            await context.EnsureCanContinueAsync(cancellationToken);
            try { result = await recipients.ReviewUnusedRecipientsPageAsync(context.Item, cancellationToken); }
            catch (InvalidOperationException)
            {
                // La página revierte el vínculo en curso si cambia el control.
                // Traducir el estado vigente con el runtime conserva la ruta de
                // pausa/cancelación del Worker, en lugar de informar un fallo.
                await context.EnsureCanContinueAsync(cancellationToken);
                throw;
            }
            var saved = RecipientRetentionReviewCheckpoint.Read(result.CheckpointJson)!;
            await context.UpdateProgressAsync(result.HasMore ? Math.Min(99, result.Reviewed * 100 / Math.Max(1, saved.Total)) : 100,
                result.Reviewed, saved.Total,
                $"Enumeración de vínculos. Revisados: {result.Reviewed}. Retirados: {result.Retired}. Conservados: {result.Retained}. Omitidos: {saved.Omitted}. Pendientes de consulta: {result.PendingVerification}.",
                cancellationToken);
        } while (result.HasMore);
        var checkpoint = RecipientRetentionReviewCheckpoint.Read(result.CheckpointJson)!;
        return JsonNode.Parse(RecipientRetentionReviewResultStorage.Write(checkpoint, result.CheckpointJson))!;
    }
}
