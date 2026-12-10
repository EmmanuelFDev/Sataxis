import { useResourcePermission } from '@/features/auth/AuthContext';
import { visibleEntityOperations } from '@/shared/governed-operations/governedEntityState';
import { useEffect, useMemo } from 'react';
import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { fetchScheduledQueue } from '../api/scheduledJobsRepository';
import { Link } from 'react-router-dom';
import type { GridColDef } from '@mui/x-data-grid';
import { ExternalLink, Play, Power } from 'lucide-react';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { createGovernanceTasksColumn } from '@/shared/ui/GovernedOperationStatusPill';
import { SortableColumnButton } from '@/shared/ui/DataTable/SortableHeader';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { EditButton, ViewDetailButton } from '@/components/shared/actions/TableActions';
import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import PillGroup from '@/shared/ui/FilterBar/PillGroup';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { COMPACT_DATE_COLUMN_PROPS, TableDateCell } from '@/shared/ui/DateCell/DateCell';
import {
  SplitLayout,
  type SplitLayoutManager,
} from '@/shared/ui/SplitLayout/SplitLayout';
import { DetailPanel } from '@/shared/ui/SplitLayout/DetailPanel';
import { useModalManager } from '@/shared/ui/SplitLayout/useModalManager';
import { useModalSelection } from '@/shared/hooks/useModalSelection';
import { hasActiveGovernedEntityWork } from '@/shared/governed-operations/governedEntityState';
import { deletionPendingOf } from '@/utils/display';
import type { ScheduledQueueItem } from '../domain/scheduledQueue.types';
import {
  processTypeDescription,
  scheduleTypeLabel,
  ScheduledStatusPill,
} from '../domain/scheduledJobPresentation';
import {
  useScheduledQueueQuery,
  scheduledQueueQueryMeta,
  type QueueFilter,
} from '../hooks/useScheduledQueueQuery';
import { useRunScheduledJob } from '../hooks/useRunScheduledJob';
import { useToggleScheduledJob } from '../hooks/useToggleScheduledJob';
import { ScheduledJobEdit } from './ScheduledJobEdit';
import { ScheduledQueueItemDetail } from './ScheduledQueueItemDetail';
import { BreadcrumbActions } from '@/shared/ui/Breadcrumbs/Breadcrumbs';
import { ScheduledJobsPageActions } from './ScheduledJobsPageActions';
import { useScheduledQueueControl } from '../hooks/useScheduledQueueControl';
import { TruncatedTextCell } from '@/shared/ui/TruncatedTextCell/TruncatedTextCell';
import { ScheduledQueueDetailDrawer } from './ScheduledQueueDetailDrawer';
import type { EntityId } from '@/shared/entityId';
import type {
  ScheduledProcessMode,
  ScheduledProcessSelection,
} from '../hooks/useScheduledProcessesRouteSelection';
import { workerOperationNavigation } from '../domain/workerOperationsNavigation';

export interface ScheduledQueueCatalogProps {
  initialPageSize?: number;
  queuePaused?: boolean;
  selection: Extract<ScheduledProcessSelection, { kind: 'queue' }> | null;
  onSelectQueueItem: (
    id: EntityId,
    mode?: ScheduledProcessMode,
    surface?: 'detail' | 'result',
  ) => void;
  onClearSelection: () => void;
}

