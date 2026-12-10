import React, { useCallback, useEffect, useMemo, useState } from 'react';
import { useRememberedViewState } from '@/shared/hooks/useRememberedViewState';
import type { ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { useModalManager } from '@/shared/ui/SplitLayout/useModalManager';
import { useModalSelection } from '@/shared/hooks/useModalSelection';
import PillGroup from '@/shared/ui/FilterBar/PillGroup';
import { TableFilters, type TableFilterDefinition } from '@/shared/ui/TableFilters';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { ActionContextMenu } from '@/shared/ui/ActionContextMenu';
import { Layers3, ListChecks } from 'lucide-react';
import { DataTableGroupingControl, type DataTableRowGrouping } from '@/shared/ui/DataTable';
import {
  WORKER_QUEUE_GROUPING_OPTIONS,
  WORKER_QUEUE_STATUS_GROUPS,
  WORKER_QUEUE_QUEUE_GROUPS,
  WORKER_QUEUE_PRIORITY_GROUPS,
  resolveWorkerQueueStatus,
  resolveWorkerQueueName,
  resolveWorkerQueuePriority,
  type WorkerQueueGroupingMode,
} from './workerQueueGrouping';
import type { WorkerQueueItem, QueueAction } from '../../domain/workerOperation.types';
import { translateAction, translateQueueName, workerOperationTitle } from '../../domain/workerOperationPresentation';
import { useWorkerQueueQuery } from '../../hooks/useWorkerQueueQuery';
import { useWorkerOperationActions } from '../../hooks/useWorkerOperationActions';
import { useWorkerOperationRouteSelection } from '../../hooks/useWorkerOperationRouteSelection';
import { useWorkerOperationDetailQuery } from '../../hooks/useWorkerOperationDetailQuery';
import { useWorkerSettingsQuery } from '../../hooks/useWorkerSettingsQuery';
import { getWorkerQueueColumns } from './workerQueueColumns';
import { WorkerOperationDetail } from '../detail/WorkerOperationDetail';
import { WorkerActionDialog } from '../controls/WorkerActionDialog';
import { ResolveExternalOutcomeDialog } from '../controls/ResolveExternalOutcomeDialog';
import { CloseAdministrativeDialog } from '../controls/CloseAdministrativeDialog';
import { RecoverOperabilityDialog } from '../controls/RecoverOperabilityDialog';
import { useNavigate } from 'react-router-dom';
import { useTableQueryRefresh } from '@/shared/hooks/useTableQueryRefresh';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useDynamicBulkSelectionActions } from '@/shared/hooks/useDynamicBulkSelectionActions';
import type { EntityId } from '@/shared/entityId';
import { createSelectionColumn } from '@/shared/ui/TableSelection';
import { getWorkerBulkSelectionCapability } from '../../domain/workerOperationCapabilities';
import { useWorkerOperationBulkActions } from '../../hooks/useWorkerOperationBulkActions';
import { useGeneralOperationReasonMode } from '@/features/access-approval-policy/hooks/useGeneralOperationReasonMode';
import { reportPeriodPresets } from '@/features/reports-catalog/reportPeriodPresets';

function localDayBoundary(value: string, boundary: 'start' | 'end'): string {
  const [year, month, day] = value.split('-').map(Number);
  if (!year || !month || !day) return '';
  const date = boundary === 'start'
    ? new Date(year, month - 1, day, 0, 0, 0, 0)
    : new Date(year, month - 1, day, 23, 59, 59, 999);
  return date.toISOString();
}

export interface WorkerQueueCatalogProps {
  initialPageSize?: number;
  initialStatusFilter?: string;
  className?: string;
  breadcrumbActionsSlot?: React.ReactNode;
}

const STATUS_OPTIONS = [
  { label: 'Todos', value: 'all' },
  { label: 'En ejecución', value: 'Running' },
  { label: 'En cola', value: 'Queued' },
  { label: 'Programado', value: 'Scheduled' },
  { label: 'Reintento', value: 'Retry' },
  { label: 'Pausado', value: 'Paused' },
  { label: 'Completado', value: 'Completed' },
  { label: 'Fallido', value: 'Failed' },
  { label: 'Cancelado', value: 'Cancelled' },
  { label: 'Rechazado', value: 'Rejected' },
];

