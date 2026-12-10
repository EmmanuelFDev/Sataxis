import { useResourcePermission } from '@/features/auth/AuthContext';
import { visibleEntityOperations } from '@/shared/governed-operations/governedEntityState';
import { useEffect, useMemo } from 'react';
import type { GridColDef } from '@mui/x-data-grid';
import { Play, Power, ScrollText } from 'lucide-react';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { createGovernanceTasksColumn } from '@/shared/ui/GovernedOperationStatusPill';
import { SortableColumnButton } from '@/shared/ui/DataTable/SortableHeader';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { DeleteButton, EditButton } from '@/components/shared/actions/TableActions';
import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import PillGroup from '@/shared/ui/FilterBar/PillGroup';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { COMPACT_DATE_COLUMN_PROPS, TableDateCell } from '@/shared/ui/DateCell/DateCell';
import {
  SplitLayout,
  type SplitLayoutManager,
} from '@/shared/ui/SplitLayout/SplitLayout';
import { useModalManager } from '@/shared/ui/SplitLayout/useModalManager';
import { useModalSelection } from '@/shared/hooks/useModalSelection';
import { hasActiveGovernedEntityWork } from '@/shared/governed-operations/governedEntityState';
import { deletionPendingOf } from '@/utils/display';
import type { EntityId } from '@/shared/entityId';
import type { ScheduledJob } from '../domain/scheduledJob.types';
import {
  definitionFor,
  ScheduledStatusPill,
} from '../domain/scheduledJobPresentation';
import {
  useScheduledJobsQuery,
  type ScheduledJobsFilter,
} from '../hooks/useScheduledJobsQuery';
import { useRunScheduledJob } from '../hooks/useRunScheduledJob';
import { useToggleScheduledJob } from '../hooks/useToggleScheduledJob';
import { useDeleteScheduledJob } from '../hooks/useDeleteScheduledJob';
import { useScheduledJobQuery } from '../hooks/useScheduledJobQuery';
import type {
  ScheduledProcessMode,
  ScheduledProcessSelection,
  ScheduledProcessSurface,
} from '../hooks/useScheduledProcessesRouteSelection';
import { ScheduledJobCreate } from './ScheduledJobCreate';
import { ScheduledJobEdit } from './ScheduledJobEdit';
import { ScheduledRunHistoryModal } from './ScheduledRunHistoryModal';
import { ScheduleCell } from './ScheduleCell';
import { ScheduledJobDetailDrawer } from './ScheduledJobDetailDrawer';
import { TruncatedTextCell } from '@/shared/ui/TruncatedTextCell/TruncatedTextCell';

export interface ScheduledJobsCatalogProps {
  initialPageSize?: number;
  queuePaused?: boolean;
  selection: Extract<ScheduledProcessSelection, { kind: 'job' }> | null;
  onSelectJob: (
    id: EntityId,
    mode?: ScheduledProcessMode,
    surface?: ScheduledProcessSurface,
  ) => void;
  onClearSelection: () => void;
}

