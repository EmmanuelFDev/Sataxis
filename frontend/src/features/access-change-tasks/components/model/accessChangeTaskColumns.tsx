import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import type { DataTableColDef } from '@/shared/ui/DataTable';
import { SortableColumnButton, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { COMPACT_DATE_COLUMN_PROPS } from '@/shared/ui/DateCell/DateCell';
import { createGovernanceTasksColumn } from '@/shared/ui/GovernedOperationStatusPill';
import { OperationalDateCell } from '@/shared/ui/OperationalDateCell/OperationalDateCell';
import { OperationalProgressCell } from '@/shared/ui/OperationalProgressCell/OperationalProgressCell';
import { OperationalPublicId } from '@/shared/ui/OperationalPublicId/OperationalPublicId';
import type { GridColDef } from '@mui/x-data-grid';
import {
  getAccessChangeTaskEffectiveProgress,
  getModelChangeResultLines,
  getModelChangeStatusPresentation,
} from '../../domain/accessChangeTask.presentation';
import type { AccessChangeTask } from '../../domain/accessChangeTask.types';
import { ExpandableResultCell } from '../controls/ExpandableResultCell';
import { AccessChangeTaskActionsMenu } from './AccessChangeTaskActionsMenu';

export interface AccessChangeTaskColumnsOptions {
  sort?: ColumnSort | null;
  onSort?: (field: string) => void;
  currentSysUserCanApprove?: boolean;
  onOpenDetail: (task: AccessChangeTask) => void;
  onApprove?: (task: AccessChangeTask) => void;
  onReject?: (task: AccessChangeTask) => void;
  onSchedule?: (task: AccessChangeTask) => void;
  onApplyNow?: (task: AccessChangeTask) => void;
  onRevert?: (task: AccessChangeTask) => void;
  onRetryDispatch?: (task: AccessChangeTask) => void;
  onExtendExpiration?: (task: AccessChangeTask) => void;
  onAcknowledgeExpiration?: (task: AccessChangeTask) => void;
}

const compactColumnSpacing: Pick<
  GridColDef<AccessChangeTask>,
  'cellClassName' | 'headerClassName'
> = {
  cellClassName: '!px-2',
  headerClassName: '!px-2',
};

const COMPACT_DATE_WIDTH = 100;

export function getAccessChangeTaskColumns({
  sort,
  onSort,
  currentSysUserCanApprove = false,
  onOpenDetail,
  onApprove,
  onReject,
  onSchedule,
  onApplyNow,
  onRevert,
  onRetryDispatch,
  onExtendExpiration,
  onAcknowledgeExpiration,
}: AccessChangeTaskColumnsOptions): DataTableColDef<AccessChangeTask>[] {
  const ordering = (field: string, label: string): Partial<GridColDef<AccessChangeTask>> => {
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
    // 1. Tipo de operación
    {
      field: 'displayTitle',
      ...ordering('identity', 'Tipo de operación'),
      ...compactColumnSpacing,
      minWidth: 200,
      flex: 1.25,
      renderCell: ({ row }: { row: AccessChangeTask }) => (
        <CellTextStack
          primary={row.displayTitle}
          primaryClassName="py-1 text-sm font-bold leading-4 text-primary-color !overflow-visible !whitespace-normal !text-clip break-words"
          secondary={<OperationalPublicId id={row.id} label="ID público" />}
          secondaryClassName="text-xs font-normal text-secondary-color !overflow-visible !whitespace-normal !text-clip"
        />
      ),
    },
    // 2. Acción
    {
      field: 'operationType',
      ...ordering('operationType', 'Acción'),
      ...compactColumnSpacing,
      minWidth: 130,
      flex: 0.85,
      renderCell: ({ row }: { row: AccessChangeTask }) => (
        <CellTextStack
          primary={row.operationTranslated}
          primaryClassName="text-sm font-medium text-primary-color"
          secondary={row.displayEntity || 'Modelo de acceso'}
          secondaryClassName="text-xs font-normal text-secondary-color"
        />
      ),
    },
    // 3. Alcance
    {
      field: 'scope',
      headerName: 'Alcance',
      ...compactColumnSpacing,
      minWidth: 120,
      flex: 0.75,
      sortable: false,
      renderCell: ({ row }: { row: AccessChangeTask }) => (
        <CellTextStack
          primary={row.scope.primary}
          primaryClassName="text-sm font-semibold text-primary-color"
        />
      ),
    },
    // 4. Progreso
    {
      field: 'progressPercent',
      ...ordering('progressPercent', 'Progreso'),
      ...compactColumnSpacing,
      minWidth: 112,
      flex: 0.72,
      renderCell: ({ row }: { row: AccessChangeTask }) => {
        const effectiveProgress = getAccessChangeTaskEffectiveProgress(row);
        return (
          <OperationalProgressCell
            percent={effectiveProgress.percent}
            current={effectiveProgress.current}
            total={effectiveProgress.total}
            status={effectiveProgress.visualStatus}
          />
        );
      },
    },
    // 5. Solicitada
    {
      field: 'createdAt',
      ...ordering('createdAt', 'Solicitada'),
      ...compactColumnSpacing,
      ...COMPACT_DATE_COLUMN_PROPS,
      width: COMPACT_DATE_WIDTH,
      minWidth: COMPACT_DATE_WIDTH,
      renderCell: ({ row }: { row: AccessChangeTask }) => (
        <OperationalDateCell value={row.createdAt} mode="stack" />
      ),
    },
    // 6. Inicio
    {
      field: 'startedAt',
      ...ordering('startedAt', 'Inicio'),
      ...compactColumnSpacing,
      ...COMPACT_DATE_COLUMN_PROPS,
      width: COMPACT_DATE_WIDTH,
      minWidth: COMPACT_DATE_WIDTH,
      renderCell: ({ row }: { row: AccessChangeTask }) => (
        <OperationalDateCell value={row.startedAt} mode="stack" />
      ),
    },
    // 7. Fin
    {
      field: 'finishedAt',
      ...ordering('finishedAt', 'Fin'),
      ...compactColumnSpacing,
      ...COMPACT_DATE_COLUMN_PROPS,
      width: COMPACT_DATE_WIDTH,
      minWidth: COMPACT_DATE_WIDTH,
      renderCell: ({ row }: { row: AccessChangeTask }) => (
        <OperationalDateCell value={row.finishedAt} mode="stack" />
      ),
    },
    // 8. Resultado
    {
      field: 'result',
      headerName: 'Resultado',
      ...compactColumnSpacing,
      width: 180,
      minWidth: 180,
      flex: 0,
      sortable: false,
      cellClassName: '!px-2 !items-start',
      renderCell: ({ row }: { row: AccessChangeTask }) => {
        const lines = getModelChangeResultLines(row);
        return <ExpandableResultCell lines={lines} />;
      },
    },
    // 9. Tareas pendientes
    createGovernanceTasksColumn<AccessChangeTask>({
      getOperations: row => row.pendingOperations,
      columnWidth: 180,
    }),
    // 10. Estado
    {
      field: 'status',
      ...ordering('status', 'Estado'),
      ...compactColumnSpacing,
      width: 190,
      minWidth: 190,
      flex: 0,
      renderCell: ({ row }: { row: AccessChangeTask }) => {
        const statusMeta = getModelChangeStatusPresentation(row);
        return (
          /*   <Pill
              size="xs"
              variant="slate"
              showIcon
              title={statusMeta.label}
              glowColor={statusMeta.variant}
              className=" truncate"
            >
              {statusMeta.baseLabel ?? statusMeta.label}
            </Pill> */
          <CellTextStack
            primary={statusMeta.baseLabel ?? statusMeta.label}
            primaryClassName="text-sm font-semibold text-primary-color"
            secondary={
              <span title={statusMeta.label} className="text-xs text-secondary-color">
                {row.scope.secondary}
              </span>
            }
          />
        );
      },
    },
    // 11. Acciones
    {
      field: 'actions',
      headerName: '',
      width: 100,
      minWidth: 100,
      sortable: false,
      filterable: false,
      disableColumnMenu: true,
      align: 'center',
      headerAlign: 'center',
      renderCell: ({ row }: { row: AccessChangeTask }) => (
        <div className="flex w-full justify-center">
          <AccessChangeTaskActionsMenu
            task={row}
            currentSysUserCanApprove={currentSysUserCanApprove}
            onOpenDetail={onOpenDetail}
            onApprove={onApprove}
            onReject={onReject}
            onSchedule={onSchedule}
            onApplyNow={onApplyNow}
            onRevert={onRevert}
            onRetryDispatch={onRetryDispatch}
            onExtendExpiration={onExtendExpiration}
            onAcknowledgeExpiration={onAcknowledgeExpiration}
          />
        </div>
      ),
    },
  ];
}