export function ScheduledQueueCatalog({
  initialPageSize,
  queuePaused = false,
  selection,
  onSelectQueueItem,
  onClearSelection,
}: ScheduledQueueCatalogProps) {
  const modalManager = useModalManager<ScheduledQueueItem>();
  const canRun = useResourcePermission('ScheduledJob.RunManually');
  const canActivate = useResourcePermission('ScheduledJob.Activate');
  const canDeactivate = useResourcePermission('ScheduledJob.Deactivate');
  const canEdit = useResourcePermission('ScheduledJob.UpdateAttributes');
  const canControlQueue = useResourcePermission('ScheduledJob.ControlQueue');
  const queueQuery = useScheduledQueueQuery({ initialPageSize });
  const queueControl = useScheduledQueueControl();
  const { runNow } = useRunScheduledJob();
  const { toggle } = useToggleScheduledJob();
  const selectedQuery = useQuery({
    queryKey: [...DOMAIN_QUERIES.scheduledJobs.keys.queue, 'item', selection?.id],
    queryFn: async ({ signal }) => {
      if (!selection) throw new Error('No hay un elemento de cola seleccionado.');
      const result = await fetchScheduledQueue({ page: 1, pageSize: 1, itemId: selection.id }, signal);
      // Una lectura puntual vacía es ausencia del recurso. Conservar el dato
      // anterior de React Query ante ese error evita desmontar un borrador abierto.
      if (result.items.length === 0) throw new Error('El elemento de cola solicitado ya no está disponible.');
      return result;
    },
    meta: scheduledQueueQueryMeta,
    enabled: Boolean(selection?.id),
  });
  const selectedQueueItem = selectedQuery.data?.items[0] ?? null;

  useModalSelection({
    manager: modalManager,
    id: selection?.surface === 'detail' ? selection.id : null,
    mode: selection?.surface === 'detail' ? selection.mode : null,
    closeWhenUnselected: true,
  });

  useEffect(() => {
    if (
      selection?.surface === 'detail'
      && selectedQueueItem
      && (
        modalManager.selectedItem?.id !== selectedQueueItem.id
        || modalManager.selectedItem?.source !== selectedQueueItem.source
      )
    ) {
      modalManager.setSelectedItem(selectedQueueItem);
    }
  }, [
    modalManager.selectedItem?.id,
    modalManager.selectedItem?.source,
    modalManager.setSelectedItem,
    selectedQueueItem,
    selection?.surface,
  ]);

  const manager: SplitLayoutManager<ScheduledQueueItem> = {
    ...modalManager,
    openView: async (item) => {
      onSelectQueueItem(item.id, 'view', 'detail');
      return true;
    },
    openEdit: async (item) => {
      onSelectQueueItem(item.id, 'edit', 'detail');
      return true;
    },
    openViewById: async (id) => {
      onSelectQueueItem(id, 'view', 'detail');
      return true;
    },
    openEditById: async (id) => {
      onSelectQueueItem(id, 'edit', 'detail');
      return true;
    },
    closeModal: async (force) => {
      if (modalManager.isCreating) return modalManager.closeModal(force);
      onClearSelection();
      return true;
    },
    setSelectedItem: (item) => {
      if (item) onSelectQueueItem(item.id, 'view', 'detail');
      else onClearSelection();
    },
    setSelectedId: (id) => {
      if (id !== null) onSelectQueueItem(id, 'view', 'detail');
      else onClearSelection();
    },
  };

  const columns = useMemo<GridColDef<ScheduledQueueItem>[]>(
    () => [
      {
        field: 'name',
        headerName: 'Proceso',
        renderHeader: () => (
          <SortableColumnButton
            label="Proceso"
            field="name"
            sort={queueQuery.sort}
            onSort={queueQuery.changeSort}
          />
        ),
        flex: 1,
        minWidth: 240,
        renderCell: params => (
          <CellTextStack
            primary={params.row.name || 'Proceso'}
            secondary={processTypeDescription(params.row.module)}
          />
        ),
      },
      {
        field: 'scheduleType',
        headerName: 'Programación',
        renderHeader: () => (
          <SortableColumnButton
            label="Programación"
            field="scheduleType"
            sort={queueQuery.sort}
            onSort={queueQuery.changeSort}
          />
        ),
        minWidth: 160,
        flex: 1,
        renderCell: params => (
          <div className='sharedPill px-0 text-primary-color truncate font-normal' title={params.row.lastResultMessage}>
            {scheduleTypeLabel(params.row.scheduleType)}
          </div>
        ),
      },
      {
        field: 'nextRunAt',
        headerName: 'Próxima ejecución',
        renderHeader: () => (
          <SortableColumnButton
            label="Próxima ejecución"
            field="nextRunAt"
            sort={queueQuery.sort}
            onSort={queueQuery.changeSort}
          />
        ),
        ...COMPACT_DATE_COLUMN_PROPS,
        renderCell: params => <TableDateCell value={params.row.nextRunAt} />,
      },
      {
        field: 'lastRunAt',
        headerName: 'Última ejecución',
        renderHeader: () => (
          <SortableColumnButton
            label="Última ejecución"
            field="lastRunAt"
            sort={queueQuery.sort}
            onSort={queueQuery.changeSort}
          />
        ),
        ...COMPACT_DATE_COLUMN_PROPS,
        renderCell: params => <TableDateCell value={params.row.lastRunAt} />,
      },
      {
        field: 'lastResultMessage',
        headerName: 'Resultado',
        renderHeader: () => <SortableColumnButton label="Resultado" field="lastResultMessage" sort={queueQuery.sort} onSort={queueQuery.changeSort} />,
        minWidth: 180,
        flex: 1,
        renderCell: params => (
          <TruncatedTextCell
            text={params.row.lastResultMessage}
            onViewMore={() => onSelectQueueItem(params.row.id, 'view', 'result')}
          />
        ),
      },

      createGovernanceTasksColumn<ScheduledQueueItem>({
        getOperations: row => visibleEntityOperations(row),
        getDeletionPending: row => row.deletionPending,
      }),
      {
        field: 'status',
        headerName: 'Estado',
        renderHeader: () => (
          <SortableColumnButton
            label="Estado"
            field="status"
            sort={queueQuery.sort}
            onSort={queueQuery.changeSort}
          />
        ),
        minWidth: 120,
        flex: 0,
        renderCell: params => (
          <ScheduledStatusPill status={params.row.status} enabled={params.row.isEnabled} deletionPending={params.row.deletionPending} />
        ),
      },
      {
        field: 'actions',
        headerName: '',
        width: 90,
        filterable: false,
        sortable: false,
        renderCell: params => {
          const row = params.row;
          const isExecutionQueue = row.source === 'ExecutionQueue';
          const isPending = hasActiveGovernedEntityWork(row) || deletionPendingOf(row);

          if (isExecutionQueue) {
            return (
              <div className="flex items-center gap-1">
                <Link
                  {...workerOperationNavigation(row.id)}
                  className="inline-flex items-center gap-1 px-2 py-1 text-xs font-medium rounded text-blue-600 hover:text-blue-700 hover:bg-blue-50 transition-colors"
                  title="Abrir monitor del Worker"
                >
                  <ExternalLink className="size-3.5" />
                  <span>Monitor</span>
                </Link>
                <TableButtonDropdown
                  title="Acciones"
                  buttons={[
                    <ViewDetailButton
                      key="view"
                      label="Ver detalle"
                      onClick={() => onSelectQueueItem(row.id, 'view', 'detail')}
                    />,
                  ]}
                />
              </div>
            );
          }

          return (
            <TableButtonDropdown
              title="Acciones"
              buttons={[
                ...(canRun && row.canConfigureReport !== false ? [<DropdownListItem
                  key="run"
                  icon={<Play className="w-4 h-4 text-inherit" />}
                  label="Ejecutar"
                  isDisabled={queuePaused || isPending || !row.canRunNow || !row.isEnabled}
                  onClick={() => runNow(row.id)}
                />] : []),
                ...((row.isEnabled ? canDeactivate : canActivate && row.canConfigureReport !== false) ? [<DropdownListItem
                  key="toggle"
                  icon={<Power className="w-4 h-4 text-inherit" />}
                  label={row.isEnabled ? 'Desactivar' : 'Activar'}
                  isDisabled={isPending}
                  onClick={() => toggle({ id: row.id, name: row.name, enable: !row.isEnabled })}
                />] : []),
                ...(canEdit && row.canConfigureReport !== false ? [<EditButton
                  key="edit"
                  label="Editar"
                  disabled={isPending}
                  onClick={() => onSelectQueueItem(row.id, 'edit', 'detail')}
                />] : []),
              ]}
            />
          );
        },
      },
    ],
    [queueQuery.sort, queueQuery.changeSort, queuePaused, runNow, toggle, onSelectQueueItem,
      canRun, canActivate, canDeactivate, canEdit],
  );

  return (
    <>
      <SplitLayout<ScheduledQueueItem>
        rows={queueQuery.pagedItems}
        loading={queueQuery.loading}
        columns={columns}
        getRowId={row => `${row.source}:${row.id}`}
        getItemTitle={row => row.name}
        total={queueQuery.total}
        page={queueQuery.page}
        pageSize={queueQuery.pageSize}
        onPageChange={queueQuery.changePage}
        manager={manager}
        hasTabs
        detailHeaderBorder
        layoutMode="modal"
        modalWidth="standard"
        modalHeight="auto"
        entitySingular="elemento de cola"
        entityPlural="elementos de cola"
        paginationMode="normal"
        searchSlot={
          <SearchInput
            value={queueQuery.search}
            onSearchChange={queueQuery.setSearch}
            placeholder="Buscar en la cola operativa..."
          />
        }
        filterSlot={
          <PillGroup
            maxVisible={3}
            groups={{
              id: 'queue-filter',
              options: [
                { label: 'Todos', value: 'all' },
                { label: 'En espera', value: 'waiting' },
                { label: 'En ejecución', value: 'running' },
                { label: 'Pausados', value: 'paused' },
                { label: 'Deshabilitados', value: 'disabled' },
                { label: 'Finalizados', value: 'completed' },
              ],
              value: queueQuery.filter,
              onChange: value => queueQuery.setFilter(value as QueueFilter),
            }}
          />
        }
        actionsSlot={
          <RefreshButton
            onRefresh={queueQuery.refresh}
            loading={queueQuery.isFetching}
          />
        }
        showColumnHeaders
        showListHeader={false}
        editSlot={(_item, isEditing) => {
          if ((queueQuery.isLoading || selectedQuery.isLoading) && !selectedQueueItem) {
            return <DetailPanel.Loading message="Cargando elemento de cola..." />;
          }
          if (!selectedQueueItem) {
            return <DetailPanel.Error message="No se encontró el elemento de cola solicitado." />;
          }
          return selectedQueueItem.source === 'ScheduledJob' ? (
            <ScheduledJobEdit
              key={selectedQueueItem.id}
              id={selectedQueueItem.id}
              isEditing={isEditing}
              onIsEditingChange={next => onSelectQueueItem(selectedQueueItem.id, next ? 'edit' : 'view', 'detail')}
              onClose={() => void manager.closeModal()}
            />
          ) : (
            <ScheduledQueueItemDetail
              key={`${selectedQueueItem.source}:${selectedQueueItem.id}`}
              item={selectedQueueItem}
              onClose={() => void manager.closeModal()}
            />
          );
        }}
      />
      {canControlQueue && <BreadcrumbActions>
        <ScheduledJobsPageActions
          queuePaused={queueControl.isPaused}
          loading={queueControl.isPending}
          onToggleQueue={queueControl.toggleQueue}
        />
      </BreadcrumbActions>}

      <ScheduledQueueDetailDrawer
        item={selection?.surface === 'result' ? selectedQueueItem : null}
        open={selection?.surface === 'result' && Boolean(selectedQueueItem)}
        onClose={onClearSelection}
      />
    </>
  );
}