const getWorkerRowId = (row: WorkerQueueItem): EntityId => row.id;
const isWorkerRowSelectable = (row: WorkerQueueItem): boolean => (
  getWorkerBulkSelectionCapability(row).allowed
);
const getWorkerRowSelectableReason = (row: WorkerQueueItem): string | undefined => (
  getWorkerBulkSelectionCapability(row).blockReason
);
const workerCountLabel = (count: number): string => (
  `${count} ${count === 1 ? 'trabajo' : 'trabajos'}`
);
const selectedWorkerCountLabel = (count: number): string => (
  `${workerCountLabel(count)} ${count === 1 ? 'seleccionado' : 'seleccionados'}`
);
const WORKER_SELECTION_COLUMN = createSelectionColumn<WorkerQueueItem>(
  getWorkerRowId,
  isWorkerRowSelectable,
  getWorkerRowSelectableReason,
);

export const WorkerQueueCatalog: React.FC<WorkerQueueCatalogProps> = ({
  initialPageSize = 10,
  initialStatusFilter = '',
  className = '',
  breadcrumbActionsSlot,
}) => {
  const navigate = useNavigate();
  const normalizedInitialStatus = initialStatusFilter === 'Processing' ? 'Running' : initialStatusFilter;
  const [page, setPage] = useRememberedViewState('worker-operations:jobs:page', 1);
  const [pageSize, setPageSize] = useRememberedViewState('worker-operations:jobs:page-size', initialPageSize);
  const [sort, setSort] = useRememberedViewState<ColumnSort | null>(
    'worker-operations:jobs:sort',
    { field: 'startedAt', direction: 'desc' },
  );
  const [groupingMode, setGroupingMode] = useRememberedViewState<WorkerQueueGroupingMode>(
    'worker-operations:jobs:grouping',
    'status',
  );
  const [search, setSearch] = useRememberedViewState('worker-operations:jobs:search', '');
  const [statusFilter, setStatusFilter] = useRememberedViewState(
    'worker-operations:jobs:status',
    normalizedInitialStatus,
  );
  const [queueFilter, setQueueFilter] = useRememberedViewState('worker-operations:jobs:queue', '');
  const [period, setPeriod] = useRememberedViewState('worker-operations:jobs:period', { from: '', to: '' });
  const [appliedInitialStatus, setAppliedInitialStatus] = useRememberedViewState(
    'worker-operations:jobs:initial-status',
    normalizedInitialStatus,
  );
  const [selectedBatchIds, setSelectedBatchIds] = useState<(string | number)[]>([]);

  useEffect(() => {
    if (appliedInitialStatus === normalizedInitialStatus) return;

    setAppliedInitialStatus(normalizedInitialStatus);
    setStatusFilter(normalizedInitialStatus);
    setPage(1);
  }, [appliedInitialStatus, normalizedInitialStatus, setAppliedInitialStatus, setPage, setStatusFilter]);

  // Routing and selection
  const { selectedId, selectItem, openItem, clearSelection } = useWorkerOperationRouteSelection();
  const modalManager = useModalManager<WorkerQueueItem>();

  const activeDetailId = selectedId;
  const detailQuery = useWorkerOperationDetailQuery(activeDetailId);
  const settingsQuery = useWorkerSettingsQuery();

  const selectionManager = useMemo(() => ({
    openViewById: async () => {
      if (!detailQuery.item) return false;
      return modalManager.openView(detailQuery.item as WorkerQueueItem);
    },
    openEditById: async () => {
      if (!detailQuery.item) return false;
      return modalManager.openView(detailQuery.item as WorkerQueueItem);
    },
    closeModal: () => modalManager.closeModal(),
  }), [detailQuery.item, modalManager]);

  useModalSelection({
    manager: selectionManager,
    id: selectedId,
    mode: selectedId ? 'view' : null,
    ready: !selectedId || Boolean(detailQuery.item),
    closeWhenUnselected: true,
    onRejected: () => {
      if (modalManager.selectedId === null) clearSelection();
    },
  });

  useEffect(() => {
    if (!selectedId || (!detailQuery.isNotFound && !detailQuery.isAccessDenied)) return;
    void modalManager.closeModal(true);
    clearSelection();
  }, [clearSelection, detailQuery.isAccessDenied, detailQuery.isNotFound, modalManager, selectedId]);

  const queueQuery = useWorkerQueueQuery({
    page,
    pageSize,
    search: search.trim(),
    status: statusFilter,
    queueName: queueFilter,
    from: period.from ? localDayBoundary(period.from, 'start') : '',
    to: period.to ? localDayBoundary(period.to, 'end') : '',
    sortBy: sort?.field,
    sortDir: sort?.direction,
  });
  const { refresh, refreshing } = useTableQueryRefresh({
    queryKeys: [DOMAIN_QUERIES.executionQueue.keys.table],
  });

  const actions = useWorkerOperationActions();
  const [externalRecoveryItem, setExternalRecoveryItem] = useState<WorkerQueueItem | null>(null);
  const [closureItem, setClosureItem] = useState<WorkerQueueItem | null>(null);
  const [recoveryItem, setRecoveryItem] = useState<WorkerQueueItem | null>(null);

  // Un único diálogo confirma tanto acciones individuales como selecciones masivas.
  const [pendingAction, setPendingAction] = useState<{
    items: WorkerQueueItem[];
    action: QueueAction;
    reason: string;
    source: 'single' | 'bulk';
  } | null>(null);
  const reasonMode = useGeneralOperationReasonMode(pendingAction !== null);

  const openActionDialog = useCallback((
    actionItems: WorkerQueueItem[],
    action: QueueAction,
    source: 'single' | 'bulk',
  ) => {
    actions.reset();
    setPendingAction({
      items: actionItems,
      action,
      reason: '',
      source,
    });
  }, [actions.reset]);

  const handleOpenAction = useCallback((item: WorkerQueueItem, action: QueueAction) => {
    openActionDialog([item], action, 'single');
  }, [openActionDialog]);

  const handleConfirmAction = async () => {
    if (!pendingAction) return;
    const { items: actionItems, action, reason, source } = pendingAction;
    try {
      if (source === 'bulk') {
        await actions.executeBulkAction({
          ids: actionItems.map(item => item.id),
          action,
          reason: reason.trim(),
        });
        setSelectedBatchIds([]);
      } else {
        const result = await actions.executeAction({
          id: actionItems[0].id,
          action,
          reason: reason.trim(),
        });
        if (action === 'observe' && result?.id) selectItem(result.id);
      }
      setPendingAction(null);
    } catch {
      // El diálogo permanece abierto para que el usuario pueda reintentar.
    }
  };

  const handleOpenDetail = useCallback((item: WorkerQueueItem) => {
    openItem(item.id);
  }, [openItem]);

  const handleSort = useCallback((field: string) => {
    setSort((prev) => {
      if (prev?.field !== field) return { field, direction: 'asc' };
      return prev.direction === 'asc' ? { field, direction: 'desc' } : null;
    });
  }, [setSort]);

  const handleCloseDetail = useCallback(async (force = false) => {
    const closed = await modalManager.closeModal(force);
    if (closed) clearSelection();
    return closed;
  }, [clearSelection, modalManager]);

  const navigationManager = useMemo(() => ({
    ...modalManager,
    openView: async (item: WorkerQueueItem) => {
      if (modalManager.isOpen) selectItem(item.id);
      else openItem(item.id);
      return true;
    },
    openEdit: async (item: WorkerQueueItem) => {
      selectItem(item.id);
      return true;
    },
    handleEdit: async (item: WorkerQueueItem) => {
      selectItem(item.id);
      return true;
    },
    closeModal: handleCloseDetail,
  }), [handleCloseDetail, modalManager, openItem, selectItem]);

  const columns = useMemo(
    () =>
      [
        WORKER_SELECTION_COLUMN,
        ...getWorkerQueueColumns({
          sort,
          onSort: handleSort,
          onOpenDetail: handleOpenDetail,
          onPause: (item) => handleOpenAction(item, 'pause'),
          onResume: (item) => handleOpenAction(item, 'resume'),
          onRetry: (item) => handleOpenAction(item, 'retry'),
          onCancel: (item) => handleOpenAction(item, 'cancel'),
          onObserve: (item) => handleOpenAction(item, 'observe'),
        }),
      ],
    [handleOpenAction, handleOpenDetail, handleSort, sort]
  );

  const availableQueues = useMemo(() => {
    return settingsQuery.data?.queues.map((q) => q.queueName) ?? [];
  }, [settingsQuery.data?.queues]);

  const rowGrouping = useMemo<DataTableRowGrouping<WorkerQueueItem> | undefined>(() => {
    switch (groupingMode) {
      case 'status':
        return {
          getRowType: resolveWorkerQueueStatus,
          groups: WORKER_QUEUE_STATUS_GROUPS,
        };
      case 'queue':
        return {
          getRowType: resolveWorkerQueueName,
          groups: WORKER_QUEUE_QUEUE_GROUPS,
        };
      case 'priority':
        return {
          getRowType: resolveWorkerQueuePriority,
          groups: WORKER_QUEUE_PRIORITY_GROUPS,
        };
      case 'none':
      default:
        return undefined;
    }
  }, [groupingMode]);

  const items = (queueQuery.data?.items ?? []) as WorkerQueueItem[];
  const total = queueQuery.data?.total ?? 0;

  useEffect(() => {
    setSelectedBatchIds(current => {
      if (current.length === 0) return current;
      const blockedIds = new Set(
        items
          .filter(item => !getWorkerBulkSelectionCapability(item).allowed)
          .map(item => String(item.id)),
      );
      const next = current.filter(id => !blockedIds.has(String(id)));
      return next.length === current.length ? current : next;
    });
  }, [items]);

  const handleRequestBulkAction = useCallback((selectedItems: WorkerQueueItem[], action: QueueAction) => {
    openActionDialog(selectedItems, action, 'bulk');
  }, [openActionDialog]);
  const workerBulkActions = useWorkerOperationBulkActions({
    onRequestAction: handleRequestBulkAction,
  });
  const clearBatchSelection = useCallback(() => setSelectedBatchIds([]), []);
  const {
    selectionActions,
  } = useDynamicBulkSelectionActions<WorkerQueueItem, EntityId>({
    items,
    selectedIds: selectedBatchIds as EntityId[],
    actions: workerBulkActions,
    getRowId: getWorkerRowId,
    initialActive: true,
    onClearSelection: clearBatchSelection,
  });

  const getWorkerItemTitle = useCallback((row: WorkerQueueItem) => {
    const titleSource = row.jobType || detailQuery.item?.id !== row.id
      ? row
      : detailQuery.item;
    return workerOperationTitle(titleSource);
  }, [detailQuery.item]);

  const handlePageChange = useCallback((newPage: number, newPageSize: number) => {
    setPage(newPage);
    setPageSize(newPageSize);
  }, [setPage, setPageSize]);

  const handleSearchChange = useCallback((value: string) => {
    setSearch(value);
    setPage(1);
  }, [setPage, setSearch]);

  const handleStatusChange = useCallback((value: string | number) => {
    setStatusFilter(value === 'all' ? '' : String(value));
    setPage(1);
  }, [setPage, setStatusFilter]);

  const handleQueueFilterChange = useCallback((value: string) => {
    setQueueFilter(value === 'all' ? '' : value);
    setPage(1);
  }, [setPage, setQueueFilter]);

  const periodPresets = useMemo(() => reportPeriodPresets(), []);

  const queueFilters = useMemo<TableFilterDefinition[]>(() => [{
    kind: 'date-range',
    id: 'period',
    label: 'Período',
    value: period,
    presets: periodPresets,
    modalTitle: 'Período de trabajos',
    modalSubtitle: 'Seleccioná el rango de fechas de creación de los trabajos',
    onValueChange: value => {
      setPeriod(value);
      setPage(1);
    },
  }, {
    kind: 'single-select',
    id: 'queue',
    label: 'Cola',
    icon: <Layers3 />,
    value: queueFilter || 'all',
    emptyValue: 'all',
    options: [
      { value: 'all', label: 'Todas las colas' },
      ...availableQueues.map(queue => ({ value: queue, label: translateQueueName(queue) })),
    ],
    onValueChange: handleQueueFilterChange,
  }], [availableQueues, handleQueueFilterChange, period, periodPresets, queueFilter, setPage, setPeriod]);

  const filterSlot = useMemo(() => (
    <div className="flex items-center gap-2">
      <PillGroup
        maxVisible={3}
        wrap={false}
        groups={{
          id: 'worker-queue-status',
          options: STATUS_OPTIONS,
          value: statusFilter || 'all',
          onChange: handleStatusChange,
        }}
      />
      <TableFilters filters={queueFilters} />
    </div>
  ), [handleStatusChange, queueFilters, statusFilter]);

  const actionsSlot = useMemo(() => (
    <div className="flex items-center gap-1.5">
      <ActionContextMenu
        actions={selectionActions}
        selectedIds={selectedBatchIds}
        selectedCount={selectedBatchIds.length}
        onClearSelection={clearBatchSelection}
        showSelectionHeader
        icon={<ListChecks className="size-4 shrink-0" />}
        title="Acciones múltiples"
        align="end"
        side="bottom"
        showWhenEmpty
        emptyMessage={selectedBatchIds.length === 0
          ? 'Seleccioná al menos un trabajo.'
          : 'No hay acciones disponibles para toda la selección.'}
        confirmationMode="dialog"
        className="dashboard-action-btn"
      />
      <DataTableGroupingControl
        value={groupingMode}
        options={WORKER_QUEUE_GROUPING_OPTIONS}
        onChange={setGroupingMode}
      />
      <RefreshButton
        onRefresh={refresh}
        loading={refreshing}
      />
    </div>
  ), [clearBatchSelection, groupingMode, refresh, refreshing, selectedBatchIds, selectionActions, setGroupingMode]);

  const renderDetail = useCallback((row: WorkerQueueItem) => {
    const detailItem = (detailQuery.item as WorkerQueueItem | null) ?? (row?.jobType ? row : null);
    return (
      <WorkerOperationDetail
        item={detailItem}
        isLoading={detailQuery.isPending}
        error={detailQuery.errorMessage}
        onBack={() => navigate(-1)}
        onClose={handleCloseDetail}
        onPause={(item) => handleOpenAction(item, 'pause')}
        onResume={(item) => handleOpenAction(item, 'resume')}
        onRetry={(item) => handleOpenAction(item, 'retry')}
        onCancel={(item) => handleOpenAction(item, 'cancel')}
        onObserve={(item) => handleOpenAction(item, 'observe')}
        onCloseAdministrative={(targetItem) => {
          void handleCloseDetail().then((closed) => {
            if (closed) setClosureItem(targetItem);
          });
        }}
        onRecoverOperability={setRecoveryItem}
        onResolveExternalOutcome={setExternalRecoveryItem}
      />
    );
  }, [detailQuery.errorMessage, detailQuery.isPending, detailQuery.item, detailQuery.refetch, detailQuery.isFetching, handleCloseDetail, handleOpenAction, navigate]);

  return (
    <div className={`flex flex-col h-full ${className}`}>
      {selectedId && detailQuery.isError && !detailQuery.item && !detailQuery.isNotFound && !detailQuery.isAccessDenied && <div role="alert" className="flex items-center gap-2 text-sm text-secondary-color">
        No se pudo cargar el detalle del trabajo.
        <RefreshButton label="Reintentar carga del detalle" onRefresh={() => { void detailQuery.refetch(); }} loading={detailQuery.isFetching} />
      </div>}
      {queueQuery.isError && <p role="alert" className="text-sm text-secondary-color">
        {queueQuery.data ? 'No se pudo actualizar la lista. Se conservan los últimos datos disponibles.'
          : 'No se pudo cargar la lista. Pulse Actualizar para reintentar.'}
      </p>}
      {externalRecoveryItem && <ResolveExternalOutcomeDialog key={String(externalRecoveryItem.id)} item={externalRecoveryItem} onClose={() => setExternalRecoveryItem(null)} />}
      {closureItem && <CloseAdministrativeDialog key={String(closureItem.id)} item={closureItem} onClose={() => setClosureItem(null)} />}
      {recoveryItem && <RecoverOperabilityDialog key={String(recoveryItem.id)} item={recoveryItem} onClose={() => setRecoveryItem(null)} />}
      <SplitLayout<WorkerQueueItem>
        rows={items}
        columns={columns}
        getRowId={getWorkerRowId}
        getItemTitle={getWorkerItemTitle}
        total={total}
        page={page}
        pageSize={pageSize}
        onPageChange={handlePageChange}
        manager={navigationManager}
        rowGrouping={rowGrouping}
        layoutMode="drawer"
        breadcrumbActionsSlot={breadcrumbActionsSlot}
        loading={queueQuery.isPending || refreshing}
        rowHeight="auto"
        paginationMode="normal"
        showListHeader={false}
        entitySingular="trabajo"
        entityPlural="trabajos"
        search={search}
        onSearchChange={handleSearchChange}
        searchPlaceholder="Buscar ID público, correlación, bloqueador, tipo o mensaje..."
        enableMultiSelection={true}
        selectedBatchIds={selectedBatchIds}
        onSelectedBatchIdsChange={setSelectedBatchIds}
        isRowSelectable={isWorkerRowSelectable}
        getRowSelectableReason={getWorkerRowSelectableReason}
        filterSlot={filterSlot}
        actionsSlot={actionsSlot}
        editSlot={renderDetail}
      />

      <WorkerActionDialog
        isOpen={Boolean(pendingAction)}
        title={
          pendingAction
            ? pendingAction.source === 'bulk'
              ? translateAction(pendingAction.action) + ' en ' + workerCountLabel(pendingAction.items.length)
              : translateAction(pendingAction.action) + ' de trabajo batch'
            : ''
        }
        subtitle={
          pendingAction
            ? pendingAction.source === 'bulk'
              ? selectedWorkerCountLabel(pendingAction.items.length)
              : 'Trabajo · ID público '
                + pendingAction.items[0].id
                + ' · '
                + workerOperationTitle(pendingAction.items[0])
            : ''
        }
        helperText={
          pendingAction
            ? [
              pendingAction.source === 'bulk'
                ? pendingAction.items.length === 1
                  ? 'El motivo se registra una vez y se aplica al trabajo seleccionado.'
                  : 'El motivo se registra una vez y se aplica a todos los trabajos seleccionados.'
                : '',
              pendingAction.action === 'observe'
                ? 'Se creará un trabajo de consulta con evidencia propia por cada selección. No modifica accesos ni reenvía la ejecución fallida.'
                : '',
              pendingAction.action === 'cancel'
                ? 'Se cancela el trabajo pendiente o se solicita detener su ejecución activa. Esto no deshace cambios externos. Una operación de acceso sin iniciar y sin otro envío activo se cancela junto con su tarea. Una certificación sin iniciar se cancela junto con su campaña; si es recurrente, se conserva su agenda.'
                : '',
            ].filter(Boolean).join(' ')
            : undefined
        }
        errorMessage={actions.error}
        reason={pendingAction?.reason ?? ''}
        reasonMode={reasonMode.isReady ? reasonMode.mode : undefined}
        onReasonChange={(val) =>
          setPendingAction((prev) => (prev ? { ...prev, reason: val } : null))
        }
        onCancel={() => {
          actions.reset();
          setPendingAction(null);
        }}
        onConfirm={handleConfirmAction}
        isProcessing={actions.isProcessing}
        confirmLabel="Confirmar"
      />
    </div>
  );
};
