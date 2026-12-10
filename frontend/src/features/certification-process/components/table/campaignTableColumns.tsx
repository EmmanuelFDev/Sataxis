import { visibleEntityOperations } from '@/shared/governed-operations/governedEntityState';
import { DeleteButton, EditButton } from '@/components/shared/actions/TableActions';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import { COMPACT_DATE_COLUMN_PROPS, TableDateCell } from '@/shared/ui/DateCell/DateCell';
import { Pill } from '@/shared/ui/Pill/Pill';
import { SortableColumnButton, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import type { GridColDef } from '@mui/x-data-grid';
import { Calendar, CalendarX, Copy, Eye, Pause, Play, PlayCircle, RotateCw } from 'lucide-react';
import { createGovernanceTasksColumn } from '@/shared/ui/GovernedOperationStatusPill';
import { hasActiveGovernedEntityWork } from '@/shared/governed-operations/governedEntityState';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import {
  CAMPAIGN_PENDING_EXECUTION_STATUS,
  CAMPAIGN_STATUS_CONFIG,
  CERTIFICATION_CAMPAIGN_STATUSES,
  resolveCampaignExecutionMode,
  type CampaignRow,
} from '../../certificationProcessModel';
import { resolveCampaignDisplayStatus, campaignDisplayStatusLabel } from '../../domain/campaignDisplayStatus';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { OperationalProgressCell } from '@/shared/ui/OperationalProgressCell/OperationalProgressCell';
import type { EntityId } from '@/shared/entityId';
import { certificationProgressPresentation } from '../../domain/certificationExecutionProgress';

export interface CampaignExecutionLaunchPresentation {
  campaignId: EntityId;
  queueItemId?: EntityId | null;
  label: string;
  showTransientStatus?: boolean;
  progressPercent?: number;
  progressMessage?: string;
  progressStatus?: string;
}

function hasPendingExecution(row: CampaignRow): boolean {
  return Boolean(row.activeRunProgress?.queueItemId) && row.activeRunProgress?.isTerminal !== true;
}

function hasLiveExecution(row: CampaignRow): boolean {
  return Boolean(row.activeRunId) && hasPendingExecution(row);
}

export interface GetCampaignColumnsOptions {
  canEdit?: boolean;
  canRunDraft?: boolean;
  canRunAgain?: boolean;
  onEdit: (row: CampaignRow) => void;
  onClone?: (row: CampaignRow) => void;
  onExecute?: (row: CampaignRow) => void;
  runReasonPolicyReady?: boolean;
  createReasonPolicyReady?: boolean;
  deleteReasonPolicyReady?: boolean;
  scheduleReasonPolicyReady?: boolean;
  onDelete?: (row: CampaignRow) => void;
  onViewCertifications?: (row: CampaignRow) => void;
  onSchedule?: (row: CampaignRow) => void;
  onReprogram?: (row: CampaignRow) => void;
  onCancelSchedule?: (row: CampaignRow) => void;
  onPauseExecution?: (row: CampaignRow) => void;
  onResumeExecution?: (row: CampaignRow) => void;
  onCancelExecution?: (row: CampaignRow) => void;
  onActivateRecurrence?: (row: CampaignRow) => void;
  onReprogramRecurrence?: (row: CampaignRow) => void;
  onPauseRecurrence?: (row: CampaignRow) => void;
  onResumeRecurrence?: (row: CampaignRow) => void;
  onCancelRecurrence?: (row: CampaignRow) => void;
  timeZoneIanaId?: string;
  sort?: ColumnSort | null;
  onSort?: (field: string) => void;
  executionLaunches?: Readonly<Record<string, CampaignExecutionLaunchPresentation>>;
}

/**
 * Definición de columnas de DataGrid para la grilla de campañas de certificación.
 * Se limita estrictamente a presentación y delegación de callbacks de acción.
 */
export function getCampaignColumns({
  canEdit = true,
  canRunDraft = true,
  canRunAgain = true,
  onEdit,
  onClone,
  onExecute,
  runReasonPolicyReady = true,
  createReasonPolicyReady = true,
  deleteReasonPolicyReady = true,
  scheduleReasonPolicyReady = true,
  onDelete,
  onViewCertifications,
  onSchedule,
  onReprogram,
  onCancelSchedule,
  onPauseExecution,
  onResumeExecution,
  onCancelExecution,
  onActivateRecurrence,
  onReprogramRecurrence,
  onPauseRecurrence,
  onResumeRecurrence,
  onCancelRecurrence,
  timeZoneIanaId,
  sort,
  onSort,
  executionLaunches,
}: GetCampaignColumnsOptions): GridColDef<CampaignRow>[] {
  const ordering = (field: string, label: string): Partial<GridColDef<CampaignRow>> => ({
    sortable: false,
    renderHeader: () => <SortableColumnButton label={label} field={field} sort={sort} onSort={onSort} />,
  });

  return [
    {
      field: 'name',
      ...ordering('name', 'Nombre'),
      headerName: 'Nombre',
      flex: 1,
      minWidth: 320,
      renderCell: (params) => (
        <CellTextStack
          primary={params.value}
          secondary={params.row.scheduleDescription || params.row.code || undefined}
        />
      ),
    },
    {
      field: 'endDate',
      ...ordering('endDate', 'Vencimiento'),
      headerName: 'Vencimiento',
      ...COMPACT_DATE_COLUMN_PROPS,
      renderCell: (params) => <TableDateCell value={params.value} timeZoneIanaId={timeZoneIanaId} />,
    },
    {
      field: 'nextExecutionAt',
      headerName: 'Próxima ejecución',
      ...ordering('nextExecutionAt', 'Próxima ejecución'),
      ...COMPACT_DATE_COLUMN_PROPS,
      renderCell: ({ value }) => value ? <TableDateCell value={value} /> : null,
    },

    {
      field: 'progress',
      headerName: 'Progreso',
      description: 'Preparación 0–5%, descubrimiento 5–65%, captura 65–85%, accesos 85–90% y cierre 90–100%. El contador indica personas, fuentes, accesos o hitos de la fase; no mide conformidad ni cobertura. El avance histórico se consulta en Campañas ejecutadas.',
      sortable: false,
      minWidth: 175,
      width: 175,
      flex: 0,
      align: 'center',
      headerAlign: 'center',
      renderCell: ({ row }) => {
        const launch = executionLaunches?.[String(row.id)] ?? null;
        const rawActiveProgress = row.activeRunProgress?.progressPercent;
        const pendingExecution = hasPendingExecution(row);
        const hasLiveRun = hasLiveExecution(row);
        if (!launch && !pendingExecution && (
          row.status === CERTIFICATION_CAMPAIGN_STATUSES.Cancelled
          || row.status === CERTIFICATION_CAMPAIGN_STATUSES.Failed
        )) {
          return <CellTextStack primary="Sin ejecución activa" />;
        }
        const hasSavedRunProgress = Boolean(row.activeRunId && row.activeRunProgress && !row.activeRunProgress.isTerminal);
        const authoritativeProgress = !launch && hasSavedRunProgress
          ? rawActiveProgress
          : null;
        const terminalProgress = !launch
          && !pendingExecution
          && row.status !== CERTIFICATION_CAMPAIGN_STATUSES.Running
          && (
            row.status === CERTIFICATION_CAMPAIGN_STATUSES.PendingVerification
            || row.status === CERTIFICATION_CAMPAIGN_STATUSES.Completed
          )
          ? 100
          : null;

        const value = Math.round(Math.max(0, Math.min(
          100,
          authoritativeProgress ?? terminalProgress ?? 0,
        )));
        const displayedSource = authoritativeProgress != null
          ? 'active-run'
          : launch
            ? 'launch'
            : pendingExecution
              ? 'queued-execution'
            : terminalProgress != null
              ? 'terminal-state'
              : 'idle';
        const progressIdentity = authoritativeProgress != null
          ? row.activeRunProgress?.queueItemId
          : launch?.queueItemId;
        const presentation = certificationProgressPresentation(value);
        const message = row.activeRunProgress?.errorMessage
          || row.activeRunProgress?.progressMessage
          || (launch ? 'Esperando inicio de la ejecución.' : null)
          || `Avance ${value}%`;
        return (
          <OperationalProgressCell
            key={`certification-progress-${String(row.id)}-${displayedSource}-${String(progressIdentity ?? 'none')}`}
            percent={value}
            current={row.activeRunProgress?.progressCurrent}
            total={row.activeRunProgress?.progressTotal}
            status={row.activeRunProgress?.status ?? (launch ? 'Queued' : row.status)}
            message={message}
            countLabel={presentation.countLabel}
            phaseLabel={pendingExecution && !hasLiveRun ? 'En espera' : presentation.phaseLabel}
            className="mx-auto w-full max-w-[160px]"
          />
        );
      },
    },
    createGovernanceTasksColumn<CampaignRow>({
      getOperations: row => visibleEntityOperations(row),
      getDeletionPending: row => row.deletionPending,
      getDeletionTaskId: row => row.deletionTaskId,
    }),
    {
      field: 'status',
      ...ordering('status', 'Estado'),
      headerName: 'Estado',
      minWidth: 220,
      flex: 0,
      renderCell: (params) => {
        const currentLaunch = executionLaunches?.[String(params.row.id)] ?? null;
        const displayStatus = resolveCampaignDisplayStatus(params.row, Boolean(currentLaunch?.showTransientStatus));
        const glowColor = displayStatus === CAMPAIGN_PENDING_EXECUTION_STATUS
          ? 'amber'
          : CAMPAIGN_STATUS_CONFIG[displayStatus].variant;

        return (
          <div className="flex items-center gap-1.5 min-w-0">
            {currentLaunch?.showTransientStatus ? (
              <Pill size="sm" variant="slate" showIcon glowColor="emerald" className="animate-pulse">
                Iniciando...
              </Pill>
            ) : displayStatus === CERTIFICATION_CAMPAIGN_STATUSES.Paused ? (
              <Pill size="sm" variant="slate" showIcon glowColor="amber">Pausada</Pill>
            ) : params.row.activeRunProgress?.cancelRequested ? (
              <Pill size="sm" variant="slate" showIcon glowColor="amber">Cancelación solicitada</Pill>
            ) : params.row.activeRunProgress?.pauseRequested ? (
              <Pill size="sm" variant="slate" showIcon glowColor="amber">Pausa solicitada</Pill>
            ) : (
              <Pill
                size="sm"
                variant="slate"
                showIcon
                glowColor={glowColor}
              >
                {campaignDisplayStatusLabel(displayStatus)}
              </Pill>
            )}
          </div>
        );
      },
    },
    {
      field: 'actions',
      headerName: '',
      sortable: false,
      minWidth: 100,
      width: 100,
      flex: 0,
      filterable: false,
      disableColumnMenu: true,
      align: 'right',
      headerAlign: 'right',
      renderCell: (params) => {
        const row = params.row;
        const rawStatus = row.status;
        const isDraft = rawStatus === CERTIFICATION_CAMPAIGN_STATUSES.Draft;
        const isScheduled = rawStatus === CERTIFICATION_CAMPAIGN_STATUSES.Scheduled;
        const isRunning =
          rawStatus === CERTIFICATION_CAMPAIGN_STATUSES.Running ||
          String(rawStatus).toLowerCase() === 'running' ||
          hasPendingExecution(row);
        const governedWorkActive = hasActiveGovernedEntityWork(row);
        const currentLaunch = executionLaunches?.[String(row.id)] ?? null;
        const definitionBlocked = governedWorkActive || row.canManage === false;
        const copyBlocked = row.canManage === false || row.deletionPending
          || row.governedOperations?.some(operation => operation.operationType === 'Delete'
            && hasActiveGovernedOperationWork(operation));
        // Una agenda aplicada puede conservar su ejecución hija en espera.
        // Esa espera no es una propuesta de cambio pendiente de aplicar.
        const scheduleGovernanceBlocked = row.governedOperations?.some(operation =>
          hasActiveGovernedOperationWork(operation)
          && !(operation.operationType === 'Schedule' && operation.applied)) ?? governedWorkActive;
        const operationBlocked = definitionBlocked
          || Boolean(currentLaunch)
          || hasPendingExecution(row);
        const scheduleChangeBlocked = copyBlocked || scheduleGovernanceBlocked || Boolean(currentLaunch)
          || Boolean(row.activeRunId) || row.activeRunProgress?.status === 'Running';

        const executionMode = resolveCampaignExecutionMode(row);
        const recurring = Boolean(row.recurrenceFrequency) || executionMode === 'Recurring';
        const recurrenceStatus = row.recurrenceStatus ? row.recurrenceStatus.toLowerCase() : '';
        const recurrenceControllable = recurrenceStatus === 'active' || recurrenceStatus === 'paused';
        const recurrencePaused = recurrenceStatus === 'paused';

        const actionItems = [];

        const progress = row.activeRunProgress;
        if (row.activeRunId && progress && !progress.isTerminal) {
          const controlBlocked = row.canManage === false || !row.rowVersion || Boolean(progress.cancelRequested);
          if (onPauseExecution && progress.status === 'Running') {
            actionItems.push(<DropdownListItem key="pause-execution" icon={<Pause className="w-4 h-4 text-inherit" />}
              label="Pausar ejecución" isDisabled={controlBlocked || Boolean(progress.pauseRequested)}
              onClick={() => onPauseExecution(row)} />);
          }
          if (onResumeExecution && progress.status === 'Paused') {
            actionItems.push(<DropdownListItem key="resume-execution" icon={<PlayCircle className="w-4 h-4 text-inherit" />}
              label="Reanudar ejecución" isDisabled={controlBlocked} onClick={() => onResumeExecution(row)} />);
          }
          if (onCancelExecution) {
            actionItems.push(<DropdownListItem key="cancel-execution" icon={<CalendarX className="w-4 h-4 text-inherit" />}
              label="Cancelar ejecución" isDisabled={controlBlocked} onClick={() => onCancelExecution(row)} />);
          }
        }

        // Ejecutar
        if (onExecute && !isRunning && (isDraft ? canRunDraft : canRunAgain)) {
          actionItems.push(
            <DropdownListItem
              key="execute"
              icon={<Play className="w-4 h-4 text-inherit" />}
              label="Ejecutar"
              isDisabled={operationBlocked || !runReasonPolicyReady || (isDraft && !createReasonPolicyReady)}
              onClick={() => onExecute(row)}
            />
          );
        }

        // Programación y Recurrencia
        if (recurring) {
          if (!recurrenceStatus && row.canEdit && onActivateRecurrence) {
            actionItems.push(
              <DropdownListItem
                key="activate-recurrence"
                icon={<RotateCw className="w-4 h-4 text-inherit" />}
                label="Activar recurrencia"
                isDisabled={operationBlocked || !scheduleReasonPolicyReady || !createReasonPolicyReady}
                onClick={() => onActivateRecurrence(row)}
              />
            );
          }
          if (recurrenceControllable && onReprogramRecurrence) {
            actionItems.push(
              <DropdownListItem
                key="reprogram-recurrence"
                icon={<Calendar className="w-4 h-4 text-inherit" />}
                label="Reprogramar recurrencia"
                isDisabled={operationBlocked}
                onClick={() => onReprogramRecurrence(row)}
              />
            );
          }
          if (recurrenceControllable && (onPauseRecurrence || onResumeRecurrence)) {
            if (recurrencePaused && onResumeRecurrence) {
              actionItems.push(
                <DropdownListItem
                  key="resume-recurrence"
                  icon={<PlayCircle className="w-4 h-4 text-inherit" />}
                  label="Reanudar recurrencia"
                  isDisabled={operationBlocked}
                  onClick={() => onResumeRecurrence(row)}
                />
              );
            } else if (!recurrencePaused && onPauseRecurrence) {
              actionItems.push(
                <DropdownListItem
                  key="pause-recurrence"
                  icon={<Pause className="w-4 h-4 text-inherit" />}
                  label="Pausar recurrencia"
                  isDisabled={operationBlocked}
                  onClick={() => onPauseRecurrence(row)}
                />
              );
            }
          }
          if (recurrenceControllable && onCancelRecurrence) {
            actionItems.push(
              <DropdownListItem
                key="cancel-recurrence"
                icon={<CalendarX className="w-4 h-4 text-inherit" />}
                label="Cancelar recurrencia"
                isDisabled={operationBlocked}
                onClick={() => onCancelRecurrence(row)}
              />
            );
          }
        } else if (executionMode === 'ScheduleOnce') {
          // Sólo las campañas con modo de programación única admiten programar o reprogramar
          if (isScheduled) {
            if (onReprogram) {
              actionItems.push(
                <DropdownListItem
                  key="reprogram"
                  icon={<Calendar className="w-4 h-4 text-inherit" />}
                  label="Reprogramar"
                  isDisabled={scheduleChangeBlocked}
                  onClick={() => onReprogram(row)}
                />
              );
            }
            if (onCancelSchedule) {
              actionItems.push(
                <DropdownListItem
                  key="cancel-schedule"
                  icon={<CalendarX className="w-4 h-4 text-inherit" />}
                  label="Cancelar programación"
                  isDisabled={scheduleChangeBlocked}
                  onClick={() => onCancelSchedule(row)}
                />
              );
            }
          } else if (row.canEdit && onSchedule) {
            actionItems.push(
              <DropdownListItem
                key="schedule"
                icon={<Calendar className="w-4 h-4 text-inherit" />}
                label="Programar"
                isDisabled={operationBlocked}
                onClick={() => onSchedule(row)}
              />
            );
          }
        }

        // Ir a ejecuciones
        const hasExecutions =
          !isDraft &&
          (row.status !== CERTIFICATION_CAMPAIGN_STATUSES.Scheduled ||
            (row.recurrenceGeneratedOccurrences ?? 0) > 0);

        if (hasExecutions && onViewCertifications) {
          actionItems.push(
            <DropdownListItem
              key="view-executions"
              icon={<PlayCircle className="w-4 h-4 text-inherit" />}
              label="Ir a ejecuciones"
              onClick={() => onViewCertifications(row)}
            />
          );
        }

        // Editar / Abrir
        if (row.canEdit && canEdit) {
          actionItems.push(
            <EditButton
              key="edit"
              label="Editar"
              onClick={() => onEdit(row)}
            />
          );
        } else {
          actionItems.push(
            <DropdownListItem
              key="view"
              icon={<Eye className="w-4 h-4 text-inherit" />}
              label="Abrir certificación"
              onClick={() => onEdit(row)}
            />
          );
        }

        // Clonar
        if (onClone) {
          actionItems.push(
            <DropdownListItem
              key="clone"
              icon={<Copy className="w-4 h-4 text-inherit" />}
              label="Crear Copia"
              isDisabled={copyBlocked}
              onClick={() => onClone(row)}
            />
          );
        }

        // Eliminar
        if (onDelete) {
          actionItems.push(
            <DeleteButton
              key="delete"
              label="Eliminar"
              isDanger
              disabled={row.canManage === false || Boolean(currentLaunch) || !row.canDelete || !deleteReasonPolicyReady}
              onClick={() => onDelete(row)}
            />
          );
        }

        return (
          <TableButtonDropdown
            headerMode="none"
            buttons={actionItems}
          />
        );
      },
    },
  ];
}
