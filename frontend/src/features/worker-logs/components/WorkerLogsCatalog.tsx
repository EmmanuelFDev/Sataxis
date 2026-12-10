import type { WorkerLogQueryParams } from '@/features/worker-operations/api/workerOperationsApi';
import { translateQueueName } from '@/features/worker-operations/domain/workerOperationPresentation';
import { useWorkerMetricsQuery } from '@/features/worker-operations/hooks/useWorkerMetricsQuery';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useModalSelection } from '@/shared/hooks/useModalSelection';
import { useTableQueryRefresh } from '@/shared/hooks/useTableQueryRefresh';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import { tableQueryLoading } from '@/shared/query/tableQueryLoading';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import {
  DataTableGroupingControl,
  type DataTableRowGrouping,
} from '@/shared/ui/DataTable';
import {
  nextColumnSort,
  type ColumnSort,
} from '@/shared/ui/DataTable/SortableHeader';
import PillGroup from '@/shared/ui/FilterBar/PillGroup';
import { TableFilters, type TableFilterDefinition } from '@/shared/ui/TableFilters';
import { DetailPanel } from '@/shared/ui/SplitLayout/DetailPanel';
import {
  SplitLayout,
  type SplitLayoutManager,
} from '@/shared/ui/SplitLayout/SplitLayout';
import { useModalManager } from '@/shared/ui/SplitLayout/useModalManager';
import { Layers3 } from 'lucide-react';
import { reportPeriodPresets } from '@/features/reports-catalog/reportPeriodPresets';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import type { WorkerLogRow } from '../domain/workerLog.types';
import {
  levelOptions,
  toWorkerLogRow,
} from '../domain/workerLogPresentation';
import { useWorkerLogDetailQuery } from '../hooks/useWorkerLogDetailQuery';
import { useWorkerLogRouteSelection } from '../hooks/useWorkerLogRouteSelection';
import { useWorkerLogsQuery } from '../hooks/useWorkerLogsQuery';
import { useWorkerLogsRealtime } from '../hooks/useWorkerLogsRealtime';
import { useWorkerLogsTimeline } from '../hooks/useWorkerLogsTimeline';
import { getWorkerLogColumns } from './workerLogColumns';
import { WorkerLogDetail } from './WorkerLogDetail';
import { WorkerLogsRealtimeTimelineChart } from './WorkerLogsRealtimeTimelineChart';
import {
  resolveWorkerLogLevel,
  resolveWorkerLogStatus,
  WORKER_LOG_GROUPING_OPTIONS,
  WORKER_LOG_LEVEL_GROUPS,
  WORKER_LOG_STATUS_GROUPS,
  type WorkerLogGroupingMode,
} from './workerLogGrouping';

function localDayBoundary(value: string, boundary: 'start' | 'end'): string {
  const [year, month, day] = value.split('-').map(Number);
  if (!year || !month || !day) return '';
  const date = boundary === 'start'
    ? new Date(year, month - 1, day, 0, 0, 0, 0)
    : new Date(year, month - 1, day, 23, 59, 59, 999);
  return date.toISOString();
}

