import type { ApprovalDecisionTarget } from '@/shared/governed-operations/approvalFlow';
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
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import { useModelChangeBulkActions } from '../../hooks/useModelChangeBulkActions';
import type {
  AccessChangeTask,
  AccessChangeTaskGrouping,
} from '../../domain/accessChangeTask.types';
import {
  MODEL_CHANGE_GROUPING_OPTIONS,
  getModelChangeRowGrouping,
} from '../../domain/accessChangeTask.grouping';
import { evaluateModelTaskCapabilities } from '../../domain/accessChangeTask.capabilities';
import { mapAccessChangeTask } from '../../domain/accessChangeTask.mapper';
import { useAccessChangeTasksQuery } from '../../hooks/useAccessChangeTasksQuery';
import { useAccessChangeTaskDetailQuery } from '../../hooks/useAccessChangeTaskDetailQuery';
import { useAccessChangeTaskActions } from '../../hooks/useAccessChangeTaskActions';
import { getAccessChangeTaskColumns } from './accessChangeTaskColumns';
import { AccessChangeTaskDetailView } from '../detail/model/AccessChangeTaskDetail';
import { PendingAccessScheduleDialog } from '../controls/PendingAccessScheduleDialog';
import { BulkDispatchReasonModal } from '../controls/BulkDispatchReasonModal';
import type { RetryApplicationOutcome } from '../../domain/retryLocalApplications';
import { ActionModalLayout } from '@/shared/ui/Modal/ActionModalLayout';
import { Button } from '@/components/ui/button';
import { AgileExpirationExtensionDialog } from '../controls/AgileExpirationExtensionDialog';
import {
  AccessChangeTaskActionDialog,
  type ModelDialogAction,
} from '../controls/AccessChangeTaskActionDialog';
import { CatalogReportExportAction } from '@/features/reports-catalog/components/CatalogReportExportAction';
import { accessChangeTaskListColumns } from '@/features/reports-catalog/report-columns/governanceAndCertificationListColumns';

export interface AccessChangeTasksCatalogProps {
  initialPageSize?: number;
  initialStatusFilter?: string;
  selectedTaskId?: string | null;
  onSelectTask?: (id: string | null) => void;
  currentSysUserCanApprove?: boolean;
  businessTimeZone?: string;
  className?: string;
}

const STATUS_OPTIONS = [
  { label: 'Todos', value: 'all' },
  { label: 'Pend. aprobación', value: 'PendingApproval' },
  { label: 'Pend. ejecución', value: 'PendingExecution' },
  { label: 'En ejecución', value: 'Running' },
  { label: 'Fallidas', value: 'Failed' },
  { label: 'Programadas', value: 'Scheduled' },
  { label: 'En cola', value: 'Queued' },
  { label: 'En reintento', value: 'Retry' },
  { label: 'Completadas', value: 'Completed' },
  { label: 'Rechazadas', value: 'Rejected' },
  { label: 'Revertidas / Canceladas', value: 'Cancelled' },
  { label: 'En ejec. / Fallidas', value: 'Running,Failed,Retry' },
];

const getModelTaskRowId = (row: AccessChangeTask): EntityId => row.id;

/*
// PRESET DROPDOWN LEGACY (preservado para posible reactivación futura)
type BulkSelectionPreset = 'schedule' | 'all';

const BULK_SELECTION_OPTIONS = [
  {
    label: 'Programar',
    value: 'schedule',
    description: 'Selecciona únicamente cambios que admiten programación.',
  },
  {
    label: 'Todas las acciones',
    value: 'all',
    description: 'Habilita Programar y Aplicar ahora.',
  },
] as const;
*/

