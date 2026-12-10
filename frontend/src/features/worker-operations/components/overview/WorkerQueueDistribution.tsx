import React, { useMemo } from 'react';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import type { GridColDef } from '@mui/x-data-grid';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import type { WorkerQueueMetrics } from '../../domain/workerOperation.types';
import { aggregateQueueDistribution } from '../../domain/workerOperationMetrics';
import { translateQueueName } from '../../domain/workerOperationPresentation';

export interface WorkerQueueDistributionProps {
  metrics: WorkerQueueMetrics | null;
  isLoading?: boolean;
  className?: string;
}

interface QueueRow {
  id: string;
  name: string;
  label: string;
  count: number;
}

export const WorkerQueueDistribution: React.FC<WorkerQueueDistributionProps> = ({
  metrics,
  isLoading = false,
  className = '',
}) => {
  const rows = useMemo<QueueRow[]>(() => {
    const dist = aggregateQueueDistribution(metrics?.byQueue ?? []);
    return dist.map((d) => ({
      id: d.id,
      name: d.queueName,
      label: d.queueTranslated || translateQueueName(d.queueName),
      count: d.count,
    }));
  }, [metrics?.byQueue]);

  const columns = useMemo<GridColDef<QueueRow>[]>(() => {
    return [
      {
        field: 'label',
        headerName: 'Cola de trabajo',
        flex: 1.5,
        minWidth: 200,
        renderCell: (params: { row: QueueRow }) => (
          <CellTextStack
            primary={params.row.label}
            secondary={params.row.name !== params.row.label ? params.row.name : undefined}
          />
        ),
      },
      {
        field: 'count',
        headerName: 'Total en cola',
        flex: 1,
        minWidth: 120,
        renderCell: (params: { row: QueueRow }) => (
          <span className="font-semibold text-primary-color text-xs">
            {params.row.count.toLocaleString('es-AR')}
          </span>
        ),
      },
    ];
  }, []);

  return (
    <div className={`flex flex-col flex-1 h-full min-h-0 space-y-3 ${className}`}>
      <h4 className="shrink-0 text-xs font-semibold uppercase tracking-wider text-secondary-color">
        Distribución por cola
      </h4>
      <div className="flex-1 flex flex-col min-h-0 h-full">
        <SplitLayout<QueueRow>
          rows={rows}
          columns={columns}
          getRowId={(row) => row.id}
          getItemTitle={(row) => row.label}
          total={rows.length}
          page={1}
          pageSize={Math.max(10, rows.length)}
          layoutMode="drawer"
          loading={isLoading}
          paginationMode="normal"
          showListHeader={false}
          entitySingular="cola"
          entityPlural="colas"
        />
      </div>
    </div>
  );
};
