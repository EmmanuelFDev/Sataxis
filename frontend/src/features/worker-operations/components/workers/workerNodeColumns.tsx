import type { GridColDef } from '@mui/x-data-grid';
import { Pill } from '@/shared/ui/Pill/Pill';
import type { WorkerNode } from '../../domain/workerOperation.types';
import { translateStatus } from '../../domain/workerOperationPresentation';
import { WorkerOperationDateCell } from '../WorkerOperationDateCell';
import { COMPACT_DATE_COLUMN_PROPS } from '@/shared/ui/DateCell/DateCell';

export function getWorkerNodeColumns(): GridColDef<WorkerNode & { id: string }>[] {
  return [
    {
      field: 'workerName',
      headerName: 'Worker',
      minWidth: 200,
      flex: 1.5,
      renderCell: ({ row }: { row: WorkerNode }) => (
        <span className="text-primary-color text-sm font-mono truncate" title={row.workerName || ''}>
          {row.workerName || '—'}
        </span>
      ),
    },
    {
      field: 'machineName',
      headerName: 'Máquina / Host',
      minWidth: 150,
      flex: 1,
      renderCell: ({ row }: { row: WorkerNode }) => (
        <span className="text-secondary-color text-sm font-mono truncate" title={row.machineName || ''}>
          {row.machineName || '—'}
        </span>
      ),
    },

    {
      field: 'activeThreads',
      headerName: 'Hilos activos / máx',
      width: 170,
      minWidth: 170,
      flex: 0,
      renderCell: ({ row }: { row: WorkerNode }) => (
        <div className="flex items-center gap-2">
          <span className="font-semibold text-primary-color text-sm">
            {row.activeThreads} / {row.configuredThreads}
          </span>
          <div className="w-16 bg-muted/60 h-1.5 rounded-full overflow-hidden">
            <div
              className="bg-primary h-full rounded-full transition-all"
              style={{
                width: `${row.configuredThreads > 0
                  ? Math.min(100, (row.activeThreads / row.configuredThreads) * 100)
                  : 0
                  }%`,
              }}
            />
          </div>
        </div>
      ),
    },
    {
      field: 'startedAt',
      headerName: 'Inicio',
      ...COMPACT_DATE_COLUMN_PROPS,
      renderCell: ({ row }: { row: WorkerNode }) => (
        <WorkerOperationDateCell value={row.startedAt} fallback="-" />
      ),
    },
    {
      field: 'status',
      headerName: 'Estado',
      width: 120,
      minWidth: 120,
      flex: 0,
      align: 'right',
      headerAlign: 'right',
      renderCell: ({ row }: { row: WorkerNode }) => {
        const normalizedStatus = row.status?.trim() || '';
        const isAvailable = ['online', 'active', 'Idle', 'idle'].includes(normalizedStatus.toLowerCase());
        return (
          <div className="w-full flex justify-end">
            <Pill
              variant="slate"
              glowColor={isAvailable ? 'success' : undefined}
              className="text-sm font-semibold"
            >
              {translateStatus(normalizedStatus)}
            </Pill>
          </div>
        );
      },
    },
  ];
}
