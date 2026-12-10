import { visibleEntityOperations } from '@/shared/governed-operations/governedEntityState';
import { WRAP_TEXT_COLUMN } from '@/shared/ui/DataTable/wrapTextColumns';
import { GovernedOperationStatusCell } from '@/shared/ui/GovernedOperationStatusPill/GovernedOperationStatusCell';
import { technicalAccessWorkBlocked, type TechnicalAccessTableItem } from '@/features/catalog/technicalAccessTableTypes';
import type { GridColDef } from '@mui/x-data-grid';
import { Eye, Pencil, Power, Trash2 } from 'lucide-react';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { CriticidadIndicator } from '@/shared/ui/Pill/CriticidadIndicator';
import { SortableColumnButton } from '@/shared/ui/DataTable/SortableHeader';
import { StatusIndicatorPill } from '@/components/PriorityPill';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { PillGroup } from '@/shared/ui/FilterBar/PillGroup';
import { canToggleConfiguredStatus, isActiveConfiguredStatus } from '@/shared/status/configuredStatus';
import { useMemo, type ReactElement } from 'react';
import type { SplitLayoutProps } from '@/shared/ui/SplitLayout/types';
import type { useTechnicalAccessTableQuery } from '../hooks/useTechnicalAccessTableQuery';
import { translateFunctionalAccess } from '../functionalAccessModel';

