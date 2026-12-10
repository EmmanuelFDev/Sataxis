import type { ComponentProps, ReactNode } from 'react';
import { AlertTriangle } from 'lucide-react';
import { SelectorItemRow } from '@/shared/ui/ItemListSelector/SelectorItemRow';
import { Pill } from '@/shared/ui/Pill/Pill';
import { StatusIndicatorPill } from '@/components/PriorityPill';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { GovernedOperationStatusCell } from '@/shared/ui/GovernedOperationStatusPill';
import type { GovernedOperationHistoryControl } from '@/shared/ui/GovernedOperationStatusPill/GovernedOperationStatusCell';

export interface PersonAssignmentRowProps {
  id: string;
  title: string;
  subtitle?: string;
  isPrimary?: boolean;
  status?: string;
  showConfiguredStatus?: boolean;
  statusPending?: boolean;
  source?: string;
  deletionPending?: boolean;
  isPendingDeparture?: boolean;
  governedOperation?: GovernedOperationSummary | null;
  governedOperations?: readonly GovernedOperationSummary[];
  relatedOperations?: readonly GovernedOperationSummary[];
  operationDisplay?: 'pending' | 'history';
  operationHistoryPage?: GovernedOperationHistoryControl;
  hasActiveOperationWork?: boolean;
  validFrom?: string;
  validTo?: string | null;
  disabled?: boolean;
  /** Mantiene disponible el menú de navegación aunque el formulario esté en solo lectura. */
  allowActionWhenDisabled?: boolean;
  action?: ReactNode;
  /** Menú alternativo durante trabajo gobernado. Si se omite, se conserva el menú normal. */
  pendingAction?: ReactNode;
  secondaryAction?: ReactNode;
  statusPrefix?: ReactNode;
  statusSupplement?: ReactNode;
  showStatusAlongsideOperations?: boolean;
  className?: string;
  tooltipContent?: ReactNode;
  tooltipSide?: ComponentProps<typeof SelectorItemRow>['tooltipSide'];
  tooltipAlign?: ComponentProps<typeof SelectorItemRow>['tooltipAlign'];
  tooltipFollowCursor?: boolean;
  tooltipDisabled?: boolean;
  onClick?: (e: React.MouseEvent<HTMLDivElement>) => void;
  isSelected?: boolean;
}

/**
 * Componente unificado para filas de asignación (posiciones organizativas y roles laborales)
 * basado en SelectorItemRow del sistema ItemListSelector.
 * Respeta el principio DRY unificando presentación, avatares, badges y acciones.
 */