export const AccessChangeTasksCatalog: React.FC<AccessChangeTasksCatalogProps> = ({
  initialPageSize,
  initialStatusFilter = '',
  selectedTaskId = null,
  onSelectTask,
  currentSysUserCanApprove = false,
  businessTimeZone = 'UTC',
  className = '',
}) => {
  const [page, setPage] = useRememberedViewState('access-change-tasks:model:page', 1);
  const [pageSize, setPageSize] = useRememberedViewState('access-change-tasks:model:page-size', initialPageSize ?? 10);
  const [sort, setSort] = useRememberedViewState<ColumnSort | null>(
    'access-change-tasks:model:sort',
    { field: 'createdAt', direction: 'desc' },
  );
  const [groupingMode, setGroupingMode] = useRememberedViewState<AccessChangeTaskGrouping>(
    'access-change-tasks:model:grouping',
    'status',
  );
  const [search, setSearch] = useRememberedViewState('access-change-tasks:model:search', '');
  const [statusFilter, setStatusFilter] = useRememberedViewState(
    'access-change-tasks:model:status',
    initialStatusFilter,
  );
  const [appliedInitialStatus, setAppliedInitialStatus] = useRememberedViewState(
    'access-change-tasks:model:initial-status',
    initialStatusFilter,
  );
  const [selectedBatchIds, setSelectedBatchIds] = useState<(string | number)[]>([]);
  const [dispatchBatchIds, setDispatchBatchIds] = useState<EntityId[] | null>(null);
  const [retryBatch, setRetryBatch] = useState<AccessChangeTask[] | null>(null);
  const [retryResults, setRetryResults] = useState<RetryApplicationOutcome[] | null>(null);

  // Diálogo genérico de confirmación de acción (approve, reject, revert, retryDispatch)
  const [dialogAction, setDialogAction] = useState<ModelDialogAction | null>(null);
  const [activeTaskForDialog, setActiveTaskForDialog] = useState<AccessChangeTask | null>(null);
  const [actionComment, setActionComment] = useState('');

  const modalManager = useModalManager<AccessChangeTask>();
  const actions = useAccessChangeTaskActions();
  const detailQuery = useAccessChangeTaskDetailQuery(selectedTaskId);
  // Identifica el panel mientras la ficha espera su lectura autoritativa.
  const selectedTask = useMemo(() => detailQuery.task
    ?? (selectedTaskId ? mapAccessChangeTask({ id: selectedTaskId }) : null),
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

  const query = useAccessChangeTasksQuery({
    page,
    pageSize,
    search: search.trim(),
    status: statusFilter,
    sortBy: sort?.field,
    sortDir: sort?.direction,
  });
  const { refresh, refreshing } = useTableQueryRefresh({
    queryKeys: [DOMAIN_QUERIES.accessChangeTasks.keys.table],
  });

  const items = query.data?.items ?? [];
  const total = query.data?.total ?? 0;

  // Purgar de la selección los ítems que hayan dejado de ser seleccionables tras actualización
  useEffect(() => {
    setSelectedBatchIds((prev) => {
      if (prev.length === 0) return prev;
      const unselectableIds = new Set(
        items
          .filter((item) => !evaluateModelTaskCapabilities(item, currentSysUserCanApprove).canBulkSelect.allowed)
          .map((item) => item.id)
      );
      if (unselectableIds.size === 0) return prev;
      const next = prev.filter((id) => !unselectableIds.has(String(id)));
      return next.length === prev.length ? prev : next;
    });
  }, [items, currentSysUserCanApprove]);

  const handleOpenDetail = useCallback((task: AccessChangeTask) => {
    onSelectTask?.(task.id);
  }, [onSelectTask]);

  const isModelTaskRowSelectable = useCallback((row: AccessChangeTask): boolean => (
    evaluateModelTaskCapabilities(row, currentSysUserCanApprove).canBulkSelect.allowed
  ), [currentSysUserCanApprove]);
  const getModelTaskRowSelectableReason = useCallback((row: AccessChangeTask): string | undefined => (
    evaluateModelTaskCapabilities(row, currentSysUserCanApprove).canBulkSelect.blockReason
  ), [currentSysUserCanApprove]);

  const handleCloseDetail = useCallback(async (force = false) => {
    const closed = await modalManager.closeModal(force);
    if (closed) onSelectTask?.(null);
    return closed;
  }, [modalManager, onSelectTask]);

  const navigationManager = useMemo(() => ({
    ...modalManager,
    openView: async (task: AccessChangeTask) => {
      onSelectTask?.(task.id);
      return true;
    },
    openEdit: async (task: AccessChangeTask) => {
      onSelectTask?.(task.id);
      return true;
    },
    handleEdit: async (task: AccessChangeTask) => {
      onSelectTask?.(task.id);
      return true;
    },
    closeModal: handleCloseDetail,
  }), [handleCloseDetail, modalManager, onSelectTask]);

  // Handlers para acciones individuales
  const handleOpenActionDialog = (task: AccessChangeTask, action: ModelDialogAction) => {
    setActiveTaskForDialog(task);
    setDialogAction(action);
    setActionComment('');
  };

  const handleConfirmActionDialog = async (workflowId?: string, expectedLevel?: number, decisionComment = actionComment, target?: ApprovalDecisionTarget) => {
    if (!dialogAction || !activeTaskForDialog) return false;
    const task = activeTaskForDialog;
    const comment = decisionComment.trim();

    try {
      if (dialogAction === 'approve') {
        await actions.approveTask(task.id, comment, workflowId, expectedLevel, target);
      } else if (dialogAction === 'reject') {
        await actions.rejectTask(task.id, comment, workflowId, expectedLevel, target);
      } else if (dialogAction === 'revert') {
        await actions.revertTask(task.id, comment);
      } else if (dialogAction === 'retryDispatch') {
        await actions.retryDispatchTask(task, comment || null);
      } else if (dialogAction === 'apply') {
        await actions.applyNowTask(task.id, comment || null);
      }
      setDialogAction(null);
      setActiveTaskForDialog(null);
      return true;
    } catch {
      // Error ya notificado por el hook mediante toast, no cerrar modal
      return false;
    }
  };

  const columns = useMemo(
    () => [
      createSelectionColumn<AccessChangeTask>(
        getModelTaskRowId,
        isModelTaskRowSelectable,
        getModelTaskRowSelectableReason,
      ),
      ...getAccessChangeTaskColumns({
        sort,
        onSort: (field) => {
          setSort((prev) => {
            if (prev?.field !== field) return { field, direction: 'asc' };
            return prev.direction === 'asc' ? { field, direction: 'desc' } : null;
          });
        },
        currentSysUserCanApprove,
        onOpenDetail: handleOpenDetail,
        onApprove: (task) => handleOpenActionDialog(task, 'approve'),
        onReject: (task) => handleOpenActionDialog(task, 'reject'),
        onSchedule: (task) => actions.openTaskSchedule(task.id, task.displayTitle),
        onApplyNow: (task) => handleOpenActionDialog(task, 'apply'),
        onRevert: (task) => handleOpenActionDialog(task, 'revert'),
        onRetryDispatch: (task) => handleOpenActionDialog(task, 'retryDispatch'),
        onExtendExpiration: (task) => actions.openExpirationExtension(task.id, task.displayTitle,
          task.decisionCapability.extendExpirationReasonMode ?? null),
        onAcknowledgeExpiration: (task) => void actions.acknowledgeAgileExpiration(task.id),
      }),
    ],
    [currentSysUserCanApprove, getModelTaskRowSelectableReason, handleOpenDetail, isModelTaskRowSelectable, sort]
  );

  const rowGrouping = useMemo(
    () => getModelChangeRowGrouping(groupingMode, items),
    [groupingMode, items]
  );

  const modelBulkActions = useModelChangeBulkActions({
    currentSysUserCanApprove,
    onSchedule: (ids) => actions.openBatchSchedule(ids),
    onRetryBatch: setRetryBatch,
    onApplyBatch: async (ids) => {
      setDispatchBatchIds([...ids]);
    },
  });
  const clearBatchSelection = useCallback(() => setSelectedBatchIds([]), []);

  const {
    selectionActions,
  } = useDynamicBulkSelectionActions<AccessChangeTask, EntityId>({
    items,
    selectedIds: selectedBatchIds as EntityId[],
    actions: modelBulkActions,
    getRowId: getModelTaskRowId,
    initialActive: true,
    onClearSelection: clearBatchSelection,
  });

  const handleConfirmSchedule = async () => {
    await actions.confirmSchedule();
    setSelectedBatchIds([]);
  };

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
      <SplitLayout<AccessChangeTask>
        rows={items}
        columns={columns}
        getRowId={getModelTaskRowId}
        getItemTitle={(row) => (detailQuery.task?.id === row.id ? detailQuery.task.displayTitle : row.displayTitle) || `Tarea ${row.id}`}
        total={total}
        page={page}
        pageSize={pageSize}
        onPageChange={handlePageChange}
        manager={navigationManager}
        rowGrouping={rowGrouping}
        layoutMode="drawer"
        drawerWidth="wide"
        loading={query.isPending || refreshing}
        rowHeight="auto"
        animated={false}
        paginationMode="normal"
        showListHeader={false}
        entitySingular="tarea de cambio"
        entityPlural="tareas de cambio"
        breadcrumbActionsSlot={
          <CatalogReportExportAction
            reportCode="LIST_ACCESS_CHANGE_TASKS"
            title="Listado de Tareas de cambios de modelo"
            columns={accessChangeTaskListColumns}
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
        searchPlaceholder="Buscar por ID público, correlación..."
        enableMultiSelection={true}
        selectedBatchIds={selectedBatchIds}
        onSelectedBatchIdsChange={setSelectedBatchIds}
        isRowSelectable={isModelTaskRowSelectable}
        getRowSelectableReason={getModelTaskRowSelectableReason}
        filterSlot={
          <PillGroup
            maxVisible={3}
            wrap={false}
            groups={{
              id: 'model-task-status',
              options: STATUS_OPTIONS,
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
                ? 'Seleccioná al menos una tarea.'
                : 'No hay acciones disponibles para toda la selección.'}
              confirmationMode="dialog"
              className="dashboard-action-btn"
            />
            <DataTableGroupingControl
              value={groupingMode}
              options={MODEL_CHANGE_GROUPING_OPTIONS}
              onChange={(m) => setGroupingMode(m as AccessChangeTaskGrouping)}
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
            ?? (row && 'status' in row ? row : items.find((i) => i.id === detailId))
            ?? null;
          return (
            <AccessChangeTaskDetailView
              taskId={detailId}
              query={detailQuery}
              initialTask={detailItem}
              currentSysUserCanApprove={currentSysUserCanApprove}
              onClose={handleCloseDetail}
              onApprove={(t) => handleOpenActionDialog(t, 'approve')}
              onReject={(t) => handleOpenActionDialog(t, 'reject')}
              onSchedule={(t) => actions.openTaskSchedule(t.id, t.displayTitle)}
              onApplyNow={(t) => handleOpenActionDialog(t, 'apply')}
              onRevert={(t) => handleOpenActionDialog(t, 'revert')}
              onRetryDispatch={(t) => handleOpenActionDialog(t, 'retryDispatch')}
              onExtendExpiration={(t) => actions.openExpirationExtension(t.id, t.displayTitle,
                t.decisionCapability.extendExpirationReasonMode ?? null)}
              onAcknowledgeExpiration={(t) => void actions.acknowledgeAgileExpiration(t.id)}
            />
          );
        }}
      />

      {/* Diálogo de programación (individual o selección) */}
      <PendingAccessScheduleDialog
        isOpen={Boolean(actions.scheduleDialog)}
        title={actions.scheduleDialog?.title ?? ''}
        subtitle={
          actions.scheduleDialog?.ids && actions.scheduleDialog.ids.length > 1
            ? `${actions.scheduleDialog.ids.length} tareas seleccionadas para ejecución diferida`
            : undefined
        }
        businessTimeZone={businessTimeZone}
        value={actions.scheduleAt}
        reason={actions.scheduleReason}
        reasonMode={actions.dispatchReasonMode}
        onReasonChange={actions.setScheduleReason}
        onChange={actions.setScheduleAt}
        onCancel={actions.closeSchedule}
        onSubmit={handleConfirmSchedule}
        isProcessing={actions.isProcessing}
      />

      {/* Diálogo de prórroga de vencimiento Agile */}
      <AgileExpirationExtensionDialog
        isOpen={Boolean(actions.extensionDialog)}
        title={actions.extensionDialog?.title ?? ''}
        businessTimeZone={businessTimeZone}
        expirationAt={actions.extensionAt}
        reason={actions.extensionReason}
        reasonMode={actions.extensionDialog?.reasonMode ?? null}
        onExpirationChange={actions.setExtensionAt}
        onReasonChange={actions.setExtensionReason}
        onCancel={actions.closeExpirationExtension}
        onSubmit={actions.confirmExpirationExtension}
        isProcessing={actions.isProcessing}
      />

      {/* Diálogo de confirmación para Aprobar, Rechazar, Revertir o Reintentar */}
      <AccessChangeTaskActionDialog
        key={`${activeTaskForDialog?.id ?? ''}:${dialogAction ?? ''}`}
        isOpen={Boolean(dialogAction && activeTaskForDialog)}
        action={dialogAction}
        task={activeTaskForDialog}
        dispatchReasonMode={actions.dispatchReasonMode}
        comment={actionComment}
        onCommentChange={setActionComment}
        onCancel={() => {
          setDialogAction(null);
          setActiveTaskForDialog(null);
        }}
        onConfirm={handleConfirmActionDialog}
        isProcessing={actions.isProcessing}
      />
      {retryBatch && <BulkDispatchReasonModal localRetry count={retryBatch.length} mode={actions.dispatchReasonMode}
        title="Reintentar aplicación" submitLabel="Reintentar" onClose={() => setRetryBatch(null)}
        onSubmit={async reason => {
          const results = await actions.retryBatch({ tasks: retryBatch, reason });
          setRetryResults(results);
          setSelectedBatchIds([]);
        }} />}
      {retryResults && <ActionModalLayout open title="Resultado de los reintentos" onClose={() => setRetryResults(null)}
        footer={<Button type="button" onClick={() => setRetryResults(null)}>Cerrar</Button>}>
        <ul className="max-h-[55vh] divide-y overflow-y-auto text-sm text-primary-color">
          {retryResults.map(row => <li key={row.id} className="py-2">
            <strong>{row.result}</strong> · {row.summary}
            <div className="text-xs text-secondary-color">{row.id}</div>
            {row.detail && <p>{row.detail}</p>}
          </li>)}
        </ul>
      </ActionModalLayout>}
      {dispatchBatchIds && <BulkDispatchReasonModal count={dispatchBatchIds.length} mode={actions.dispatchReasonMode}
        title="Aplicar tareas" submitLabel="Aplicar ahora" onClose={() => setDispatchBatchIds(null)}
        onSubmit={async reason => { await actions.applyBatch(dispatchBatchIds, reason); setSelectedBatchIds([]); }} />}
    </div>
  );
};
