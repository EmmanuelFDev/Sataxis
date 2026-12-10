import type { GridColDef } from '@mui/x-data-grid';
import type { DataTableColDef } from '@/shared/ui/DataTable';
import { createGovernanceTasksColumn } from '@/shared/ui/GovernedOperationStatusPill';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { Pill } from '@/shared/ui/Pill/Pill';
import { SortableColumnButton, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { OperationalDateCell } from '@/shared/ui/OperationalDateCell/OperationalDateCell';
import { COMPACT_DATE_COLUMN_PROPS } from '@/shared/ui/DateCell/DateCell';
import { OperationalProgressCell } from '@/shared/ui/OperationalProgressCell/OperationalProgressCell';
import type {
  AccessRemediationActionKind,
  AccessRemediationTask,
} from '../../domain/accessRemediationTask.types';
import {
  getRemediationStatusPresentation,
  getRemediationResultLines,
  resolveRemediationOperationalStatus,
} from '../../domain/accessRemediationTask.presentation';
import { AccessRemediationTaskActionsMenu } from './AccessRemediationTaskActionsMenu';
import { ExpandableResultCell } from '../controls/ExpandableResultCell';

export interface AccessRemediationTaskColumnsOptions {
  sort?: ColumnSort | null;
  onSort?: (field: string) => void;
  onOpenDetail: (task: AccessRemediationTask) => void;
  onAction?: (action: AccessRemediationActionKind, task: AccessRemediationTask) => void;
}

const compactColumnSpacing: Pick<
  GridColDef<AccessRemediationTask>,
  'cellClassName' | 'headerClassName'
> = {
  cellClassName: '!px-2',
  headerClassName: '!px-2',
};

const COMPACT_DATE_WIDTH = 102;

export function getAccessRemediationTaskColumns({
  sort,
  onSort,
  onOpenDetail,
  onAction,
}: AccessRemediationTaskColumnsOptions): DataTableColDef<AccessRemediationTask>[] {
  const ordering = (field: string, label: string): Partial<GridColDef<AccessRemediationTask>> => {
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
      field: 'remediationType',
      ...ordering('remediationType', 'Tipo de operación'),
      ...compactColumnSpacing,
      minWidth: 190,
      flex: 1,
      renderCell: ({ row }: { row: AccessRemediationTask }) => {
        const actionTitle = row.operationLabel;
        const taskNum = row.taskNumber || String(row.id).slice(0, 8);
        return (
          <CellTextStack
            primary={actionTitle}
            primaryClassName="py-0.5 text-sm font-bold leading-snug text-primary-color !overflow-visible !whitespace-normal !text-clip break-words"
            secondary={
              <div className="flex min-w-0 items-center whitespace-nowrap text-xs text-secondary-color">
                <span
                  className="max-w-[200px] truncate font-semibold text-primary-color select-text"
                  title={`Tarea #${row.taskNumber}`}
                >
                  #{taskNum}
                </span>
              </div>
            }
            secondaryClassName="text-xs font-normal text-secondary-color"
          />
        );
      },
    },
    // 2. Persona y cuenta
    {
      field: 'person',
      ...ordering('person', 'Identidad y cuenta'),
      ...compactColumnSpacing,
      minWidth: 140,
      flex: 0.85,
      renderCell: ({ row }: { row: AccessRemediationTask }) => (
        <CellTextStack
          primary={row.person || 'Sin identidad'}
          primaryClassName="text-sm font-medium text-primary-color"
          secondary={row.account || 'Sin cuenta'}
          secondaryClassName="text-xs font-normal text-secondary-color"
        />
      ),
    },
    // 3. Aplicación y acceso
    {
      field: 'application',
      ...ordering('application', 'Aplicación y acceso'),
      ...compactColumnSpacing,
      minWidth: 145,
      flex: 0.85,
      renderCell: ({ row }: { row: AccessRemediationTask }) => (
        <CellTextStack
          primary={row.application || 'Sin aplicación'}
          primaryClassName="text-sm font-medium text-primary-color"
          secondary={row.role || row.technicalPermission || 'Acceso general'}
          secondaryClassName="text-xs font-normal text-secondary-color"
        />
      ),
    },
    // 4. Progreso
    {
      field: 'executionProgressPercent',
      ...ordering('executionProgressPercent', 'Progreso'),
      ...compactColumnSpacing,
      minWidth: 110,
      flex: 0.7,
      renderCell: ({ row }: { row: AccessRemediationTask }) => (
        <OperationalProgressCell
          percent={row.executionProgressPercent}
          status={row.status}
        />
      ),
    },
    // 5. Creada
    {
      field: 'createdAt',
      ...ordering('createdAt', 'Creada'),
      ...compactColumnSpacing,
      ...COMPACT_DATE_COLUMN_PROPS,
      width: COMPACT_DATE_WIDTH,
      minWidth: COMPACT_DATE_WIDTH,
      renderCell: ({ row }: { row: AccessRemediationTask }) => (
        <OperationalDateCell value={row.createdAt} mode="stack" />
      ),
    },
    // 6. Vencimiento
    {
      field: 'dueDate',
      ...ordering('dueDate', 'Vencimiento'),
      ...compactColumnSpacing,
      ...COMPACT_DATE_COLUMN_PROPS,
      width: COMPACT_DATE_WIDTH,
      minWidth: COMPACT_DATE_WIDTH,
      renderCell: ({ row }: { row: AccessRemediationTask }) => (
        <OperationalDateCell value={row.dueDate} mode="stack" />
      ),
    },
    // 7. Ejecutada
    {
      field: 'executedAt',
      ...ordering('executedAt', 'Ejecutada'),
      ...compactColumnSpacing,
      ...COMPACT_DATE_COLUMN_PROPS,
      width: COMPACT_DATE_WIDTH,
      minWidth: COMPACT_DATE_WIDTH,
      renderCell: ({ row }: { row: AccessRemediationTask }) => (
        <OperationalDateCell value={row.executedAt} mode="stack" />
      ),
    },
    // 8. Verificada
    {
      field: 'verifiedAt',
      ...ordering('verifiedAt', 'Verificada'),
      ...compactColumnSpacing,
      ...COMPACT_DATE_COLUMN_PROPS,
      width: COMPACT_DATE_WIDTH,
      minWidth: COMPACT_DATE_WIDTH,
      renderCell: ({ row }: { row: AccessRemediationTask }) => (
        <OperationalDateCell value={row.verifiedAt} mode="stack" />
      ),
    },
    // 9. Resultado
    {
      field: 'resultSummary',
      headerName: 'Resultado',
      ...compactColumnSpacing,
      width: 180,
      minWidth: 180,
      flex: 0,
      sortable: false,
      cellClassName: '!px-2 !items-start',
      renderCell: ({ row }: { row: AccessRemediationTask }) => {
        const lines = getRemediationResultLines(row);
        return <ExpandableResultCell lines={lines} />;
      },
    },
    // 10. Tareas pendientes
    createGovernanceTasksColumn<AccessRemediationTask>({
      getOperations: row => row.pendingOperations,
      columnWidth: 180,
    }),
    // 11. Estado
    {
      field: 'status',
      ...ordering('status', 'Estado'),
      ...compactColumnSpacing,
      width: 190,
      flex: 0,
      minWidth: 190,
      renderCell: ({ row }: { row: AccessRemediationTask }) => {
        const meta = getRemediationStatusPresentation(resolveRemediationOperationalStatus(row));
        return (
          <Pill
            size="xs"
            variant="slate"
            showIcon
            glowColor={meta.variant}
            className="w-fit max-w-none shrink-0 font-semibold"
          >
            {meta.label}
          </Pill>
        );
      },
    },
    // 12. Menú de acciones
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
      renderCell: ({ row }: { row: AccessRemediationTask }) => (
        <div className="flex w-full justify-center">
          <AccessRemediationTaskActionsMenu
            task={row}
            onOpenDetail={onOpenDetail}
            onAction={onAction}
          />
        </div>
      ),
    },
  ];
}
