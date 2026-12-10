import { createGovernanceTasksColumn } from '@/shared/ui/GovernedOperationStatusPill';
import { visibleEntityOperations } from '@/shared/governed-operations/governedEntityState';
import { Button } from '@/components/ui/button';
import { AlertTriangle, Play } from 'lucide-react';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { ViewDetailButton } from '@/components/shared/actions/TableActions';
import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import { COMPACT_DATE_COLUMN_PROPS, DateCell, TableDateCell } from '@/shared/ui/DateCell/DateCell';
import { Pill, type PillVariant } from '@/shared/ui/Pill/Pill';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import type { DataTableColDef } from '@/shared/ui/DataTable/DataTable.types';
import { SortableColumnButton, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { OperationalProgressCell } from '@/shared/ui/OperationalProgressCell/OperationalProgressCell';
import { certificationProgressPresentation } from '../../domain/certificationExecutionProgress';
import type { EntityId } from '@/shared/entityId';
import type {
  CampaignRunRow,
  CertificationRunStatus,
} from '../../domain/certificationExecution.types';

const COMPACT_COLUMN_SPACING: Pick<DataTableColDef<CampaignRunRow>, 'cellClassName' | 'headerClassName'> = {
  cellClassName: '!px-2',
  headerClassName: '!px-2',
};

const COMPACT_DATE_COLUMN_WIDTH = COMPACT_DATE_COLUMN_PROPS.width - 8;
const VERIFICATION_SEPARATE_MIN_CONTAINER_WIDTH = 1650;

export interface CertificationExecutionLaunchPresentation {
  runId: EntityId;
  campaignId: EntityId;
  label: string;
  showTransientStatus?: boolean;
  progressPercent?: number;
  progressMessage?: string;
  progressStatus?: string;
}

function inferredRunProgress(run: CampaignRunRow): number {
  return run.progress?.progressPercent ?? 0;
}

function completedEvaluationProgress(status: CertificationRunStatus): boolean {
  return status === 'Completed'
    || status === 'CompletedWithIncidents'
    || status === 'NoEvidence'
    || status === 'PendingVerification'
    || status === 'Verified';
}

function pendingMetricLabel(status: CertificationRunStatus, runningLabel: string): string | null {
  switch (status) {
    case 'Queued':
      return 'Pendiente de procesamiento';
    case 'Running':
      return runningLabel;
    case 'Paused':
      return 'Evaluación pausada';
    default:
      return null;
  }
}

export interface GetCertificationExecutionColumnsOptions {
  onOpenRun: (run: CampaignRunRow) => void;
  onExecuteCampaign?: (run: CampaignRunRow) => void;
  executePolicyUnavailableReason: string | undefined;
  onOpenDeviations?: (run: CampaignRunRow) => void;
  onOpenIncidents?: (run: CampaignRunRow) => void;
  timeZoneIanaId?: string;
  sort?: ColumnSort | null;
  onSort?: (field: string) => void;
  executionLaunches?: Readonly<Record<string, CertificationExecutionLaunchPresentation>>;
}

function statusPillVariant(status: CertificationRunStatus): PillVariant {
  switch (status) {
    case 'Completed':
    case 'Verified':
      return 'emerald';
    case 'Running':
      return 'emerald';
    case 'Queued':
      return 'blue';
    case 'Failed':
      return 'rose';
    case 'NoEvidence':
    case 'Paused':
    case 'CompletedWithIncidents':
      return 'amber';
    case 'PendingVerification':
      return 'purple';
    default:
      return 'slate';
  }
}

function statusLabel(status: CertificationRunStatus): string {
  switch (status) {
    case 'Completed':
      return 'Completada';
    case 'Running':
      return 'En ejecución';
    case 'Paused':
      return 'Pausada';
    case 'Queued':
      return 'En cola';
    case 'Failed':
      return 'Fallida';
    case 'Cancelled':
      return 'Cancelada';
    case 'NoEvidence':
      return 'Sin evidencia';
    case 'CompletedWithIncidents':
      return 'Con incidentes';
    case 'PendingVerification':
      return 'Pendiente de verificación';
    case 'Verified':
      return 'Verificada';
    case 'Idle':
      return 'Inactiva';
    default:
      return status;
  }
}

export function getCertificationExecutionColumns({
  onOpenRun,
  onExecuteCampaign,
  executePolicyUnavailableReason,
  onOpenDeviations,
  onOpenIncidents,
  sort,
  onSort,
  timeZoneIanaId,
  executionLaunches,
}: GetCertificationExecutionColumnsOptions): DataTableColDef<CampaignRunRow>[] {
  const ordering = (field: string, label: string): Partial<DataTableColDef<CampaignRunRow>> => ({
    sortable: false,
    renderHeader: () => (
      <SortableColumnButton label={label} field={field} sort={sort} onSort={onSort} />
    ),
  });

  return [
    {
      field: 'campaignName',
      headerName: 'Nombre',
      ...ordering('campaignName', 'Nombre'),
      ...COMPACT_COLUMN_SPACING,
      flex: 1.4,
      minWidth: 192,
      renderCell: (params) => (
        <CellTextStack
          primary={params.value}
          secondary={params.row.campaignDeleted
            ? `Campaña eliminada · ${params.row.code}`
            : params.row.isOptimistic ? (params.row.code || 'Enviando al worker…') : params.row.code}
        />
      ),
    },
    {
      field: 'startedAt',
      headerName: 'Inicio',
      ...ordering('startedAt', 'Inicio'),
      ...COMPACT_DATE_COLUMN_PROPS,
      ...COMPACT_COLUMN_SPACING,
      width: COMPACT_DATE_COLUMN_WIDTH,
      minWidth: COMPACT_DATE_COLUMN_WIDTH,
      renderCell: (params) => <TableDateCell value={params.value} timeZoneIanaId={timeZoneIanaId} />,
    },
    {
      field: 'finishedAt',
      headerName: 'Fin',
      ...ordering('finishedAt', 'Fin'),
      ...COMPACT_DATE_COLUMN_PROPS,
      ...COMPACT_COLUMN_SPACING,
      width: COMPACT_DATE_COLUMN_WIDTH,
      minWidth: COMPACT_DATE_COLUMN_WIDTH,
      renderCell: (params) => <TableDateCell value={params.value} timeZoneIanaId={timeZoneIanaId} />,
    },
    {
      field: 'verifiedAt',
      headerName: 'Verificación',
      ...ordering('verifiedAt', 'Verificación'),
      ...COMPACT_DATE_COLUMN_PROPS,
      ...COMPACT_COLUMN_SPACING,
      width: COMPACT_DATE_COLUMN_PROPS.width,
      minWidth: COMPACT_DATE_COLUMN_PROPS.minWidth,
      responsive: {
        minContainerWidth: VERIFICATION_SEPARATE_MIN_CONTAINER_WIDTH,
        groupId: 'lifecycle',
        priority: 2,
      },
      renderCell: (params) => <TableDateCell value={params.value} timeZoneIanaId={timeZoneIanaId} />,
    },
    {
      field: 'progress',
      headerName: 'Progreso',
      description: 'Preparación 0–5%, descubrimiento 5–65%, captura 65–85%, accesos 85–90% y cierre 90–100%. El contador indica personas, fuentes, accesos o hitos de la fase; no mide conformidad ni cobertura.',
      ...COMPACT_COLUMN_SPACING,
      sortable: false,
      minWidth: 167,
      width: 167,
      align: 'center',
      headerAlign: 'center',
      renderCell: ({ row }) => {
        const evaluationCompleted = completedEvaluationProgress(row.status);
        const launch = executionLaunches?.[String(row.id)] ?? null;

        const reportedProgress = launch?.progressPercent ?? inferredRunProgress(row);
        const jobNotCompleted = row.progress && row.progress.status !== 'Completed';
        const progress = evaluationCompleted && !jobNotCompleted
          ? 100
          : Math.round(Math.max(0, Math.min(100, reportedProgress)));
        const presentation = certificationProgressPresentation(progress);

        const message = row.progress?.errorMessage
          || launch?.progressMessage
          || row.progress?.progressMessage
          || `Avance ${progress}%`;

        return <OperationalProgressCell
          percent={progress}
          current={row.progress?.progressCurrent}
          total={row.progress?.progressTotal}
          status={launch?.progressStatus ?? row.progress?.status ?? row.status}
          message={message}
          countLabel={presentation.countLabel}
          phaseLabel={presentation.phaseLabel}
          className="mx-auto w-full max-w-[160px]"
        />;
      },
    },
    {
      field: 'totalItems',
      headerName: 'Accesos',
      description: 'Total de Roles y Permisos Técnicos registrados en las Personas evaluadas. Las incidencias de cobertura se informan si existen.',
      ...ordering('totalItems', 'Accesos'),
      ...COMPACT_COLUMN_SPACING,
      minWidth: 122,
      width: 122,
      renderCell: (params) => {
        if (params.row.isOptimistic) {
          return <span className="text-xs text-secondary-color">Preparando ejecución…</span>;
        }
        const total = params.row.accessCount;
        const incidents = params.row.incidentCount;
        const hasIncidents = incidents > 0;
        const pendingLabel = pendingMetricLabel(params.row.status, 'Procesando accesos…');

        if (total <= 0 && pendingLabel) {
          return <span className="text-xs text-secondary-color">{pendingLabel}</span>;
        }

        return (
          <CellTextStack
            primary={
              <span
                className="text-sm font-medium text-primary-color"
                title={`${total.toLocaleString('es-AR')} Roles y Permisos Técnicos registrados, incluidos los no evaluables.`}
              >
                {`${total.toLocaleString('es-AR')} ${total === 1 ? 'acceso' : 'accesos'}`}
              </span>
            }
            secondary={
              hasIncidents ? (
                <Button
                  type="button"
                  variant="ghost"
                  className="h-auto p-0 inline-flex items-center gap-1 text-xs font-medium text-rose-600 hover:text-rose-700 hover:underline "
                  disabled={!onOpenIncidents}
                  title="Causas únicas de Cuenta, descubrimiento y cobertura que impidieron evaluar. Clic para ver incidencias."
                  onClick={(event) => {
                    event.stopPropagation();
                    onOpenIncidents?.(params.row);
                  }}
                >
                  <AlertTriangle className="size-3 shrink-0 text-rose-600 " />
                  <span>{`${incidents.toLocaleString('es-AR')} ${incidents === 1 ? 'incidencia' : 'incidencias'}`}</span>
                </Button>
              ) : undefined
            }
            primaryClassName="leading-5"
            secondaryClassName="leading-4"
          />
        );
      },
    },
    {
      field: 'compliantCount',
      headerName: 'Conformidad',
      ...COMPACT_COLUMN_SPACING,
      flex: 1,
      minWidth: 196,
      ...ordering('compliantCount', 'Conformidad'),
      renderCell: (params) => {
        if (params.row.isOptimistic) {
          return <span className="text-xs text-secondary-color">Preparando ejecución…</span>;
        }
        const compliant = params.row.compliantAccessCount;
        const total = params.row.accessCount;
        const pendingLabel = pendingMetricLabel(params.row.status, 'Evaluando conformidad…');
        if (pendingLabel && compliant <= 0) {
          return (
            <Pill size="sm" variant="slate" showIcon glowColor={params.row.status === 'Paused' ? 'amber' : 'blue'} className="max-w-none shrink-0">
              {pendingLabel}
            </Pill>
          );
        }
        if (total <= 0) {
          return (
            <Pill
              size="sm"
              variant="slate"
              showIcon
              glowColor="slate"
              className="max-w-none shrink-0"
              title="No hay accesos registrados para calcular la proporción de accesos conformes."
            >
              Sin accesos registrados
            </Pill>
          );
        }
        if (compliant <= 0) {
          return (
            <Pill
              size="sm"
              variant="slate"
              showIcon
              glowColor="rose"
              className="max-w-none shrink-0"
              title={`0% de conformidad: ningún acceso conforme entre ${total.toLocaleString('es-AR')} accesos registrados, incluidos los no evaluables.`}
            >
              Sin accesos conformes
            </Pill>
          );
        }
        const percentage = Math.round((compliant / total) * 1000) / 10;
        const compactReading = `${percentage.toLocaleString('es-AR', { maximumFractionDigits: 1 })}% · ${compliant.toLocaleString('es-AR')}/${total.toLocaleString('es-AR')}`;
        return (
          <Pill
            size="sm"
            variant="slate"
            showIcon
            glowColor="emerald"
            className="max-w-none shrink-0"
            title={`${percentage.toLocaleString('es-AR', { maximumFractionDigits: 1 })}% de conformidad: ${compliant.toLocaleString('es-AR')} de ${total.toLocaleString('es-AR')} accesos registrados, incluidos los no evaluables. No acredita la conformidad completa de las Personas.`}
          >
            {compactReading}
          </Pill>
        );
      },
    },
    {
      field: 'deviationCount',
      headerName: 'Desvíos',
      ...ordering('deviationCount', 'Desvíos'),
      ...COMPACT_COLUMN_SPACING,
      minWidth: 157,
      width: 157,
      renderCell: (params) => {
        if (params.row.isOptimistic) {
          return <span className="text-xs text-secondary-color">Preparando ejecución…</span>;
        }
        const deviations = (params.value as number) ?? 0;
        const hasDeviations = deviations > 0;
        const pendingLabel = pendingMetricLabel(params.row.status, 'Evaluando desvíos…');
        if (!hasDeviations && pendingLabel) {
          return (
            <Pill size="sm" variant="slate" showIcon glowColor={params.row.status === 'Paused' ? 'amber' : 'blue'} className="max-w-none shrink-0">
              {pendingLabel}
            </Pill>
          );
        }
        return (
          <Pill
            size="sm"
            variant="slate"
            showIcon
            glowColor={hasDeviations ? 'rose' : 'slate'}
            className={hasDeviations ? 'font-semibold text-rose-700 ' : ''}
            title={
              hasDeviations
                ? `${deviations.toLocaleString('es-AR')} ${deviations === 1 ? 'desvío detectado' : 'desvíos detectados'} de accesos y Cuentas. Excluye incidencias que impiden evaluar.`
                : 'Sin desvíos detectados'
            }
          >
            {hasDeviations
              ? `${deviations.toLocaleString('es-AR')} ${deviations === 1 ? 'desvío' : 'desvíos'}`
              : 'Sin desvíos'}
          </Pill>
        );
      },
    },
    {
      ...createGovernanceTasksColumn<CampaignRunRow>({ getOperations: row => visibleEntityOperations(row) }),
      minWidth: 180,
      width: 180,
    },
    {
      field: 'status',
      headerName: 'Estado',
      ...ordering('status', 'Estado'),
      ...COMPACT_COLUMN_SPACING,
      flex: 0,
      minWidth: 198,
      width: 198,
      responsive: { groupId: 'lifecycle', priority: 1 },
      renderCell: (params) => {
        const status = params.value as CertificationRunStatus;
        const statusPill = (
          <div className="flex min-w-0 flex-wrap items-center gap-1.5">
            <Pill size="sm" variant="slate" showIcon glowColor={statusPillVariant(status)} className="max-w-none shrink-0">
              {statusLabel(status)}
            </Pill>
          </div>
        );
        const verificationIsSeparate = params.isFieldVisible?.('verifiedAt') ?? true;
        if (verificationIsSeparate || !params.row.verifiedAt) return statusPill;

        return (
          <CellTextStack
            primary={statusPill}
            secondary={
              <DateCell
                value={params.row.verifiedAt}
                mode="inline"
                timeZoneIanaId={timeZoneIanaId}
                className="!text-xs text-secondary-color"
              />
            }
          />
        );
      },
    },
    {
      field: 'actions',
      headerName: '',
      sortable: false,
      filterable: false,
      disableColumnMenu: true,
      minWidth: 52,
      width: 52,
      align: 'right',
      headerAlign: 'right',
      renderCell: (params) => {
        const run = params.row;
        if (run.isOptimistic) {
          return null;
        }
        const executionLaunchActive = Object.values(executionLaunches ?? {}).some(
          (launch) => String(launch.campaignId) === String(run.campaignId)
        );
        const executionBlocked = run.campaignDeleted || run.status === 'Queued' || run.status === 'Running'
          || run.status === 'Paused' || executionLaunchActive;
        return (
          <div
            className="flex w-full items-center justify-center"
            onClick={(e) => e.stopPropagation()}
          >
            <TableButtonDropdown
              buttons={[
                <ViewDetailButton key="detail" label="Abrir ejecución" onClick={() => onOpenRun(run)} />,
                ...(onExecuteCampaign ? [<DropdownListItem
                  key="execute"
                  icon={<Play className="w-4 h-4 text-inherit" />}
                  label="Ejecutar ahora"
                  isDisabled={executionBlocked || Boolean(executePolicyUnavailableReason)}
                  disabledReason={executePolicyUnavailableReason}
                  onClick={() => onExecuteCampaign?.(run)}
                />] : []),
                ...(onOpenDeviations ? [<DropdownListItem
                  key="deviations"
                  icon={<AlertTriangle className="w-4 h-4 text-inherit" />}
                  label="Ir a desvíos"
                  onClick={() => onOpenDeviations?.(run)}
                />] : []),
              ]}
            />
          </div>
        );
      },
    },
  ];
}