export function WorkerLogsCatalog({ initialPageSize = 10 }: { initialPageSize?: number }) {
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(initialPageSize);
  const [sort, setSort] = useState<ColumnSort>({ field: 'timestamp', direction: 'desc' });
  const [groupingMode, setGroupingMode] = useState<WorkerLogGroupingMode>('none');
  const [search, setSearch] = useState('');
  const [level, setLevel] = useState('');
  const [queueName, setQueueName] = useState('');
  const [period, setPeriod] = useState({ from: '', to: '' });
  const modalManager = useModalManager<WorkerLogRow>();
  const { selectedId, selectLog, clearSelection } = useWorkerLogRouteSelection();
  const { notifyError } = useToastNotification();
  const notifiedLogsErrorRef = useRef<string | null>(null);

  const queryParams = useMemo<WorkerLogQueryParams>(() => ({
    page,
    pageSize,
    search: search.trim(),
    level,
    queueName,
    from: period.from ? localDayBoundary(period.from, 'start') : '',
    to: period.to ? localDayBoundary(period.to, 'end') : '',
    sortBy: sort.field,
    sortDir: sort.direction,
  }), [level, page, pageSize, period.from, period.to, queueName, search, sort]);
  const timelineFilterKey = useMemo(
    () => JSON.stringify({ search: search.trim(), level, queueName, period }),
    [level, period, queueName, search],
  );
  const { timeline, appendLogs: appendTimelineLogs } = useWorkerLogsTimeline(timelineFilterKey);
  const realtime = useWorkerLogsRealtime(queryParams, {
    onLogsReceived: appendTimelineLogs,
  });
  const logsQuery = useWorkerLogsQuery(queryParams, {
    refetchInterval: realtime.fallbackInterval,
  });
  const metricsQuery = useWorkerMetricsQuery({
    refetchInterval: realtime.realtimeConnected ? 120_000 : 30_000,
  });
  const { refresh, refreshing } = useTableQueryRefresh({
    queryKeys: [
      DOMAIN_QUERIES.executionQueue.keys.logs,
      DOMAIN_QUERIES.executionQueue.keys.metrics,
    ],
  });

  useEffect(() => {
    if (!logsQuery.isError) {
      notifiedLogsErrorRef.current = null;
      return;
    }

    const message = logsQuery.error instanceof Error
      ? logsQuery.error.message
      : 'No se pudieron cargar los logs de colas.';
    if (notifiedLogsErrorRef.current === message) return;

    notifiedLogsErrorRef.current = message;
    notifyError(
      logsQuery.error instanceof Error ? logsQuery.error : message,
      'No se pudieron cargar los logs de colas',
      6000,
      'worker-logs-error',
      { presentation: 'toast' },
    );
  }, [logsQuery.error, logsQuery.isError, notifyError]);

  const rows = useMemo(
    () => (logsQuery.data?.items ?? []).map(toWorkerLogRow),
    [logsQuery.data?.items],
  );
  const detailQuery = useWorkerLogDetailQuery(selectedId, rows);

  const selectionManager = useMemo(() => ({
    openViewById: async () => {
      if (!detailQuery.log) return false;
      return modalManager.openView(detailQuery.log);
    },
    openEditById: async () => {
      if (!detailQuery.log) return false;
      return modalManager.openView(detailQuery.log);
    },
    closeModal: () => modalManager.closeModal(),
  }), [detailQuery.log, modalManager]);

  useModalSelection({
    manager: selectionManager,
    id: selectedId,
    mode: selectedId ? 'view' : null,
    ready: !selectedId || Boolean(detailQuery.log),
    closeWhenUnselected: true,
    onRejected: () => {
      if (modalManager.selectedId === null) clearSelection();
    },
  });

  useEffect(() => {
    if (!selectedId || !detailQuery.error) return;
    void modalManager.closeModal(true);
    clearSelection();
  }, [clearSelection, detailQuery.error, modalManager, selectedId]);
  // const breadcrumbActions = useMemo(() => <WorkerLogsPageActions logs={rows} />, [rows]);
  const total = logsQuery.data?.total ?? 0;
  const queueNames = useMemo(() => Array.from(new Set(
    (metricsQuery.data?.byQueue ?? [])
      .map((entry) => entry.queueName)
      .filter(Boolean),
  )).sort((left, right) => translateQueueName(left).localeCompare(translateQueueName(right), 'es')), [metricsQuery.data?.byQueue]);

  const openDetail = useCallback((row: WorkerLogRow) => {
    selectLog(row.id);
  }, [selectLog]);
  const handleQueueFilterChange = useCallback((value: string) => {
    setQueueName(value === 'all' ? '' : value);
    setPage(1);
  }, []);
  const periodPresets = useMemo(() => reportPeriodPresets(), []);
  const tableFilters = useMemo<TableFilterDefinition[]>(() => [{
    kind: 'date-range',
    id: 'period',
    label: 'Período',
    value: period,
    presets: periodPresets,
    modalTitle: 'Período de logs',
    modalSubtitle: 'Seleccioná el rango de fechas de los eventos a consultar',
    onValueChange: value => {
      setPeriod(value);
      setPage(1);
    },
  }, {
    kind: 'single-select',
    id: 'queue',
    label: 'Cola',
    icon: <Layers3 />,
    value: queueName || 'all',
    emptyValue: 'all',
    options: [
      { value: 'all', label: 'Todas las colas' },
      ...queueNames.map(queue => ({ value: queue, label: translateQueueName(queue) })),
    ],
    onValueChange: handleQueueFilterChange,
  }], [handleQueueFilterChange, period, periodPresets, queueName, queueNames]);
  const columns = useMemo(() => getWorkerLogColumns({
    sort,
    onSort: (field) => {
      setSort((current) => nextColumnSort(current, field));
      setPage(1);
    },
    onOpenDetail: openDetail,
  }), [openDetail, sort]);

  const rowGrouping = useMemo<DataTableRowGrouping<WorkerLogRow> | undefined>(() => {
    switch (groupingMode) {
      case 'status':
        return {
          getRowType: resolveWorkerLogStatus,
          groups: WORKER_LOG_STATUS_GROUPS,
        };
      case 'level':
        return {
          getRowType: resolveWorkerLogLevel,
          groups: WORKER_LOG_LEVEL_GROUPS,
        };
      case 'none':
      default:
        return undefined;
    }
  }, [groupingMode]);

  const handleCloseDetail = useCallback(async (force = false) => {
    const closed = await modalManager.closeModal(force);
    if (closed) clearSelection();
    return closed;
  }, [clearSelection, modalManager]);

  const manager = useMemo<SplitLayoutManager<WorkerLogRow>>(() => ({
    ...modalManager,
    openView: async (row) => {
      selectLog(row.id);
      return true;
    },
    openEdit: async (row) => {
      selectLog(row.id);
      return true;
    },
    openViewById: async (id) => {
      selectLog(id);
      return true;
    },
    openEditById: async (id) => {
      selectLog(id);
      return true;
    },
    closeModal: handleCloseDetail,
  }), [handleCloseDetail, modalManager, selectLog]);

  return (
    <div className="flex min-h-0 flex-1 flex-col">
      {timeline.total > 0 && (
        <div className="px-3 pb-1">
          <div className="border-b border-soft pb-2">
            <WorkerLogsRealtimeTimelineChart timeline={timeline} />
          </div>
        </div>
      )}

      <div className="flex min-h-0 flex-1 flex-col pt-1">
        <SplitLayout<WorkerLogRow>
          rows={rows}
          columns={columns}
          getRowId={(row) => row.id}
          getItemTitle={(row) => {
            const queueLabel = row.queueName
              ? translateQueueName(row.queueName)
              : 'Evento general';
            return row.executionQueueItemId
              ? `${queueLabel} · ${row.executionQueueItemId}`
              : queueLabel;
          }}
          total={total}
          page={page}
          pageSize={pageSize}
          onPageChange={(newPage, newPageSize) => {
            setPage(newPage);
            setPageSize(newPageSize);
          }}
          manager={manager}
          rowGrouping={rowGrouping}
          onSelect={(row) => {
            if (row) selectLog(row.id);
          }}
          layoutMode="drawer"
          drawerWidth="compact"
          loading={tableQueryLoading(logsQuery, refreshing)}
          rowHeight="auto"
          animated
          paginationMode="normal"
          showListHeader={false}
          entitySingular="evento"
          entityPlural="eventos"
          onRowClick={(row) => {
            openDetail(row);
            return false;
          }}
          search={search}
          onSearchChange={(value) => {
            setSearch(value);
            setPage(1);
          }}
          searchPlaceholder="Buscar mensaje, operación, correlación o dato técnico..."
          filterSlot={(
            <div className="flex items-center gap-2">
              <PillGroup
                maxVisible={3}
                wrap={false}
                groups={{
                  id: 'worker-log-level',
                  options: levelOptions.map((option, index) => ({
                    ...option,
                    label: index === 0 ? 'Todos' : option.label,
                    value: option.value || 'all',
                  })),
                  value: level || 'all',
                  onChange: (value) => {
                    setLevel(value === 'all' ? '' : String(value));
                    setPage(1);
                  },
                }}
              />
              <TableFilters filters={tableFilters} />
            </div>
          )}
          actionsSlot={(
            <div className="flex items-center gap-1.5">
              <DataTableGroupingControl
                value={groupingMode}
                options={WORKER_LOG_GROUPING_OPTIONS}
                onChange={setGroupingMode}
              />
              <RefreshButton
                onRefresh={refresh}
                loading={tableQueryLoading(logsQuery, refreshing)}
              />
            </div>
          )}
          editSlot={() => {
            if (detailQuery.isLoading) {
              return <DetailPanel.Loading message="Cargando evento..." />;
            }
            if (detailQuery.error || !detailQuery.log) {
              return <DetailPanel.Error message={detailQuery.error || 'No se encontró el evento solicitado.'} />;
            }
            return <WorkerLogDetail log={detailQuery.log} />;
          }}
        />
      </div>

      {/* <BreadcrumbActions>
        {breadcrumbActions}
      </BreadcrumbActions> */}
    </div>
  );
}