interface TechnicalAccessTableActions {
  onView: (row: TechnicalAccessTableItem) => void | Promise<unknown>;
  onEdit?: (row: TechnicalAccessTableItem) => void | Promise<unknown>;
  onToggleStatus?: (row: TechnicalAccessTableItem) => void | Promise<unknown>;
  canToggleStatus?: (row: TechnicalAccessTableItem) => boolean;
  onDelete?: (row: TechnicalAccessTableItem) => void | Promise<unknown>;
  busy?: boolean;
  isBlocked?: (row: TechnicalAccessTableItem) => boolean;
}
interface TechnicalAccessTableProps extends Pick<SplitLayoutProps<TechnicalAccessTableItem>, 'manager' | 'createSlot' | 'editSlot' | 'pageHeader' | 'breadcrumbActionsSlot' | 'detailOnly' | 'enableItemNavigation' | 'onSelect' | 'onRowClick'> {
  table: ReturnType<typeof useTechnicalAccessTableQuery>;
  isRole: boolean;
  actions: TechnicalAccessTableActions;
  canCreate?: boolean;
  contextColumns?: GridColDef<TechnicalAccessTableItem>[];
  getRowId?: SplitLayoutProps<TechnicalAccessTableItem>['getRowId'];
  getItemTitle?: SplitLayoutProps<TechnicalAccessTableItem>['getItemTitle'];
}
export function TechnicalAccessTable({ table, isRole, actions, manager, pageHeader, breadcrumbActionsSlot, createSlot, canCreate = Boolean(createSlot), editSlot,
  detailOnly, enableItemNavigation, onSelect, onRowClick, contextColumns = [], getRowId, getItemTitle }: TechnicalAccessTableProps) {
  const title = isRole ? 'Roles Técnicos' : 'Permisos Técnicos';
  const columns = useMemo<GridColDef<TechnicalAccessTableItem>[]>(
    () => [
      {
        field: 'name',
        headerName: 'Nombre',
        renderHeader: () => <SortableColumnButton label="Nombre" field="name" sort={table.sort} onSort={table.changeSort} />,
        flex: 1.5,
        minWidth: 220,
        sortable: false,
        renderCell: ({ row }) => <CellTextStack primary={row.name} secondary={row.materializationMode === 'LogicalContainer'
          ? `${row.code} · Contenedor global` : row.code} />,
      },
      {
        field: 'technicalPlatformName',
        headerName: 'Plataforma',
        renderHeader: () => <SortableColumnButton label={'Plataforma'} field="technicalPlatformName" sort={table.sort} onSort={table.changeSort} />,
        flex: 1,
        minWidth: 130,
        sortable: false,
        renderCell: ({ row }) => <span className="text-sm font-normal text-primary-color truncate">{row.technicalPlatformName || '-'}</span>,
      },
      {
        field: 'applicationName',
        headerName: 'Aplicación',
        renderHeader: () => <SortableColumnButton label={'Aplicación'} field="applicationName" sort={table.sort} onSort={table.changeSort} />,
        flex: 1,
        minWidth: 150,
        sortable: false,
        renderCell: ({ row }) => <span className="text-sm font-normal text-primary-color truncate">{row.applicationName || '-'}</span>,
      },
      {
        field: 'connectorName',
        headerName: 'Conector',
        renderHeader: () => <SortableColumnButton label={'Conector'} field="connectorName" sort={table.sort} onSort={table.changeSort} />,
        flex: 1,
        minWidth: 170,
        sortable: false,
        renderCell: ({ row }) => <span className="text-sm font-normal text-primary-color truncate">{row.connectorName || '-'}</span>,
      },
      {
        field: 'criticality',
        headerName: 'Criticidad',
        renderHeader: () => <SortableColumnButton label={'Criticidad'} field="criticality" sort={table.sort} onSort={table.changeSort} />,
        width: 110,
        sortable: false,
        renderCell: ({ row }) => <CriticidadIndicator value={row.criticality} />,
      },
      {
        ...WRAP_TEXT_COLUMN,
        field: 'governance', headerName: 'Tareas pendientes', minWidth: 235, flex: 1, sortable: false,
        renderHeader: () => <SortableColumnButton label="Tareas pendientes" field="governance" sort={table.sort} onSort={table.changeSort} />,
        renderCell: ({ row }) => <GovernedOperationStatusCell operations={visibleEntityOperations(row)} />,
      },
      {
        field: 'status',
        headerName: 'Estado',
        renderHeader: () => <SortableColumnButton label={'Estado'} field="status" sort={table.sort} onSort={table.changeSort} />,
        width: 110,
        sortable: false,
        renderCell: ({ row }) => <StatusIndicatorPill value={translateFunctionalAccess(row.status)} minimal={false} />,
      },
      {
        field: 'actions',
        headerName: '',
        width: 48,
        sortable: false,
        filterable: false,
        disableColumnMenu: true,
        renderCell: ({ row }) => {
          const busy = Boolean(actions.busy);
          const governed = technicalAccessWorkBlocked(row) || Boolean(actions.isBlocked?.(row));
          return (
            <TableButtonDropdown
              headerMode="none"
              buttons={[
                <DropdownListItem
                  key="view"
                  label="Ver"
                  icon={<Eye size={16} />}
                  onClick={() => void actions.onView(row)}
                />,
                actions.onEdit && <DropdownListItem
                  key="edit"
                  label="Editar"
                  icon={<Pencil size={16} />}
                  isDisabled={busy || governed}
                  onClick={() => void actions.onEdit?.(row)}
                />,
                actions.onToggleStatus && (actions.canToggleStatus?.(row) ?? true) && <DropdownListItem
                  key="status"
                  label={isActiveConfiguredStatus(row.status) ? 'Desactivar' : 'Activar'}
                  icon={<Power size={16} />}
                  isDisabled={busy || governed || !canToggleConfiguredStatus(row.status)}
                  onClick={() => void actions.onToggleStatus?.(row)}
                />,
                actions.onDelete && <DropdownListItem
                  key="delete"
                  label="Eliminar"
                  icon={<Trash2 size={16} />}
                  isDanger
                  isDisabled={busy || governed}
                  onClick={() => void actions.onDelete?.(row)}
                />,
              ].filter((item): item is ReactElement => Boolean(item))}
            />
          );
        },
      },
    ],
    [table.sort, table.changeSort, actions]
  );

  const tableColumns = [...columns.slice(0, -1), ...contextColumns, columns[columns.length - 1]];
  return (
    <SplitLayout<TechnicalAccessTableItem>
      detailOnly={detailOnly}
      enableItemNavigation={enableItemNavigation}
      pageHeader={pageHeader}
      breadcrumbActionsSlot={breadcrumbActionsSlot}
      rows={table.catalog.items}
      columns={tableColumns}
      getRowId={getRowId ?? ((row) => row.id)}
      getItemTitle={getItemTitle ?? (row => row.name)}
      loading={table.catalogLoading}
      total={table.catalog.total}
      page={table.page}
      pageSize={table.pageSize}
      onPageChange={(page, size) => {
        table.setPage(page);
        table.setPageSize(size);
      }}
      manager={manager}
      onSelect={onSelect}
      onRowClick={onRowClick}
      onCloseCreate={() => void manager?.closeModal(true)}
      createAction={canCreate ? {
        label: 'Crear',
        tooltip: isRole ? 'Crear Rol Técnico' : 'Crear Permiso Técnico',
      } : undefined}
      createTitle={isRole ? 'Rol Técnico' : 'Permiso Técnico'}
      layoutMode="modal"
      modalMinHeight={isRole ? 580 : undefined}
      modalHeight={isRole ? 'auto' : 'small'}
      modalWidth="wide"
      expandedMaxWidth="wide"
      hasTabs
      paginationMode="normal"
      showColumnHeaders
      showListHeader={false}
      entitySingular={isRole ? 'Rol Técnico' : 'Permiso Técnico'}
      entityPlural={title}
      searchSlot={
        <SearchInput
          value={table.search}
          onSearchChange={table.setSearch}
          placeholder="Buscar por nombre, código, Aplicación, Plataforma o Conector..."
        />
      }
      filterSlot={
        <PillGroup
          groups={{
            id: 'status',
            options: [
              { label: 'Todos', value: 'All' },
              { label: 'Activos', value: 'Active' },
              { label: 'Inactivos', value: 'Inactive' },
            ],
            value: table.statusFilter,
            onChange: (value) => {
              table.setStatusFilter(value as 'All' | 'Active' | 'Inactive');
              table.setPage(1);
            },
          }}
        />
      }
      actionsSlot={<RefreshButton onRefresh={table.refresh} loading={table.catalogRefreshing} />}
      createSlot={createSlot}
      editSlot={editSlot}
    />
  );
}
