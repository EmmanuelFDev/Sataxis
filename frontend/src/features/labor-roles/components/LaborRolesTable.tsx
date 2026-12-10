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
import PillGroup from '@/shared/ui/FilterBar/PillGroup';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import CriticidadIndicator from '@/shared/ui/Pill/CriticidadIndicator';
import { createGovernanceTasksColumn } from '@/shared/ui/GovernedOperationStatusPill';
import { SortableColumnButton } from '@/shared/ui/DataTable/SortableHeader';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import type { GridColDef } from '@mui/x-data-grid';
import { Power } from 'lucide-react';
import { useMemo } from 'react';
import type {
  LaborRoleListItem,
  LaborRoleStatusFilter,
} from '../domain/laborRoleTypes';
import type { useLaborRolesQuery } from '../hooks/useLaborRolesQuery';
import { COMPACT_DATE_COLUMN_PROPS, TableDateCell } from '@/shared/ui/DateCell';

import type { SplitLayoutProps } from '@/shared/ui/SplitLayout/types';
export interface LaborRolesTableActions {
  onView: (row: LaborRoleListItem) => void;
  onEdit?: (row: LaborRoleListItem) => void;
  onToggleStatus?: (row: LaborRoleListItem) => void | Promise<void | boolean>;
  canToggleStatus?: (row: LaborRoleListItem) => boolean;
  onDelete?: (row: LaborRoleListItem) => void | Promise<void | boolean>;
  statusPendingId?: LaborRoleListItem['id'] | null;
  deletePendingId?: LaborRoleListItem['id'] | null;
  deleteReady?: boolean;
}
interface LaborRolesTableProps extends Pick<SplitLayoutProps<LaborRoleListItem>,
  'manager' | 'onSelect' | 'onRowClick' | 'createSlot' | 'editSlot' | 'pageHeader' | 'breadcrumbActionsSlot'>, Partial<Pick<SplitLayoutProps<LaborRoleListItem>, 'getRowId'>> {
  listQuery: ReturnType<typeof useLaborRolesQuery>;
  actions: LaborRolesTableActions;
  canCreate?: boolean;
  getRowId?: SplitLayoutProps<LaborRoleListItem>['getRowId'];
  getItemTitle?: SplitLayoutProps<LaborRoleListItem>['getItemTitle'];
  contextColumns?: GridColDef<LaborRoleListItem>[];
}
export function LaborRolesTable({ listQuery: laborRolesQuery, actions, contextColumns = [],
  manager, onSelect, onRowClick, createSlot, canCreate = Boolean(createSlot), editSlot, pageHeader, breadcrumbActionsSlot, getRowId, getItemTitle }: LaborRolesTableProps) {
  const columns = useMemo<GridColDef<LaborRoleListItem>[]>(
    () => [
      {
        field: 'name',
        headerName: 'Nombre',
        renderHeader: () => <SortableColumnButton label="Nombre" field="name" sort={laborRolesQuery.sort} onSort={laborRolesQuery.changeSort} />,
        flex: 1.5,
        minWidth: 240,
        renderCell: (params) => (
          <CellTextStack primary={params.row.name} secondary={params.row.code} />
        ),
      },
      {
        field: 'criticality',
        headerName: 'Criticidad',
        renderHeader: () => <SortableColumnButton label="Criticidad" field="criticality" sort={laborRolesQuery.sort} onSort={laborRolesQuery.changeSort} />,
        minWidth: 140,
        flex: 1,
        renderCell: (params) => (
          <CriticidadIndicator value={params.row.criticality} />
        ),
      },

      {
        field: 'updatedAt',
        headerName: 'Última modificación',
        ...COMPACT_DATE_COLUMN_PROPS,
        renderCell: (params) => (
          <TableDateCell value={params.row.updatedAt ?? params.row.createdAt} />
        ),
      },
      createGovernanceTasksColumn<LaborRoleListItem>({
        getOperations: row => row.pendingOperations ?? row.governedOperations,
        getDeletionPending: row => row.deletionPending,
        getDeletionTaskId: row => row.deletionTaskId,
      }),
      {
        field: 'status',
        headerName: 'Estado',
        renderHeader: () => <SortableColumnButton label="Estado" field="status" sort={laborRolesQuery.sort} onSort={laborRolesQuery.changeSort} />,
        minWidth: 150,
        flex: 0,
        renderCell: (params) => (
          <StatusIndicatorPill
            value={params.row.status === 'Active' ? 'Activo' : 'Inactivo'}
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
          const statusPending = params.row.deletionPending
            || params.row.modelChangePending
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
                  label="Eliminar"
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
    [actions, laborRolesQuery.changeSort, laborRolesQuery.sort],
  );

  const tableColumns = [...columns.slice(0, -1), ...contextColumns, columns[columns.length - 1]];
  return (
    <SplitLayout<LaborRoleListItem>
      pageHeader={pageHeader}
      breadcrumbActionsSlot={breadcrumbActionsSlot}
      rows={laborRolesQuery.items}
      title="Listado"
      loading={laborRolesQuery.loading}
      columns={tableColumns}
      expandedColumns={tableColumns}
      getRowId={getRowId ?? ((row) => row.id)}
      getItemTitle={getItemTitle ?? (row => row.name)}
      total={laborRolesQuery.total}
      page={laborRolesQuery.page}
      pageSize={laborRolesQuery.pageSize}
      onPageChange={laborRolesQuery.onPageChange}
      manager={manager}
      onSelect={onSelect}
      onRowClick={onRowClick}
      layoutMode="modal"
      modalMinHeight="compact"
      modalHeight="auto"
      modalWidth={"medium"}
      hasTabs
      expandedMaxWidth="wide"
      createAction={canCreate ? { label: 'Crear', tooltip: 'Crear rol laboral' } : undefined}
      entitySingular="rol laboral"
      entityPlural="roles laborales"
      searchSlot={
        <SearchInput
          value={laborRolesQuery.search}
          onSearchChange={laborRolesQuery.setSearch}
          placeholder="Buscar por código, nombre o descripción..."
        />
      }
      filterSlot={
        <PillGroup
          groups={{
            id: 'status',
            options: [
              { label: 'Todos', value: 'all' },
              { label: 'Activos', value: 'Active' },
              { label: 'Inactivos', value: 'Inactive' },
            ],
            value: laborRolesQuery.statusFilter,
            onChange: (value) =>
              laborRolesQuery.setStatusFilter(value as LaborRoleStatusFilter),
          }}
        />
      }
      actionsSlot={
        <RefreshButton
          onRefresh={laborRolesQuery.refresh}
          loading={laborRolesQuery.refreshing}
        />
      }
      showColumnHeaders
      showListHeader={false}
      createSlot={createSlot}
      editSlot={editSlot}
    />
  );
}
