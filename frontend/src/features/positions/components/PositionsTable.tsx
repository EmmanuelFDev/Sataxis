import { StatusIndicatorPill } from '@/components/PriorityPill';
import {
  DeleteButton,
  EditButton,
  ViewDetailButton,
} from '@/components/shared/actions/TableActions';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import PillGroup from '@/shared/ui/FilterBar/PillGroup';
import CriticidadIndicator from '@/shared/ui/Pill/CriticidadIndicator';
import { createGovernanceTasksColumn } from '@/shared/ui/GovernedOperationStatusPill';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { SortableColumnButton } from '@/shared/ui/DataTable/SortableHeader';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import type { GridColDef } from '@mui/x-data-grid';
import { Power } from 'lucide-react';
import { useMemo } from 'react';
import { POSITION_STATUS_FILTER_OPTIONS } from '../constants';
import type { PositionListItem } from '../domain/types/positionTypes';
import type { usePositionsQuery } from '../hooks/usePositionsQuery';
import type { PositionStatusFilter } from '../hooks/usePositionsQuery';
import { PositionTableFilters } from './PositionTableFilters';


import type { SplitLayoutProps } from '@/shared/ui/SplitLayout/types';
const POSITION_STATUS_LABELS: Record<string, string> = {
  Active: 'Activo',
  Inactive: 'Inactivo',
  Pending: 'Pendiente',
};

function formatPositionStatus(status?: string): string {
  if (!status) return '';
  return POSITION_STATUS_LABELS[status] ?? status;
}

