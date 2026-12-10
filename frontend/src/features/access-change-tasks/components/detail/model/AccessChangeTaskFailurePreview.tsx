import { AlertTriangle, ChevronRight, History } from 'lucide-react';
import Button from '@/components/ui/AxisButton/Button';
import { useExecutionQueueFailures } from '@/features/worker-operations/hooks/useExecutionQueueFailures';
import { getDerivedFailureCounts } from '@/features/worker-operations/domain/workerOperationStatus';
import type { AccessChangeTask } from '../../../domain/accessChangeTask.types';

export function AccessChangeTaskFailurePreview({
  task,
  onOpenErrors,
}: {
  task: AccessChangeTask;
  onOpenErrors: () => void;
}) {
  const { attention, historical } = getDerivedFailureCounts(task.childSummary);
  const enabled = attention + historical > 0;
  const summary = task.childSummary;
  const refreshKey = summary
    ? [summary.pending, summary.running, summary.paused, summary.completed,
      summary.failed, summary.rejected, summary.cancelled, attention, historical].join(':')
    : '';
  const query = useExecutionQueueFailures(task.id, {
    page: 1,
    pageSize: 20,
    refreshKey,
    enabled,
  });

  if (!enabled) return null;
  if (query.isPending) {
    return null;
  }

  if (query.isError || !query.data) {
    return (
      <div className="flex flex-wrap items-center justify-between gap-3 rounded-lg border border-soft bg-surface px-4 py-3">
        <div className="flex min-w-0 items-start gap-3">
          <AlertTriangle className="mt-0.5 size-4 shrink-0 text-[var(--danger)]" />
          <div>
            <p className="text-sm font-semibold text-primary-color">
              Errores de trabajos derivados
            </p>
            <p className="text-xs text-secondary-color">
              No se pudo consultar el detalle de las causas. El resultado general continúa disponible.
            </p>
          </div>
        </div>
        <Button variant="ghost" size="sm" onClick={() => void query.refetch()}>Volver a consultar</Button>
      </div>
    );
  }

  const { affectedCount, historicalFailureCount, closedFailureCount, causes } = query.data;
  const hasCurrentFailures = affectedCount > 0;
  const Icon = hasCurrentFailures ? AlertTriangle : History;

  return (
    <section className={`rounded-lg border border-soft px-4 py-3 ${hasCurrentFailures ? 'data-table-group-bg-danger' : 'bg-surface'}`} aria-label="Errores derivados">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div className="flex min-w-0 items-start gap-3">
          <Icon className={`mt-0.5 size-4 shrink-0 ${hasCurrentFailures ? 'text-[var(--danger)]' : 'text-secondary-color'}`} />
          <div className="min-w-0">
            <p className="text-sm font-semibold text-primary-color">
              {hasCurrentFailures
                ? `${affectedCount} ${affectedCount === 1 ? 'trabajo derivado requiere' : 'trabajos derivados requieren'} atención`
                : 'Sin errores derivados que requieran atención'}
            </p>
            {historicalFailureCount > 0 && (
              <p className="text-xs text-secondary-color">
                {historicalFailureCount} {historicalFailureCount === 1 ? 'error histórico' : 'errores históricos'}
                {closedFailureCount > 0 && ` · ${closedFailureCount} con seguimiento cerrado`}
              </p>
            )}
          </div>
        </div>
        <Button variant="ghost" size="sm" onClick={onOpenErrors}>
          {hasCurrentFailures ? 'Ver errores' : 'Ver historial'} <ChevronRight className="size-3.5" />
        </Button>
      </div>

      {causes.length > 0 && (
        <div className="mt-3 divide-y divide-[var(--border-soft)] border-t border-soft">
          {causes.slice(0, 3).map((cause) => (
            <div key={cause.message} className="flex items-start justify-between gap-4 py-2 text-xs">
              <span className="min-w-0 text-primary-color">{cause.message}</span>
              <span className="shrink-0 text-secondary-color">
                {cause.count} {cause.count === 1 ? 'trabajo' : 'trabajos'}
              </span>
            </div>
          ))}
        </div>
      )}
    </section>
  );
}
