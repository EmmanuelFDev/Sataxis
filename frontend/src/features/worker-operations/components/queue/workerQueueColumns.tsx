import type { GridColDef } from '@mui/x-data-grid';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { CopyButton } from '@/shared/ui/Buttons/CopyButton';
import { Pill } from '@/shared/ui/Pill/Pill';
import { executionResultSummary } from '@/shared/utils/executionResultSummary';
import { SortableColumnButton, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import type { WorkerQueueItem } from '../../domain/workerOperation.types';
import {
  translateQueueName,
  translateStatus,
  translateWaitingReason,
  isGenericCertificationProgressMessage,
  workerOperationTitle,
} from '../../domain/workerOperationPresentation';
import {
  getOperationalEffectiveProgress,
  getWorkerEffectiveStatusMeta,
} from '../../domain/workerOperationStatus';
import { WorkerOperationDateCell } from '../WorkerOperationDateCell';
import { WorkerOperationActionsMenu } from './WorkerOperationActionsMenu';
import CriticidadIndicator from '@/shared/ui/Pill/CriticidadIndicator';
import { OperationalProgressCell } from '@/shared/ui/OperationalProgressCell/OperationalProgressCell';
import { COMPACT_DATE_COLUMN_PROPS } from '@/shared/ui/DateCell/DateCell';
import { ExpandableResultCell } from '@/shared/ui/ExpandableResultCell/ExpandableResultCell';

export interface WorkerQueueColumnsOptions {
  sort?: ColumnSort | null;
  onSort?: (field: string) => void;
  onOpenDetail: (item: WorkerQueueItem) => void;
  onPause?: (item: WorkerQueueItem) => void;
  onResume?: (item: WorkerQueueItem) => void;
  onRetry?: (item: WorkerQueueItem) => void;
  onCancel?: (item: WorkerQueueItem) => void;
  onObserve?: (item: WorkerQueueItem) => void;
}

interface WorkerListResult {
  status?: string;
  errorMessage?: string;
}

function readWorkerListResult(resultJson: string): WorkerListResult | null {
  if (!resultJson || resultJson === '{}') return null;
  try {
    const value = JSON.parse(resultJson) as {
      status?: unknown;
      Status?: unknown;
      errorMessage?: unknown;
      ErrorMessage?: unknown;
    };
    const status = typeof value.status === 'string'
      ? value.status
      : typeof value.Status === 'string'
        ? value.Status
        : undefined;
    const errorMessage = typeof value.errorMessage === 'string'
      ? value.errorMessage
      : typeof value.ErrorMessage === 'string'
        ? value.ErrorMessage
        : undefined;
    return status || errorMessage ? { status, errorMessage } : null;
  } catch {
    return null;
  }
}

function workerStatusDetail(row: WorkerQueueItem): string | undefined {
  const details: string[] = [];
  const overallStatus = row.overallSummary?.status;

  if (overallStatus && overallStatus !== row.status) {
    details.push(`Estado general: ${translateStatus(overallStatus)}`);
  }

  if (row.waitingReasonCode) {
    details.push(translateWaitingReason(row.waitingReasonCode));
  } else if (row.waitingForResource) {
    details.push(`En espera de ${row.waitingForResource}`);
  }

  if ((row.directDependentCount ?? 0) > 0) {
    const count = row.directDependentCount ?? 0;
    details.push(`Bloquea ${count} ${count === 1 ? 'trabajo' : 'trabajos'}`);
  }

  if (row.status === 'Cancelled' && row.cancelReason) {
    details.push(`Motivo: ${row.cancelReason}`);
  }

  return details.length > 0 ? details.join(' • ') : undefined;
}

function hasResultJson(resultJson: string): boolean {
  const value = resultJson?.trim();
  return Boolean(value && value !== '{}' && value !== 'null' && value !== '[]');
}

function workerResultText(row: WorkerQueueItem): string | undefined {
  if (hasResultJson(row.resultJson)) {
    const summary = executionResultSummary(row.resultJson, '');
    if (summary) return summary;

    const result = readWorkerListResult(row.resultJson);
    if (result?.errorMessage) return result.errorMessage;
    if (row.errorMessage) return row.errorMessage;
    if (result?.status) return translateStatus(result.status);

    return 'Resultado registrado';
  }

  if (row.errorMessage) return row.errorMessage;
  if (row.progressMessage && !isGenericCertificationProgressMessage(row, row.progressMessage)) {
    return row.progressMessage;
  }
  return workerStatusDetail(row);
}

function showsCertificationSchedule(row: WorkerQueueItem): boolean {
  return row.jobType === 'CertificationCampaign.Execute'
    && ['Queued', 'Scheduled'].includes(row.status)
    && Boolean(row.availableAt)
    && Boolean(row.progressMessage)
    && !isGenericCertificationProgressMessage(row, row.progressMessage)
    && !row.errorMessage
    && !hasResultJson(row.resultJson);
}

function workerAssignmentLabel(row: WorkerQueueItem): string {
  if (row.lockedByWorkerName) {
    return row.lockedByWorkerName;
  }

  if (['Completed', 'Failed', 'Cancelled', 'Rejected'].includes(row.status)) {
    return 'Reserva liberada';
  }

  if (row.status === 'Paused') {
    return 'Sin reserva activa';
  }

  if (row.status === 'Running') {
    return 'Worker no informado';
  }

  return 'Pendiente de asignación';
}

function workerPriorityLabel(priority: string | null | undefined): string | undefined {
  if (!priority) return undefined;
  const labels: Record<string, string> = {
    Critical: 'crítica',
    High: 'alta',
    Normal: 'normal',
    Low: 'baja',
  };
  return `Prioridad ${labels[priority] ?? priority}`;
}

export function getWorkerQueueColumns({
  sort,
  onSort,
  onOpenDetail,
  onPause,
  onResume,
  onRetry,
  onCancel,
  onObserve,
}: WorkerQueueColumnsOptions): GridColDef<WorkerQueueItem>[] {
  const ordering = (field: string, label: string): Partial<GridColDef<WorkerQueueItem>> => {
    if (!onSort) {
      return {
        headerName: label,
      };
    }
    return {
      sortable: false,
      renderHeader: () => (
        <SortableColumnButton label={label} field={field} sort={sort} onSort={onSort} />
      ),
    };
  };

  return [
    {
      field: 'jobType',
      ...ordering('jobType', 'Tipo de operación'),
      minWidth: 320,
      flex: 1.35,
      renderCell: ({ row }: { row: WorkerQueueItem }) => {
        const typeLabel = row.operationLabel || workerOperationTitle(row);
        const publicId = String(row.id);
        const shortPublicId = publicId.split('-')[0] || publicId;

        return (
          <div className='flex items-center gap-3'>
            <CriticidadIndicator value={row.priority} minimal size='xs' />
            <CellTextStack
              primary={typeLabel}
              primaryClassName="py-1 text-sm font-semibold leading-4 text-primary-color !overflow-visible !whitespace-normal !text-clip break-words"
              secondary={(
                <div className="flex min-w-0 items-center gap-1.5 whitespace-nowrap">
                  <span
                    className="select-text font-mono text-[10px] font-normal text-secondary-color"
                    title={`ID público: ${publicId}`}
                  >
                    {shortPublicId}
                  </span>
                  <CopyButton
                    text={publicId}
                    label="Copiar ID público"
                    copiedLabel="ID copiado"
                    showText={false}
                    tooltipText="Copiar ID público"
                    size="xs"
                    className="!border-0 !bg-transparent !p-0.5"
                  />
                </div>
              )}
              secondaryClassName="text-xs font-normal text-secondary-color !overflow-visible !whitespace-normal !text-clip"
            />
          </div>
        );
      },
    },
    {
      field: 'queueName',
      ...ordering('QueueName1', 'Cola de trabajo'),
      minWidth: 160,
      flex: 1.1,
      renderCell: ({ row }: { row: WorkerQueueItem }) => {
        const qLabel = translateQueueName(row.queueName);
        const priorityLabel = workerPriorityLabel(row.priority);

        return (
          <CellTextStack
            primary={qLabel}
            primaryClassName="truncate text-sm font-normal text-primary-color"
            secondary={priorityLabel}
          />
        );
      },
    },
    {
      field: 'progressPercent',
      ...ordering('progressPercent', 'Progreso'),
      minWidth: 140,
      flex: 1,
      renderCell: ({ row }: { row: WorkerQueueItem }) => {
        const effectiveProgress = getOperationalEffectiveProgress(row);
        return <OperationalProgressCell
          percent={effectiveProgress.percent}
          current={effectiveProgress.current}
          total={effectiveProgress.total}
          status={effectiveProgress.visualStatus}
          message={row.overallSummary?.progressMessage ?? row.progressMessage}
        />;
      },
    },
    {
      field: 'lockedByWorkerName',
      ...ordering('lockedByWorkerName', 'Worker'),
      minWidth: 140,
      flex: 1,
      renderCell: ({ row }: { row: WorkerQueueItem }) => {
        return (
          <CellTextStack
            primary={workerAssignmentLabel(row)}
            primaryClassName="truncate text-sm font-normal text-primary-color"
            secondary={`Intento ${row.attempts} de ${row.maxAttempts}`}
          />
        );
      },
    },
    {
      field: 'startedAt',
      ...ordering('startedAt', 'Inicio'),
      ...COMPACT_DATE_COLUMN_PROPS,
      renderCell: ({ row }: { row: WorkerQueueItem }) => (
        <WorkerOperationDateCell
          value={row.startedAt}
        />
      ),
    },
    {
      field: 'finishedAt',
      ...ordering('finishedAt', 'Fin'),
      ...COMPACT_DATE_COLUMN_PROPS,
      renderCell: ({ row }: { row: WorkerQueueItem }) => (
        <WorkerOperationDateCell
          value={row.finishedAt}
        />
      ),
    },
    {
      field: 'resultJson',
      headerName: 'Resultado',
      minWidth: 220,
      flex: 1.35,
      sortable: false,
      renderCell: ({ row }: { row: WorkerQueueItem }) => {
        const resultText = workerResultText(row);
        const showSchedule = showsCertificationSchedule(row);

        if (!resultText && !showSchedule) return '—';

        return (
          <div className="flex w-full flex-col py-2 text-xs font-normal leading-5 text-secondary-color">
            {resultText && (
              <ExpandableResultCell lines={[resultText]} />
            )}
            {showSchedule && (
              <span className="flex flex-wrap items-baseline gap-x-1">
                <span>Programada para:</span>
                <WorkerOperationDateCell value={row.availableAt} fallback="-" mode="inline" />
              </span>
            )}
          </div>
        );
      },
    },
    {
      field: 'status',
      ...ordering('status', 'Estado'),
      minWidth: 125,
      flex: 0.8,
      renderCell: ({ row }: { row: WorkerQueueItem }) => {
        const meta = getWorkerEffectiveStatusMeta(row);

        return (
          <Pill
            size="xs"
            variant="slate"
            showIcon
            glowColor={meta.glowColor}
            className="truncatePill font-semibold"
            title={meta.label}
            tooltipTriggerClassName="truncatePillTrigger"
          >
            <span className="truncatePillLabel">{meta.compactLabel ?? meta.label}</span>
          </Pill>
        );
      },
    },
    {
      field: 'actions',
      headerName: '',
      width: 70,
      minWidth: 70,
      sortable: false,
      filterable: false,
      disableColumnMenu: true,
      align: 'right',
      headerAlign: 'right',
      renderCell: ({ row }: { row: WorkerQueueItem }) => (
        <div className="flex w-full justify-end">
          <WorkerOperationActionsMenu
            item={row}
            onOpenDetail={onOpenDetail}
            onPause={onPause}
            onResume={onResume}
            onRetry={onRetry}
            onCancel={onCancel}
            onObserve={onObserve}
          />
        </div>
      ),
    },
  ];
}