export function ScheduledJobsCatalog({
  initialPageSize,
  queuePaused = false,
  selection,
  onSelectJob,
  onClearSelection,
}: ScheduledJobsCatalogProps) {
  const modalManager = useModalManager<ScheduledJob>();
  const canRun = useResourcePermission('ScheduledJob.RunManually');
  const canActivate = useResourcePermission('ScheduledJob.Activate');
  const canDeactivate = useResourcePermission('ScheduledJob.Deactivate');
  const canEdit = useResourcePermission('ScheduledJob.UpdateAttributes');
  const canCreate = useResourcePermission('ScheduledJob.Create');
  const canDelete = useResourcePermission('ScheduledJob.Delete');
  const jobsQuery = useScheduledJobsQuery({ initialPageSize });
  const { toggle } = useToggleScheduledJob();
  const { deleteProcess } = useDeleteScheduledJob();
  const selectedJobQuery = useScheduledJobQuery(selection?.id);
  const selectedJob = jobsQuery.items.find(item => item.id === selection?.id)
    ?? selectedJobQuery.job;

  useModalSelection({
    manager: modalManager,
    id: selection?.surface === 'detail' ? selection.id : null,
    mode: selection?.surface === 'detail' ? selection.mode : null,
    closeWhenUnselected: true,
  });

  useEffect(() => {
    if (
      selection?.surface === 'detail'
      && selectedJob
      && modalManager.selectedItem?.id !== selectedJob.id
    ) {
      modalManager.setSelectedItem(selectedJob);
    }
  }, [
    modalManager.selectedItem?.id,
    modalManager.setSelectedItem,
    selectedJob,
    selection?.surface,
  ]);

  const manager: SplitLayoutManager<ScheduledJob> = {
    ...modalManager,
    openView: async (job) => {
      onSelectJob(job.id, 'view', 'detail');
      return true;
    },
    openEdit: async (job) => {
      onSelectJob(job.id, 'edit', 'detail');
      return true;
    },
    openViewById: async (id) => {
      onSelectJob(id, 'view', 'detail');
      return true;
    },
    openEditById: async (id) => {
      onSelectJob(id, 'edit', 'detail');
      return true;
    },
    closeModal: async (force) => {
      if (modalManager.isCreating) return modalManager.closeModal(force);
      onClearSelection();
      return true;
    },
    setSelectedItem: (job) => {
      if (job) onSelectJob(job.id, 'view', 'detail');
      else onClearSelection();
    },
    setSelectedId: (id) => {
      if (id !== null) onSelectJob(id, 'view', 'detail');
      else onClearSelection();
    },
  };

  const { runNow } = useRunScheduledJob({
    onRunSuccess: id => {
      onSelectJob(id, 'view', 'history');
    },
  });

  const columns = useMemo<GridColDef<ScheduledJob>[]>(
    () => [
      {
        field: 'name',
        headerName: 'Proceso',
        renderHeader: () => (
          <SortableColumnButton
            label="Proceso"
            field="name"
            sort={jobsQuery.sort}
            onSort={jobsQuery.changeSort}
          />
        ),
        flex: 1,
        minWidth: 240,
        renderCell: params => (
          <CellTextStack
            primary={params.row.name || definitionFor(params.row).nombre}
            secondary={definitionFor(params.row).descripcion}
          />
        ),
      },
      /*   {
          field: 'module',
          headerName: 'Módulo',
          renderHeader: () => (
            <SortableColumnButton
              label="Módulo"
              field="module"
              sort={jobsQuery.sort}
              onSort={jobsQuery.changeSort}
            />
          ),
          minWidth: 150,
          flex: 1,
          renderCell: params => <>
            <div className='sharedPill px-0 text-primary-color truncate font-normal' title={params.row.lastResultMessage}>
              {definitionFor(params.row).modulo}
            </div></>,
        }, */
      {
        field: 'scheduleType',
        headerName: 'Programación',
        renderHeader: () => (
          <SortableColumnButton
            label="Programación"
            field="scheduleType"
            sort={jobsQuery.sort}
            onSort={jobsQuery.changeSort}
          />
        ),
        flex: 1,
        minWidth: 160,
        renderCell: params => <ScheduleCell row={params.row} />,
      },
      {
        field: 'nextRunAt',
        headerName: 'Próxima ejecución',
        renderHeader: () => (
          <SortableColumnButton
            label="Próxima ejecución"
            field="nextRunAt"
            sort={jobsQuery.sort}
            onSort={jobsQuery.changeSort}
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
            sort={jobsQuery.sort}
            onSort={jobsQuery.changeSort}
          />
        ),
        ...COMPACT_DATE_COLUMN_PROPS,
        renderCell: params => <TableDateCell value={params.row.lastRunAt} />,
      },
      {
        field: 'lastResultMessage',
        headerName: 'Resultado',
        renderHeader: () => <SortableColumnButton label="Resultado" field="lastResultMessage" sort={jobsQuery.sort} onSort={jobsQuery.changeSort} />,
        minWidth: 180,
        flex: 1,
        renderCell: params => (
          <TruncatedTextCell
            text={params.row.lastResultMessage}
            onViewMore={() => onSelectJob(params.row.id, 'view', 'result')}
          />
        ),
      },
      createGovernanceTasksColumn<ScheduledJob>({
        getOperations: row => visibleEntityOperations(row),
        getDeletionPending: row => row.deletionPending,
        getDeletionTaskId: row => row.deletionTaskId,
      }),
      {
        field: 'status',
        headerName: 'Estado',
        renderHeader: () => (
          <SortableColumnButton
            label="Estado"
            field="status"
            sort={jobsQuery.sort}
            onSort={jobsQuery.changeSort}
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
          const isPending = hasActiveGovernedEntityWork(row) || deletionPendingOf(row);

          return (
            <TableButtonDropdown
              buttons={[
                ...(canRun ? [<DropdownListItem
                  key="run"
                  icon={<Play className="w-4 h-4 text-inherit" />}
                  label="Ejecutar"
                  isDisabled={queuePaused || isPending || !row.isEnabled}
                  onClick={() => {
                    onSelectJob(row.id, 'view', 'history');
                    runNow(row.id);
                  }}
                />] : []),
                ...((row.isEnabled ? canDeactivate : canActivate) ? [<DropdownListItem
                  key="toggle"
                  icon={<Power className="w-4 h-4 text-inherit" />}
                  label={row.isEnabled ? 'Desactivar' : 'Activar'}
                  isDisabled={isPending}
                  onClick={() => toggle({ id: row.id, name: row.name, enable: !row.isEnabled })}
                />] : []),
                ...(canEdit ? [<EditButton
                  key="edit"
                  label="Editar"
                  disabled={isPending}
                  onClick={() => onSelectJob(row.id, 'edit', 'detail')}
                />] : []),
                <DropdownListItem
                  key="history"
                  icon={<ScrollText className="w-4 h-4 text-inherit" />}
                  label="Abrir bitácora"
                  onClick={() => onSelectJob(row.id, 'view', 'history')}
                />,
                ...(canDelete ? [<DeleteButton
                  key="delete"
                  label="Eliminar"
                  disabled={isPending}
                  onClick={() => void deleteProcess(row)}
                />] : []),
              ]}
            />
          );
        },
      },
    ],
    [jobsQuery.sort, jobsQuery.changeSort, queuePaused, runNow, toggle, deleteProcess, onSelectJob,
      canRun, canActivate, canDeactivate, canEdit, canDelete],
  );

  return (
    <>
      <SplitLayout<ScheduledJob>
        rows={jobsQuery.items}
        loading={jobsQuery.loading}
        columns={columns}
        getRowId={row => row.id}
        getItemTitle={row => row.name}
        total={jobsQuery.total}
        page={jobsQuery.page}
        pageSize={jobsQuery.pageSize}
        onPageChange={jobsQuery.changePage}
        manager={manager}
        hasTabs
        detailHeaderBorder
        layoutMode="modal"
        modalWidth="standard"
        modalHeight="auto"
        createTitle="Sincronización de Conector"
        entitySingular="proceso programado"
        entityPlural="procesos programados"
        paginationMode="normal"
        createAction={{
          label: 'Crear',
          tooltip: 'Nueva sincronización',
        }}
        searchSlot={
          <SearchInput
            value={jobsQuery.search}
            onSearchChange={jobsQuery.setSearch}
            placeholder="Buscar por nombre o código..."
          />
        }
        filterSlot={
          <PillGroup
            maxVisible={3}
            groups={{
              id: 'scheduled-jobs-filter',
              options: [
                { label: 'Todos', value: 'all' },
                { label: 'En espera', value: 'waiting' },
                { label: 'En ejecución', value: 'running' },
                { label: 'Pausados', value: 'paused' },
                { label: 'Deshabilitados', value: 'disabled' },
                { label: 'Finalizados', value: 'completed' },
              ],
              value: jobsQuery.filter,
              onChange: value => jobsQuery.setFilter(value as ScheduledJobsFilter),
            }}
          />
        }
        actionsSlot={
          <RefreshButton
            onRefresh={jobsQuery.refresh}
            loading={jobsQuery.isFetching}
          />
        }
        showColumnHeaders
        showListHeader={false}
        createSlot={canCreate && (
          <ScheduledJobCreate
            onClose={() => void modalManager.closeModal()}
          />
        )}
        editSlot={(item, isEditing) => (
          <ScheduledJobEdit
            key={item.id}
            id={item.id}
            isEditing={isEditing}
            onIsEditingChange={next => onSelectJob(item.id, next ? 'edit' : 'view', 'detail')}
            onClose={() => void manager.closeModal()}
          />
        )}
      />

      {selection?.surface === 'history' && (
        <ScheduledRunHistoryModal
          open
          jobId={selection.id}
          title={selectedJob?.name}
          onClose={onClearSelection}
        />
      )}

      <ScheduledJobDetailDrawer
        job={selection?.surface === 'result' ? selectedJob : null}
        open={selection?.surface === 'result' && Boolean(selectedJob)}
        onClose={onClearSelection}
        onOpenHistory={job => onSelectJob(job.id, 'view', 'history')}
      />
    </>
  );
}
