import type { GridColDef } from '@mui/x-data-grid';
import { SortableColumnButton, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { CopyButton } from '@/shared/ui/Buttons/CopyButton';
import { COMPACT_DATE_COLUMN_PROPS, TableDateCell } from '@/shared/ui/DateCell/DateCell';
import { ExpandableResultCell } from '@/shared/ui/ExpandableResultCell/ExpandableResultCell';
import { Pill } from '@/shared/ui/Pill/Pill';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import {
  translateLogLevel,
  translateQueueName,
} from '@/features/worker-operations/domain/workerOperationPresentation';
import { getWorkerStatusMeta } from '@/features/worker-operations/domain/workerOperationStatus';
import type { WorkerLogRow } from '../domain/workerLog.types';
import {
  functionalMessage,
} from '../domain/workerLogPresentation';
import { WorkerLogActionsMenu } from './WorkerLogActionsMenu';

export interface WorkerLogColumnsOptions {
  sort?: ColumnSort | null;
  onSort?: (field: string) => void;
  onOpenDetail: (log: WorkerLogRow) => void;
}

export function getWorkerLogColumns({
  sort,
  onSort,
  onOpenDetail,
}: WorkerLogColumnsOptions): GridColDef<WorkerLogRow>[] {
  const ordering = (field: string, label: string): Partial<GridColDef<WorkerLogRow>> => ({
    sortable: false,
    renderHeader: () => (
      <SortableColumnButton label={label} field={field} sort={sort} onSort={onSort} />
    ),
  });

  return [
    {
      field: 'timestamp',
      ...ordering('timestamp', 'Fecha'),
      ...COMPACT_DATE_COLUMN_PROPS,
      renderCell: ({ row }) => <TableDateCell value={row.timestamp} />,
    },
    {
      field: 'level',
      ...ordering('level', 'Tipo de registro'),
      minWidth: 110,
      flex: 0.65,
      renderCell: ({ row }) => (
        <Pill
          size="xs"
          variant="slate"
          showIcon
          className="w-fit font-semibold"
        >
          {translateLogLevel(row.level)}
        </Pill>
      ),
    },
    {
      field: 'queueName',
      ...ordering('queueName', 'Cola de trabajo'),
      minWidth: 135,
      flex: 1,
      renderCell: ({ row }) => {
        const publicId = row.executionQueueItemId ? String(row.executionQueueItemId) : '';
        const shortPublicId = publicId.split('-')[0] || publicId;
        return (
          <CellTextStack
            primary={row.queueName ? translateQueueName(row.queueName) : 'Evento general'}
            secondary={publicId ? (
              <div className="flex min-w-0 items-center gap-1.5 whitespace-nowrap">
                <span className="font-mono text-[10px] font-normal text-secondary-color" title={`ID público: ${publicId}`}>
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
            ) : 'Sin trabajo asociado'}
          />
        );
      },
    },
    {
      field: 'message',
      ...ordering('message', 'Mensaje'),
      minWidth: 220,
      flex: 4.2,
      renderCell: ({ row }) => (
        <ExpandableResultCell
          lines={[functionalMessage(row.message)]}
        />
      ),
    },
    {
      field: 'status',
      ...ordering('status', 'Estado'),
      minWidth: 108,
      flex: 0,
      renderCell: ({ row }) => {
        if (!row.status) return <span className="text-secondary-color">-</span>;
        const status = getWorkerStatusMeta(row.status);
        return (
          <Pill
            size="xs"
            variant="slate"
            showIcon
            glowColor={status.glowColor}
            className="w-fit font-semibold"
          >
            {status.label}
          </Pill>
        );
      },
    },
    {
      field: 'actions',
      headerName: '',
      width: 72,
      minWidth: 72,
      sortable: false,
      filterable: false,
      disableColumnMenu: true,
      resizable: false,
      align: 'right',
      headerAlign: 'right',
      renderCell: ({ row }) => (
        <WorkerLogActionsMenu log={row} onOpenDetail={onOpenDetail} />
      ),
    },
  ];
}