export function PersonAssignmentRow({
  id,
  title,
  subtitle,
  isPrimary,
  status,
  showConfiguredStatus = true,
  statusPending = false,
  deletionPending,
  isPendingDeparture,
  governedOperation,
  governedOperations,
  relatedOperations,
  operationDisplay = 'pending',
  operationHistoryPage,
  hasActiveOperationWork,
  validFrom,
  validTo,
  disabled = false,
  allowActionWhenDisabled = false,
  action,
  pendingAction,
  secondaryAction,
  statusPrefix,
  statusSupplement,
  showStatusAlongsideOperations = false,
  className,
  tooltipContent,
  tooltipSide,
  tooltipAlign,
  tooltipFollowCursor,
  tooltipDisabled,
  onClick,
  isSelected,
}: PersonAssignmentRowProps) {
  const operations = governedOperations ?? (governedOperation ? [governedOperation] : []);
  const governedWorkActive = hasActiveOperationWork ?? operations.some(hasActiveGovernedOperationWork);
  const hasDeparture = deletionPending || isPendingDeparture || governedWorkActive;

  const dateText = !subtitle && (validFrom || validTo)
    ? [
      validFrom ? `Desde: ${validFrom.split('T')[0]}` : null,
      validTo ? `Hasta: ${validTo.split('T')[0]}` : null,
    ]
      .filter(Boolean)
      .join(' · ')
    : null;

  const secondaryText = [subtitle, dateText].filter(Boolean).join(' | ');

  const normalizedStatusLower = String(status ?? '').trim().toLowerCase();
  const isClosed =
    normalizedStatusLower === 'closed' ||
    normalizedStatusLower === 'finalizada' ||
    normalizedStatusLower === 'finalizado' ||
    normalizedStatusLower === 'inactive' ||
    normalizedStatusLower === 'inactivo';
  const isCancelled =
    normalizedStatusLower === 'cancelled' ||
    normalizedStatusLower === 'canceled' ||
    normalizedStatusLower === 'cancelada' ||
    normalizedStatusLower === 'cancelado';
  const isScheduled =
    normalizedStatusLower === 'scheduled' ||
    normalizedStatusLower === 'programada' ||
    normalizedStatusLower === 'programado';
  const isCurrent =
    !isClosed &&
    !isCancelled &&
    !isScheduled &&
    (normalizedStatusLower === 'current' ||
      normalizedStatusLower === 'vigente' ||
      normalizedStatusLower === 'active' ||
      normalizedStatusLower === 'activo' ||
      !status);
  const isPrimaryAssignment = isPrimary === true || String(isPrimary).toLowerCase() === 'true';
  const entityStatusIndicator = isCurrent ? null : isClosed ? (
    <StatusIndicatorPill value={normalizedStatusLower === 'finalizada' ? 'Finalizada' : 'Inactivo'} minimal={false} />
  ) : status ? (
    <StatusIndicatorPill value={status} minimal={false} hideWhenActive />
  ) : null;

  const statusIndicator = (
    <div className={`flex min-w-0 max-w-full items-center gap-1.5 overflow-hidden${statusPending ? ' opacity-50' : ''}`}>
      {statusPrefix && <div className="shrink-0">{statusPrefix}</div>}
      {!showConfiguredStatus ? (
        (operations.length > 0 || operationHistoryPage) ? <GovernedOperationStatusCell operations={operations} purpose={operationDisplay} fillAvailableWidth={false} historyPage={operationHistoryPage} /> : null
      ) : isPrimary !== undefined ? (
        /* Modo asignación organizativa (puesto principal / secundario) */
        <>
          {isCurrent && isPrimaryAssignment && (
            <Pill variant="slate" type="item" size="sm">Principal</Pill>
          )}
          {(operations.length > 0 || operationHistoryPage) ? (
            <GovernedOperationStatusCell operations={operations} purpose={operationDisplay} fillAvailableWidth={false} historyPage={operationHistoryPage} />
          ) : hasDeparture ? (
            <Pill variant="amber" size="xs" className="person-assignment-pending-pill flex items-center gap-1">
              <AlertTriangle className="size-3 shrink-0" />
              {deletionPending
                ? isScheduled
                  ? 'Cancelación pendiente'
                  : 'Eliminación pendiente'
                : 'Baja pendiente'}
            </Pill>
          ) : isClosed ? (
            <Pill variant="slate" size="xs">
              Finalizada
            </Pill>
          ) : isCancelled ? (
            <Pill variant="slate" size="xs">
              Cancelada
            </Pill>
          ) : isScheduled ? (
            <Pill variant="slate" size="xs">
              Programada
            </Pill>
          ) : !isCurrent && status ? (
            <Pill variant="slate" size="xs">
              {status}
            </Pill>
          ) : null}
        </>
      ) : (
        /* Modo rol laboral / asignación directa general */
        (operations.length > 0 || operationHistoryPage) ? (
          <>
            <GovernedOperationStatusCell operations={operations} purpose={operationDisplay} fillAvailableWidth={false} historyPage={operationHistoryPage} />
            {showStatusAlongsideOperations && entityStatusIndicator}
          </>
        ) : hasDeparture ? (
          <Pill variant="amber" size="xs" className="person-assignment-pending-pill flex items-center gap-1">
            <AlertTriangle className="size-3 shrink-0" />
            {deletionPending
              ? isScheduled
                ? 'Cancelación pendiente'
                : 'Eliminación pendiente'
              : 'Baja pendiente'}
          </Pill>
        ) : isClosed ? (
          entityStatusIndicator
        ) : isCancelled ? (
          <Pill variant="slate" size="xs">
            Cancelada
          </Pill>
        ) : isScheduled ? (
          <Pill variant="slate" size="xs">
            Programada
          </Pill>
        ) : isCurrent ? (
          entityStatusIndicator
        ) : status ? (
          <Pill variant="slate" size="xs">
            {status}
          </Pill>
        ) : null
      )}
      {/* Origen oculto temporalmente: no aporta información operativa en esta vista.
      {source && (
        <Pill variant="slate" type="muted" size="xs">
          {source}
        </Pill>
      )} */}
      {!!relatedOperations?.length && <GovernedOperationStatusCell operations={relatedOperations}
        readOnly fillAvailableWidth={false} />}
      {statusSupplement && <div className="shrink-0">{statusSupplement}</div>}
    </div>
  );

  // La selección visual representa únicamente la asignación principal vigente.
  // Una asignación principal programada conserva su estado sin parecer seleccionada.
  const selectedAsPrimary = isCurrent && isPrimaryAssignment;
  const selected = Boolean(isSelected || selectedAsPrimary);
  const contextAction = disabled && !allowActionWhenDisabled
    ? undefined
    : hasDeparture
      ? pendingAction ?? action
      : action;

  return (
    <SelectorItemRow
      item={{
        id,
        name: title,
        secondaryText,
        statusIndicator,
        rowTone: deletionPending || governedWorkActive ? 'pending' : undefined,
      }}
      isSelected={selected}
      disabled={disabled}
      onClick={disabled ? undefined : onClick}
      action={contextAction}
      secondaryAction={disabled || hasDeparture ? undefined : secondaryAction}
      className={disabled ? undefined : className}
      tooltipContent={tooltipContent}
      tooltipSide={tooltipSide}
      tooltipAlign={tooltipAlign}
      tooltipFollowCursor={tooltipFollowCursor}
      tooltipDisabled={tooltipDisabled}
    />
  );
}
