import { AlertTriangle } from 'lucide-react';
import { hasVisibleGovernedOperation, type GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import { useWatchGovernedOperationFeedback } from '@/shared/governed-operations/GovernedOperationFeedbackContext';
import { GovernedOperationStatusPill } from '@/shared/ui/GovernedOperationStatusPill';
import { SummaryCard, type SummaryCardItem } from '@/shared/ui/SummaryCard';
import { cn } from '@/lib/utils';
import { OperationalAlertsTrace } from './OperationalAlertsTrace';

export type OperationalAlertsVariant = 'summary' | 'trace';
export type OperationalAlertsOverflowMode = 'modal' | 'inline' | 'scroll';

export interface OperationalAlertItem extends SummaryCardItem {
  /** Tarea que ya representa esta alerta de dominio, para evitar duplicados. */
  taskId?: string | null;
}

export interface OperationalAlertsProps {
  items?: readonly OperationalAlertItem[];
  /** Operaciones raíz propias de la entidad abierta. */
  governedOperations?: readonly GovernedOperationSummary[];
  /** Consolidación visible de operaciones propias y relacionadas recibida del backend. */
  pendingOperations?: readonly GovernedOperationSummary[];
  beforeNavigate?: () => boolean | Promise<boolean>;
  maxVisibleItems?: number;
  /** Cantidad de operaciones relacionadas que se anticipan antes de ofrecer Ver más. */
  initialRelatedVisibleCount?: number;
  title?: string;
  moreItemsLabel?: (hiddenCount: number) => string;
  relatedTaskIds?: ReadonlySet<string>;
  /** Permite ocultar las operaciones relacionadas sin alterar las operaciones propias. */
  showRelatedOperations?: boolean;
  variant?: OperationalAlertsVariant;
  /** Agrupa tareas idénticas en una fila con contador (×N). Por defecto false. */
  groupIdentical?: boolean;
  /** Cómo resolver exceso de filas: 'modal' (default), 'inline' o 'scroll'. */
  overflowMode?: OperationalAlertsOverflowMode;
  /** Altura máxima del historial cuando overflowMode es 'scroll' (por defecto 224px). */
  maxHeight?: string | number;
  className?: string;
}

function operationVariant(
  operation: GovernedOperationSummary,
): SummaryCardItem['variant'] {
  switch (operation.presentationState) {
    case 'Failed':
    case 'RequiresAttention':
    case 'DispatchFailed':
    case 'Rejected':
      return 'rose';
    case 'Scheduled':
    case 'Running':
    case 'AppliedWithChildren':
      return 'blue';
    case 'Cancelled':
      return 'slate';
    default:
      return 'amber';
  }
}

function operationTitle(operation: GovernedOperationSummary) {
  if (operation.operationalRecovery) return operation.summary;
  return operation.errorMessage || operation.summary || 'Operación gobernada';
}

export function OperationalAlerts({
  items = [],
  governedOperations = [],
  pendingOperations,
  beforeNavigate,
  maxVisibleItems,
  initialRelatedVisibleCount = 0,
  title,
  moreItemsLabel,
  relatedTaskIds,
  showRelatedOperations = true,
  variant = 'trace',
  groupIdentical = false,
  overflowMode = 'modal',
  maxHeight,
  className,
}: OperationalAlertsProps) {
  const ownTaskIds = new Set(governedOperations.map(operation => operation.taskId));
  const inferredRelatedOperations = (pendingOperations ?? [])
    .filter(operation => !ownTaskIds.has(operation.taskId));
  const effectiveRelatedTaskIds = relatedTaskIds ?? new Set(
    inferredRelatedOperations.map(operation => operation.taskId),
  );
  const sourceOperations = pendingOperations
    ? [...governedOperations, ...inferredRelatedOperations]
    : governedOperations;
  const deduplicatedOperations = sourceOperations.filter((operation, index) =>
    sourceOperations.findIndex(candidate => candidate.taskId === operation.taskId) === index);
  const visibleGovernedOperations = showRelatedOperations
    ? deduplicatedOperations
    : deduplicatedOperations.filter(operation => effectiveRelatedTaskIds.has(operation.taskId) !== true);
  const governedTaskIds = new Set(
    visibleGovernedOperations.map((operation) => operation.taskId),
  );
  const domainItems = items.filter(
    (item) => !item.taskId || !governedTaskIds.has(item.taskId),
  );
  useWatchGovernedOperationFeedback(visibleGovernedOperations.filter(operation =>
    operation.taskKind !== 'WorkerTask' && operation.taskKind !== 'AccessRemediationTask'));
  const operationItems: OperationalAlertItem[] = visibleGovernedOperations.filter(hasVisibleGovernedOperation).map((operation) => ({
    id: `governed-operation-${operation.taskId}`,
    taskId: operation.taskId,
    iconOrAbbreviation: <AlertTriangle className="h-3.5 w-3.5" />,
    title: operationTitle(operation),
    subtitle: (
      <GovernedOperationStatusPill
        operation={operation}
        beforeNavigate={beforeNavigate}
      />
    ),
    variant: operationVariant(operation),
  }));
  const alertItems = [...operationItems, ...domainItems].map((item) => ({
    ...item,
    className: cn(item.className, 'items-start'),
  }));

  if (alertItems.length === 0) return null;

  if (variant === 'trace') {
    const ownAndDomainCount = governedOperations.filter(hasVisibleGovernedOperation).length + domainItems.length;
    const maxInlineOwnAndDomain = 3;
    const initiallyVisibleItems = maxVisibleItems ?? (
      pendingOperations
        ? Math.min(maxInlineOwnAndDomain, ownAndDomainCount) + Math.max(0, initialRelatedVisibleCount)
        : 3
    );
    const hasHiddenOwnOrDomain = ownAndDomainCount > initiallyVisibleItems;
    return (
      <OperationalAlertsTrace
        items={items}
        governedOperations={visibleGovernedOperations}
        beforeNavigate={beforeNavigate}
        maxVisibleItems={initiallyVisibleItems}
        title={title ?? 'Actividad operativa'}
        moreItemsLabel={moreItemsLabel ?? (hiddenCount =>
          hasHiddenOwnOrDomain
            ? `Ver ${hiddenCount} ${hiddenCount === 1 ? 'actividad más' : 'actividades más'}`
            : `Ver ${hiddenCount} ${hiddenCount === 1 ? 'alerta relacionada' : 'alertas relacionadas'}`)}
        relatedTaskIds={effectiveRelatedTaskIds}
        showRelatedOperations={showRelatedOperations}
        groupIdentical={groupIdentical}
        overflowMode={overflowMode}
        maxHeight={maxHeight}
        className={className}
      />
    );
  }

  return (
    <SummaryCard
      className={cn('mb-0', className)}
      icon={<AlertTriangle className="h-3.5 w-3.5" />}
      title={title ?? (alertItems.length === 1 ? '1 alerta operativa' : `${alertItems.length} alertas operativas`)}
      items={alertItems}
      maxVisibleItems={maxVisibleItems}
    />
  );
}

export default OperationalAlerts;
