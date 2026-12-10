using SATAxis.Domain.Entities;

namespace SATAxis.Application.Abstractions;

public static class ExecutionQueueOverallSummaryFactory
{
    public static ExecutionQueueOverallSummaryDto Create(
        string parentStatus,
        int parentProgressPercent,
        long parentProgressCurrent,
        long parentProgressTotal,
        string parentProgressMessage,
        ExecutionQueueChildSummaryDto? children)
    {
        if (children is null || children.Total == 0 || parentStatus != ExecutionQueueStatuses.Completed)
        {
            return new ExecutionQueueOverallSummaryDto(
                parentStatus,
                IsTerminalStatus(parentStatus),
                Math.Clamp(parentProgressPercent, 0, 100),
                ClampToInt(parentProgressCurrent),
                ClampToInt(parentProgressTotal),
                ExecutionQueuePublicSerialization.SanitizeText(parentProgressMessage));
        }

        var failed = children.FailedRequiringAttention + children.Rejected;
        var terminal = children.Completed + children.Failed + children.Rejected + children.Cancelled;
        var history = children.HistoricalFailed > 0
            ? $" Historial de errores: {children.HistoricalFailed}."
            : string.Empty;
        var active = children.Pending + children.Running + children.Paused;
        var progressPercent = Math.Clamp(
            (int)Math.Round(terminal * 100d / children.Total, MidpointRounding.AwayFromZero),
            0,
            100);

        if (active > 0)
        {
            var issueSummary = failed > 0 || children.Cancelled > 0
                ? $" Hay {failed} fallidos y {children.Cancelled} cancelados."
                : string.Empty;
            return new ExecutionQueueOverallSummaryDto(
                ExecutionQueueStatuses.Running,
                false,
                progressPercent,
                terminal,
                children.Total,
                $"Reconciliación en curso: {terminal} de {children.Total} trabajos hijos finalizados.{issueSummary}{history}");
        }

        if (failed > 0)
        {
            return new ExecutionQueueOverallSummaryDto(
                ExecutionQueueStatuses.Failed,
                true,
                100,
                terminal,
                children.Total,
                $"Reconciliación finalizada con errores: {children.Completed} correctos, {failed} fallidos y {children.Cancelled} cancelados.{history}");
        }

        if (children.Cancelled > 0)
        {
            return new ExecutionQueueOverallSummaryDto(
                ExecutionQueueStatuses.Cancelled,
                true,
                100,
                terminal,
                children.Total,
                $"Reconciliación finalizada con cancelaciones: {children.Completed} correctos y {children.Cancelled} cancelados.{history}");
        }

        return new ExecutionQueueOverallSummaryDto(
            ExecutionQueueStatuses.Completed,
            true,
            100,
            terminal,
            children.Total,
            children.HistoricalFailed > 0
                ? $"La reconciliación finalizó sin errores que requieran atención.{history}"
                : $"Reconciliación finalizada correctamente: {children.Completed} de {children.Total} trabajos hijos completados.");
    }

    private static bool IsTerminalStatus(string status)
        => status is ExecutionQueueStatuses.Completed
            or ExecutionQueueStatuses.Failed
            or ExecutionQueueStatuses.Cancelled
            or ExecutionQueueStatuses.Rejected;

    private static int ClampToInt(long value)
        => (int)Math.Clamp(value, 0, int.MaxValue);
}
