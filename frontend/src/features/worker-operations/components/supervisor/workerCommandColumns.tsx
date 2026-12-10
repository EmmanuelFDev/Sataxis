import type { GridColDef } from '@mui/x-data-grid';
import { COMPACT_DATE_COLUMN_PROPS, TableDateCell } from '@/shared/ui/DateCell/DateCell';
import { Pill } from '@/shared/ui/Pill/Pill';
import { SortableColumnButton, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { ExpandableResultCell } from '@/shared/ui/ExpandableResultCell/ExpandableResultCell';
import type { WorkerControlCommandDto } from '../../api/workerOperations.dto';
import {
  translateCommandType,
  translateStatus,
} from '../../domain/workerOperationPresentation';

type WorkerCommandRow = WorkerControlCommandDto & { id: string };

export interface WorkerCommandColumnsOptions {
  sort?: ColumnSort | null;
  onSort?: (field: string) => void;
  onViewMore?: (command: WorkerCommandRow) => void;
}

export function getWorkerCommandColumns({
  sort,
  onSort,
}: WorkerCommandColumnsOptions = {}): GridColDef<WorkerCommandRow>[] {
  const ordering = (field: string, label: string): Partial<GridColDef<WorkerCommandRow>> => {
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
      field: 'commandType',
      ...ordering('CommandType', 'Comando'),
      minWidth: 130,
      flex: 1,
      renderCell: ({ row }: { row: WorkerCommandRow }) => (
        <span className="font-semibold text-primary-color text-xs">
          {translateCommandType(row.commandType)}
        </span>
      ),
    },

    {
      field: 'targetWorkerName',
      ...ordering('TargetWorkerName', 'Servicio / Worker'),
      minWidth: 120,
      flex: 0.9,
      renderCell: ({ row }: { row: WorkerCommandRow }) => (
        <span className="text-secondary-color text-xs">
          {row.targetWorkerName || 'Todos los workers'}
        </span>
      ),
    },
    {
      field: 'requestedAt',
      ...ordering('RequestedAt', 'Solicitado'),
      ...COMPACT_DATE_COLUMN_PROPS,
      renderCell: ({ row }: { row: WorkerCommandRow }) => <TableDateCell value={row.requestedAt} />,
    },
    {
      field: 'acknowledgedAt',
      ...ordering('AcknowledgedAt', 'Recibido'),
      ...COMPACT_DATE_COLUMN_PROPS,
      renderCell: ({ row }: { row: WorkerCommandRow }) => <TableDateCell value={row.acknowledgedAt} fallback="-" />,
    },
    {
      field: 'completedAt',
      ...ordering('CompletedAt', 'Completado'),
      ...COMPACT_DATE_COLUMN_PROPS,
      renderCell: ({ row }: { row: WorkerCommandRow }) => <TableDateCell value={row.completedAt} fallback="-" />,
    },
    {
      field: 'resultMessage',
      headerName: 'Resultado',
      minWidth: 140,
      flex: 1.3,
      renderCell: ({ row }: { row: WorkerCommandRow }) => {
        const text = row.errorMessage || row.resultMessage || row.reason;
        if (!text) return '—';
        return (
          <div className="flex w-full flex-col py-2 text-xs font-normal leading-5 text-secondary-color">
            <ExpandableResultCell lines={[text]} />
          </div>
        );
      },
    },
    {
      field: 'status',
      ...ordering('Status', 'Estado'),
      minWidth: 100,
      flex: 0.7,
      renderCell: ({ row }: { row: WorkerCommandRow }) => {
        const isCompleted = row.status === 'Completed' || row.status === 'Acknowledged';
        const isFailed = row.status === 'Failed';
        return (
          <Pill
            variant={'slate'}
            glowColor={isCompleted ? 'emerald' : isFailed ? 'rose' : 'slate'}
            className="text-[10px] font-semibold"
          >
            {translateStatus(row.status)}
          </Pill>
        );
      },
    },
  ];
}