export interface PositionsTableActions {
  onView: (row: PositionListItem) => void;
  onEdit?: (row: PositionListItem) => void;
  onToggleStatus?: (row: PositionListItem) => void | Promise<void | boolean>;
  canToggleStatus?: (row: PositionListItem) => boolean;
  onDelete?: (row: PositionListItem) => void | Promise<void | boolean>;
  statusPendingId?: PositionListItem['id'] | null;
  deletePendingId?: PositionListItem['id'] | null;
  deleteReady?: boolean;
}
interface PositionsTableProps extends Pick<SplitLayoutProps<PositionListItem>,
  'manager' | 'onSelect' | 'onRowClick' | 'createSlot' | 'editSlot' | 'pageHeader' | 'breadcrumbActionsSlot'>, Partial<Pick<SplitLayoutProps<PositionListItem>, 'getRowId'>> {
  listQuery: ReturnType<typeof usePositionsQuery>;
  actions: PositionsTableActions;
  canCreate?: boolean;
  getRowId?: SplitLayoutProps<PositionListItem>['getRowId'];
  getItemTitle?: SplitLayoutProps<PositionListItem>['getItemTitle'];
  contextColumns?: GridColDef<PositionListItem>[];
  showRelationshipFilters?: boolean;
}
export function PositionsTable({ listQuery: positionsQuery, actions, contextColumns = [],
  manager, onSelect, onRowClick, createSlot, canCreate = Boolean(createSlot), editSlot, pageHeader, breadcrumbActionsSlot, getRowId, getItemTitle,
  showRelationshipFilters = true }: PositionsTableProps) {
  const columns = useMemo<GridColDef<PositionListItem>[]>(
    () => [
      {
        field: 'name',
        headerName: 'Nombre',
        renderHeader: () => <SortableColumnButton label="Nombre" field="name" sort={positionsQuery.sort} onSort={positionsQuery.changeSort} />,
        flex: 1,
        minWidth: 240,
        renderCell: (params) => (
          <CellTextStack primary={params.row.name} secondary={params.row.code} />
        ),
      },
      {
        field: 'criticality',
        headerName: 'Criticidad',
        renderHeader: () => <SortableColumnButton label="Criticidad" field="criticality" sort={positionsQuery.sort} onSort={positionsQuery.changeSort} />,
        flex: 0.9,
        minWidth: 140,
        renderCell: (params) => (
          <CriticidadIndicator value={params.row.criticality} />
        ),
      },
      {
        field: 'responsiblePersonName',
        headerName: 'Responsable',
        minWidth: 170,
        flex: 1,
        sortable: false,
        renderCell: ({ row }) => <span className="text-primary-color text-sm">{row.responsiblePersonName || 'Sin asignar'}</span>,
      },
      createGovernanceTasksColumn<PositionListItem>({
        getOperations: row => row.pendingOperations ?? row.governedOperations,
        getDeletionPending: row => row.deletionPending,
        getDeletionTaskId: row => row.deletionTaskId,
      }),
      {
        field: 'status',
        headerName: 'Estado',
        renderHeader: () => <SortableColumnButton label="Estado" field="status" sort={positionsQuery.sort} onSort={positionsQuery.changeSort} />,
        minWidth: 150,
        flex: 0,
        sortable: false,
        renderCell: (params) => (
          <StatusIndicatorPill
            value={formatPositionStatus(params.row.status)}
            minimal={false}
          />
        ),
      },
      {
        field: 'actions',
        headerName: '',
        minWidth: 100,
        width: 100,
        flex: 0,
        sortable: false,
        filterable: false,
        disableColumnMenu: true,

        renderCell: (params) => {
          const governedWorkActive = params.row.governedOperations.some(
            hasActiveGovernedOperationWork,
          );
          const statusPending = params.row.deletionPending
            || params.row.modelChangePending
            || governedWorkActive
            || actions.statusPendingId === params.row.id
            || actions.deletePendingId === params.row.id;
          const deletePending = !actions.deleteReady || statusPending;

          return (
            <TableButtonDropdown
              headerMode="none"
              buttons={[
                <ViewDetailButton
                  key="view"
                  onClick={() => actions.onView(params.row)}
                />,
                actions.onEdit && <EditButton
                  key="edit"
                  disabled={statusPending}
                  onClick={() => actions.onEdit?.(params.row)}
                />,
                actions.onToggleStatus && (actions.canToggleStatus?.(params.row) ?? true) && <DropdownListItem
                  key="status"
                  icon={<Power className="h-4 w-4" />}
                  label={params.row.status === 'Active' ? 'Desactivar' : 'Activar'}
                  isDisabled={statusPending}
                  onClick={() => void actions.onToggleStatus?.(params.row)}
                />,
                actions.onDelete && <DeleteButton
                  key="delete"

                  disabled={deletePending}
                  isDanger
                  onClick={() => void actions.onDelete?.(params.row)}
                />,
              ]}
            />
          );
        },
      },
    ],
    [actions, positionsQuery.changeSort, positionsQuery.sort],
  );

  const tableColumns = [...columns.slice(0, -1), ...contextColumns, columns[columns.length - 1]];
  return (
    <SplitLayout<PositionListItem>

      pageHeader={pageHeader}
      breadcrumbActionsSlot={breadcrumbActionsSlot}
      rows={positionsQuery.items}
      loading={positionsQuery.loading}
      columns={tableColumns}
      getRowId={getRowId ?? ((row) => row.id)}
      getItemTitle={getItemTitle ?? (row => row.name)}
      total={positionsQuery.total}
      page={positionsQuery.page}
      pageSize={positionsQuery.pageSize}
      onPageChange={positionsQuery.onPageChange}
      manager={manager}
      onSelect={onSelect}
      onRowClick={onRowClick}
      createAction={canCreate ? { label: 'Crear', tooltip: 'Crear posición laboral' } : undefined}
      layoutMode={'modal'}
      modalMinHeight="compact"
      modalHeight="auto"
      modalWidth={"medium"}
      expandedMaxWidth="wide"
      hasTabs
      entitySingular="posición laboral"
      entityPlural="posiciones laborales"
      paginationMode="normal"
      searchSlot={
        <SearchInput
          value={positionsQuery.search}
          onSearchChange={positionsQuery.setSearch}
          placeholder="Buscar por código, nombre o descripción..."
        />
      }
      filterSlot={
        <div className="flex flex-nowrap items-center gap-2">
          <PillGroup
            groups={{
              id: 'status',
              options: [...POSITION_STATUS_FILTER_OPTIONS],
              value: positionsQuery.statusFilter,
              onChange: (value) => positionsQuery.setStatusFilter(
                value as PositionStatusFilter,
              ),
            }}
          />
          {showRelationshipFilters && (
            <PositionTableFilters
              laborRoleId={positionsQuery.laborRoleId}
              organizationUnitId={positionsQuery.organizationUnitId}
              onLaborRoleChange={positionsQuery.setLaborRoleId}
              onOrganizationUnitChange={positionsQuery.setOrganizationUnitId}
            />
          )}
        </div>
      }
      actionsSlot={
        <RefreshButton
          onRefresh={positionsQuery.refresh}
          loading={positionsQuery.refreshing}
        />
      }
      showColumnHeaders
      showListHeader={false}
      createSlot={createSlot}
      editSlot={editSlot}
    />
  );
}
