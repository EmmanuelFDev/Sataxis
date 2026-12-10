import React, { useCallback, useEffect, useMemo, useState } from 'react';
import { useRememberedViewState } from '@/shared/hooks/useRememberedViewState';
import type { ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { useModalManager } from '@/shared/ui/SplitLayout/useModalManager';
import { useModalSelection } from '@/shared/hooks/useModalSelection';
import PillGroup from '@/shared/ui/FilterBar/PillGroup';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { ActionContextMenu } from '@/shared/ui/ActionContextMenu';
import { DataTableGroupingControl } from '@/shared/ui/DataTable';
import { useTableQueryRefresh } from '@/shared/hooks/useTableQueryRefresh';
import { useDynamicBulkSelectionActions } from '@/shared/hooks/useDynamicBulkSelectionActions';
import { createSelectionColumn } from '@/shared/ui/TableSelection';
import { ListChecks } from 'lucide-react';
import { useRemediationBulkActions } from '../../hooks/useRemediationBulkActions';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import type {
  AccessRemediationActionKind,
  AccessRemediationGrouping,
  AccessRemediationTask,
} from '../../domain/accessRemediationTask.types';
import {
  REMEDIATION_GROUPING_OPTIONS,
  getRemediationRowGrouping,
} from '../../domain/accessRemediationTask.grouping';
import { evaluateRemediationCapabilities } from '../../domain/accessRemediationTask.capabilities';
import { mapAccessRemediationTask } from '../../domain/accessRemediationTask.mapper';
import { useAccessRemediationTasksQuery } from '../../hooks/useAccessRemediationTasksQuery';
import { useAccessRemediationTaskDetailQuery } from '../../hooks/useAccessRemediationTaskDetailQuery';
import { useAccessRemediationTaskActions } from '../../hooks/useAccessRemediationTaskActions';
import { getAccessRemediationTaskColumns } from './accessRemediationTaskColumns';
import { AccessRemediationTaskDetailView } from '../detail/remediation/AccessRemediationTaskDetail';
import { AccessRemediationActionDialog } from '../controls/AccessRemediationActionDialog';
import { BulkDispatchReasonModal } from '../controls/BulkDispatchReasonModal';
import { CatalogReportExportAction } from '@/features/reports-catalog/components/CatalogReportExportAction';
import { accessRemediationTaskListColumns } from '@/features/reports-catalog/report-columns/governanceAndCertificationListColumns';

export interface AccessRemediationTasksCatalogProps {
  initialPageSize?: number;
  initialStatusFilter?: string;
  selectedTaskId?: string | null;
  onSelectTask?: (id: string | null) => void;
  businessTimeZone?: string;
  className?: string;
}

const REMEDIATION_STATUS_OPTIONS = [
  { label: 'Todos', value: 'all' },
  { label: 'Pend. aprobación', value: 'PendingApproval,Created' },
  { label: 'Pend. ejecución', value: 'PendingExecution' },
  { label: 'Pend. verificación', value: 'VerificationPending' },
  { label: 'En ejecución', value: 'Running' },
  { label: 'Programadas', value: 'Scheduled' },
  { label: 'En cola', value: 'Queued' },
  { label: 'En reintento', value: 'Retry' },
  { label: 'En pausa', value: 'Paused' },
  { label: 'Aprobadas', value: 'Approved' },
  { label: 'Ejecutadas', value: 'Executed' },
  { label: 'Verificadas', value: 'Verified' },
  { label: 'Fallidas', value: 'Failed' },
  { label: 'Rechazadas', value: 'Rejected' },
  { label: 'Canceladas / Cerradas', value: 'Cancelled,Closed' },
  { label: 'En proceso', value: 'PendingExecution,Running,Executed,VerificationPending' },
];

const getRemediationRowId = (row: AccessRemediationTask): EntityId => row.id;
const isRemediationRowSelectable = (row: AccessRemediationTask): boolean => (
  evaluateRemediationCapabilities(row).canBulkSelect.allowed
);
const getRemediationRowSelectableReason = (row: AccessRemediationTask): string | undefined => (
  evaluateRemediationCapabilities(row).canBulkSelect.blockReason
);
const REMEDIATION_SELECTION_COLUMN = createSelectionColumn<AccessRemediationTask>(
  getRemediationRowId,
  isRemediationRowSelectable,
  getRemediationRowSelectableReason,
);

/*
// PRESET DROPDOWN LEGACY (preservado para posible reactivación futura)
type BulkSelectionPreset = 'send';

const BULK_SELECTION_OPTIONS = [
  {
    label: 'Enviar al Worker',
    value: 'send',
    description: 'Selecciona operaciones aptas para envío inmediato.',
  },
] as const;
*/

export const AccessRemediationTasksCatalog: React.FC<AccessRemediationTasksCatalogProps> = ({
  initialPageSize,
  initialStatusFilter = '',
  selectedTaskId = null,
  onSelectTask,
  businessTimeZone = 'UTC',
  className = '',
}) => {
  const [page, setPage] = useRememberedViewState('access-change-tasks:access:page', 1);
  const [pageSize, setPageSize] = useRememberedViewState('access-change-tasks:access:page-size', initialPageSize ?? 10);
  const [sort, setSort] = useRememberedViewState<ColumnSort | null>(
    'access-change-tasks:access:sort',
    { field: 'createdAt', direction: 'desc' },
  );
  const [groupingMode, setGroupingMode] = useRememberedViewState<AccessRemediationGrouping>(
    'access-change-tasks:access:grouping',
    'status',
  );
  const [search, setSearch] = useRememberedViewState('access-change-tasks:access:search', '');
  const [statusFilter, setStatusFilter] = useRememberedViewState(
    'access-change-tasks:access:status',
    initialStatusFilter,
  );
  const [appliedInitialStatus, setAppliedInitialStatus] = useRememberedViewState(
    'access-change-tasks:access:initial-status',
    initialStatusFilter,
  );
  const [selectedBatchIds, setSelectedBatchIds] = useState<(string | number)[]>([]);
  const [dispatchBatchIds, setDispatchBatchIds] = useState<EntityId[] | null>(null);

  const modalManager = useModalManager<AccessRemediationTask>();
  const actions = useAccessRemediationTaskActions();
  const detailQuery = useAccessRemediationTaskDetailQuery(selectedTaskId);
  // El contenido y las acciones siguen dependiendo de la lectura autoritativa.
  const selectedTask = useMemo(() => detailQuery.task
    ?? (selectedTaskId ? mapAccessRemediationTask({ id: selectedTaskId }) : null),
  [detailQuery.task, selectedTaskId]);

  useEffect(() => {
    if (appliedInitialStatus === initialStatusFilter) return;

    setAppliedInitialStatus(initialStatusFilter);
    setStatusFilter(initialStatusFilter);
    setPage(1);
  }, [appliedInitialStatus, initialStatusFilter, setAppliedInitialStatus, setPage, setStatusFilter]);

  const selectionManager = useMemo(() => ({
    openViewById: async () => {
      if (!selectedTask) return false;
      return modalManager.openView(selectedTask);
    },
    openEditById: async () => {
      if (!selectedTask) return false;
      return modalManager.openView(selectedTask);
    },
    closeModal: () => modalManager.closeModal(),
  }), [selectedTask, modalManager]);

  useModalSelection({
    manager: selectionManager,
    id: selectedTaskId,
    mode: selectedTaskId ? 'view' : null,
    ready: !selectedTaskId || Boolean(selectedTask),
    closeWhenUnselected: true,
    onRejected: () => {
      if (modalManager.selectedId === null) onSelectTask?.(null);
    },
  });

  const query = useAccessRemediationTasksQuery({
    page,
    pageSize,
    search: search.trim(),
    status: statusFilter,
    sortBy: sort?.field,
    sortDir: sort?.direction,
  });
  const { refresh, refreshing } = useTableQueryRefresh({
    queryKeys: [DOMAIN_QUERIES.accessRemediationTasks.keys.table],
  });

  const items = query.data?.items ?? [];
  const total = query.data?.total ?? 0;

  // Purgar de la selección los ítems que hayan dejado de ser seleccionables tras actualización
  useEffect(() => {
    setSelectedBatchIds((prev) => {
      if (prev.length === 0) return prev;
      const unselectableIds = new Set(
        items
          .filter((item) => !evaluateRemediationCapabilities(item).canBulkSelect.allowed)
          .map((item) => item.id)
      );
      if (unselectableIds.size === 0) return prev;
      const next = prev.filter((id) => !unselectableIds.has(String(id)));
      return next.length === prev.length ? prev : next;
    });
  }, [items]);

  const handleOpenDetail = useCallback((task: AccessRemediationTask) => {
    onSelectTask?.(task.id);
  }, [onSelectTask]);

  const handleCloseDetail = useCallback(async (force = false) => {
    const closed = await modalManager.closeModal(force);
    if (closed) onSelectTask?.(null);
    return closed;
  }, [modalManager, onSelectTask]);

  const navigationManager = useMemo(() => ({
    ...modalManager,
    openView: async (task: AccessRemediationTask) => {
      onSelectTask?.(task.id);
      return true;
    },
    openEdit: async (task: AccessRemediationTask) => {
      onSelectTask?.(task.id);
      return true;
    },
    handleEdit: async (task: AccessRemediationTask) => {
      onSelectTask?.(task.id);
      return true;
    },
    closeModal: handleCloseDetail,
  }), [handleCloseDetail, modalManager, onSelectTask]);

  const handleOpenAction = useCallback((action: AccessRemediationActionKind, task: AccessRemediationTask) => {
    if (action === 'detail') {
      handleOpenDetail(task);
      return;
    }
    void actions.openAction(action, task);
  }, [actions.openAction, handleOpenDetail]);

  const handleSort = useCallback((field: string) => {
    setSort((prev) => {
      if (prev?.field !== field) return { field, direction: 'asc' };
      return prev.direction === 'asc' ? { field, direction: 'desc' } : null;
    });
  }, [setSort]);

  const columns = useMemo(
    () => [
      REMEDIATION_SELECTION_COLUMN,
      ...getAccessRemediationTaskColumns({
        sort,
        onSort: handleSort,
        onOpenDetail: handleOpenDetail,
        onAction: handleOpenAction,
      }),
    ],
    [handleOpenAction, handleOpenDetail, handleSort, sort]
  );

  const rowGrouping = useMemo(
    () => getRemediationRowGrouping(groupingMode, items),
    [groupingMode, items]
  );

  const remediationBulkActions = useRemediationBulkActions({
    onApplyBatch: async (ids) => {
      setDispatchBatchIds([...ids]);
    },
  });
  const clearBatchSelection = useCallback(() => setSelectedBatchIds([]), []);

  const {
    selectionActions,
  } = useDynamicBulkSelectionActions<AccessRemediationTask, EntityId>({
    items,
    selectedIds: selectedBatchIds as EntityId[],
    actions: remediationBulkActions,
    getRowId: getRemediationRowId,
    initialActive: true,
    onClearSelection: clearBatchSelection,
  });

  const activeStatusValue = statusFilter || 'all';
  const handlePageChange = useCallback((newPage: number, newPageSize: number) => {
    setPage(newPage);
    setPageSize(newPageSize);
  }, [setPage, setPageSize]);
  const handleSearchChange = useCallback((value: string) => {
    setSearch(value);
    setPage(1);
  }, [setPage, setSearch]);

  return (
    <div className={`flex flex-col h-full ${className}`}>
      <SplitLayout<AccessRemediationTask>
        rows={items}
        columns={columns}
        getRowId={getRemediationRowId}
        getItemTitle={(row) => detailQuery.task?.id === row.id
          ? `${detailQuery.task.operationLabel} #${detailQuery.task.taskNumber}`
          : row.taskNumber ? `${row.operationLabel} #${row.taskNumber}` : `Operación de acceso ${row.id}`}
        total={total}
        page={page}
        pageSize={pageSize}
        onPageChange={handlePageChange}
        manager={navigationManager}
        rowGrouping={rowGrouping}
        layoutMode="drawer"
        loading={query.isPending || refreshing}
        rowHeight="auto"
        animated={false}
        paginationMode="normal"
        showListHeader={false}
        entitySingular="operación de acceso"
        entityPlural="operaciones de acceso"
        breadcrumbActionsSlot={
          <CatalogReportExportAction
            reportCode="LIST_ACCESS_REMEDIATION_TASKS"
            title="Listado de Tareas de cambios de acceso"
            columns={accessRemediationTaskListColumns}
            total={total}
            loading={query.isPending || refreshing}
            filters={{
              search: search.trim(),
              status: statusFilter === 'all' ? '' : statusFilter,
              sortBy: sort?.field ?? 'createdAt',
              sortDir: sort?.direction ?? 'desc',
            }}
          />
        }
        onRowClick={handleOpenDetail}
        search={search}
        onSearchChange={handleSearchChange}
        searchPlaceholder="Buscar por ID, número, identidad, cuenta, aplicación, acceso o campaña..."
        enableMultiSelection={true}
        selectedBatchIds={selectedBatchIds}
        onSelectedBatchIdsChange={setSelectedBatchIds}
        isRowSelectable={isRemediationRowSelectable}
        getRowSelectableReason={getRemediationRowSelectableReason}
        filterSlot={
          <PillGroup
            maxVisible={3}
            wrap={false}
            groups={{
              id: 'remediation-task-status',
              options: REMEDIATION_STATUS_OPTIONS,
              value: activeStatusValue,
              onChange: (val) => {
                setStatusFilter(val === 'all' ? '' : (val as string));
                setPage(1);
              },
            }}
          />
        }
        actionsSlot={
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
                ? 'Seleccioná al menos una operación.'
                : 'No hay acciones disponibles para toda la selección.'}
              confirmationMode="dialog"
              className="dashboard-action-btn"
            />
            <DataTableGroupingControl
              value={groupingMode}
              options={REMEDIATION_GROUPING_OPTIONS}
              onChange={(m) => setGroupingMode(m as AccessRemediationGrouping)}
            />
            <RefreshButton
              onRefresh={() => void refresh()}
              loading={refreshing}
            />
          </div>
        }
        editSlot={(row) => {
          const detailId = String(selectedTaskId || modalManager.selectedId || row?.id || '');
          const detailItem = detailQuery.task
            ?? (row && 'status' in row ? row : items.find((i) => String(i.id) === String(detailId)))
            ?? null;
          return (
            <AccessRemediationTaskDetailView
              taskId={detailId}
              query={detailQuery}
              initialTask={detailItem}
              onClose={handleCloseDetail}
              onAction={handleOpenAction}
            />
          );
        }}
      />

      {/* Diálogo de acción de remediación */}
      <AccessRemediationActionDialog
        dialog={actions.actionDialog}
        form={actions.actionForm}
        responsibleUsers={actions.responsibleUsers}
        businessTimeZone={businessTimeZone}
        dispatchReasonMode={actions.dispatchReasonMode}
        isProcessing={actions.isProcessing}
        onChange={actions.updateActionForm}
        onCancel={actions.closeAction}
        onSubmit={actions.submitAction}
      />
      {dispatchBatchIds && <BulkDispatchReasonModal count={dispatchBatchIds.length} mode={actions.dispatchReasonMode}
        onClose={() => setDispatchBatchIds(null)} onSubmit={async reason => {
          await actions.applySelectedBatch(dispatchBatchIds, reason);
          setSelectedBatchIds([]);
        }} />}
    </div>
  );
};
