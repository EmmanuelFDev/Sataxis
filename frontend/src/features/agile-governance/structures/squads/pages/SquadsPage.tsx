import { useCatalogPermissions } from '@/features/auth/useCatalogPermissions';
import { useMemo } from 'react';
import { SortableColumnButton } from '@/shared/ui/DataTable/SortableHeader';
import { WRAP_TEXT_COLUMN } from '@/shared/ui/DataTable/wrapTextColumns';
import type { GridColDef } from '@mui/x-data-grid';
import { Network, Power } from 'lucide-react';
import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import { canToggleConfiguredStatus, configuredStatusActionLabel } from '@/shared/status/configuredStatus';
import { useSquadStatusMutation } from '../hooks/useSquadStatusMutation';
import { StatusIndicatorPill } from '@/components/PriorityPill';
import {
  DeleteButton,
  EditButton,
  ViewDetailButton,
} from '@/components/shared/actions/TableActions';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { UserCardIconBadge } from '@/components/svgIcon/svgIcon';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { createGovernanceTasksColumn } from '@/shared/ui/GovernedOperationStatusPill';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { AgileStatusFilter } from '../../../shared/components/AgileStatusFilter';
import { AgileCatalogExportAction } from '../../../shared/components/AgileCatalogExportAction';
import { agileSquadListColumns } from '@/features/reports-catalog/report-columns/agileListColumns';
import { SquadCreate } from '../components/SquadCreate';
import { SquadEdit } from '../components/SquadEdit';
import type { SquadSummary } from '../domain/squad.types';
import { PersonCountCell } from '@/shared/ui/PersonCountCell';
import { useSquadDelete } from '../hooks/useSquadDelete';
import { useSquadsQuery } from '../hooks/useSquadsQuery';
import { DEFAULT_PAGE_SIZE, type PageSizeProps } from '@/shared/pagination';
import { useAgileModalManager } from '../../../shared/hooks/useAgileModalManager';

export function SquadsPage({ pageSize = DEFAULT_PAGE_SIZE }: PageSizeProps) {
  const permissions = useCatalogPermissions('AgileSquad');
  if (!permissions.read) {
    return <PageContainer><p role="status">No tenés permiso para consultar Squads.</p></PageContainer>;
  }
  return <SquadsPageCatalog pageSize={pageSize} permissions={permissions} />;
}

function SquadsPageCatalog({ pageSize, permissions }: {
  pageSize: number;
  permissions: ReturnType<typeof useCatalogPermissions>;
}) {
  const query = useSquadsQuery(pageSize);
  const { manager } = useAgileModalManager<SquadSummary>('squadId', {
    items: query.items,
    ready: !query.loading,
    canEdit: permissions.update || permissions.updateValidity,
    canCreate: permissions.create,
  });
  const statusMutation = useSquadStatusMutation();
  const deletion = useSquadDelete(() => {
    void manager.closeModalReplacing(true);
  });

  const columns = useMemo<GridColDef<SquadSummary>[]>(
    () => [
      {
        field: 'name',
        headerName: 'Nombre',
        renderHeader: () => <SortableColumnButton label="Nombre" field="name" sort={query.sort} onSort={query.changeSort} />,
        flex: 1.25,
        minWidth: 175,
        renderCell: params => (
          <CellTextStack
            primary={params.row.name}
            secondary={params.row.code}
            wrap
          />
        ),
      },
      {
        field: 'parentName',
        headerName: 'Tribe',
        sortable: false,
        flex: 1,
        minWidth: 130,
        renderCell: params => (
          <CellTextStack
            primary={params.row.parentName || '—'}
            primaryClassName="font-normal text-primary-color text-sm"
            wrap
          />
        ),
      },
      {
        field: 'productOwnerName',
        headerName: 'Dueño del Producto',
        headerClassName: WRAP_TEXT_COLUMN.headerClassName,
        renderHeader: () => <SortableColumnButton label="Dueño del Producto" field="productOwnerName" sort={query.sort} onSort={query.changeSort} />,
        flex: 1,
        minWidth: 155,
        renderCell: params => <CellTextStack
          primary={params.row.productOwnerName || 'Sin responsable'}
          primaryClassName="font-normal text-primary-color text-sm truncate"
        />,
      },
      {
        field: 'technicalLeadName',
        headerName: 'Lider técnico',
        renderHeader: () => <SortableColumnButton label="Lider técnico" field="technicalLeadName" sort={query.sort} onSort={query.changeSort} />,
        flex: 1,
        minWidth: 135,
        renderCell: params => <CellTextStack primary={params.row.technicalLeadName || 'Sin responsable'} primaryClassName="font-normal text-primary-color text-sm truncate" />,
      },
      {
        field: 'functionalOwnerName',
        headerName: 'Responsable funcional',
        headerClassName: WRAP_TEXT_COLUMN.headerClassName,
        renderHeader: () => <SortableColumnButton label="Responsable funcional" field="functionalOwnerName" sort={query.sort} onSort={query.changeSort} />,
        flex: 1,
        minWidth: 160,
        renderCell: params => <CellTextStack primary={params.row.functionalOwnerName || 'Sin responsable'} primaryClassName="font-normal text-primary-color text-sm truncate" />,
      },
      {
        field: 'memberCount',
        headerName: 'Identidades vigentes',
        headerClassName: WRAP_TEXT_COLUMN.headerClassName,
        renderHeader: () => <SortableColumnButton label="Identidades vigentes" field="memberCount" sort={query.sort} onSort={query.changeSort} />,
        width: 132,
        renderCell: params => <PersonCountCell count={params.row.memberCount} />,
      },
      createGovernanceTasksColumn<SquadSummary>({ getOperations: row => row.pendingOperations ?? row.governedOperations }),
      {
        field: 'status',
        headerName: 'Estado',
        renderHeader: () => <SortableColumnButton label="Estado" field="status" sort={query.sort} onSort={query.changeSort} />,
        width: 100,
        renderCell: params => (
          <StatusIndicatorPill value={params.row.status} minimal={false} />
        ),
      },
      {
        field: 'actions',
        headerName: '',
        width: 60,
        sortable: false,
        filterable: false,
        renderCell: params => {
          const blocked = params.row.governedOperations.some(
            hasActiveGovernedOperationWork,
          );

          return (
            <TableButtonDropdown
              headerMode="none"
              buttons={[
                <ViewDetailButton
                  key="view"
                  onClick={() => void manager.openView(params.row)}
                />,
                ...((permissions.update || permissions.updateValidity) ? [<EditButton
                  key="edit"
                  disabled={blocked || statusMutation.pendingId === params.row.id}
                  onClick={() => void manager.openEdit(params.row)}
                />] : []),
                ...((configuredStatusActionLabel(params.row.status) === 'Activar' ? permissions.activate : permissions.deactivate) ? [<DropdownListItem
                  key="status"
                  icon={<Power className="h-4 w-4" />}
                  label={configuredStatusActionLabel(params.row.status)}
                  isDisabled={blocked || statusMutation.pendingId !== null || deletion.pendingId === params.row.id
                    || !canToggleConfiguredStatus(params.row.status)}
                  onClick={() => void statusMutation.handleToggle(params.row)}
                />] : []),
                ...((permissions.delete) ? [<DeleteButton
                  key="delete"
                  disabled={blocked || deletion.pendingId === params.row.id || statusMutation.pendingId === params.row.id}
                  onClick={() => {
                    void deletion.handleDelete(params.row);
                  }}
                />] : []),
              ]}
            />
          );
        },
      },
    ],
    [deletion.handleDelete, deletion.pendingId, manager, statusMutation, query.sort, query.changeSort, permissions],
  );

  return (
    <PageContainer>
      <SplitLayout<SquadSummary>
        pageHeader={(
          <PageHeader
            title="Squads"
            description="Administración de equipos ágiles, responsables y vigencia."
            icon={(
              <UserCardIconBadge
                icon={<Network size={20} />}
                textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]"
                bgColor="bg-[#e4eafd]"
              />
            )}
          />
        )}
        breadcrumbActionsSlot={(
          <AgileCatalogExportAction
            reportCode="LIST_AGILE_SQUADS"
            title="Listado de Squads"
            columns={agileSquadListColumns}
            total={query.total}
            loading={query.loading}
            filters={query.reportContext}
          />
        )}
        rows={query.items}
        loading={query.loading}
        columns={columns}
        getRowId={row => row.id}
        getItemTitle={row => row.name}
        total={query.total}
        page={query.page}
        pageSize={query.pageSize}
        onPageChange={query.onPageChange}
        manager={manager}
        createAction={permissions.create ? { label: 'Crear', tooltip: 'Crear Squad' } : undefined}
        layoutMode="modal"
        hasTabs
        modalMinHeight="small"
        modalHeight="auto"
        modalWidth="medium"
        expandedMaxWidth="wide"
        entitySingular="Squad"
        entityPlural="Squads"
        paginationMode="normal"
        searchSlot={(
          <SearchInput
            value={query.search}
            onSearchChange={query.setSearch}
            placeholder="Buscar squads..."
          />
        )}
        filterSlot={(
          <AgileStatusFilter
            value={query.statusFilter}
            onChange={query.setStatusFilter}
          />
        )}
        hasActiveFilters={query.statusFilter !== 'all'}
        onClearFilters={() => {
          query.setSearch('');
          query.setStatusFilter('all');
        }}
        actionsSlot={(
          <RefreshButton
            onRefresh={query.refresh}
            loading={query.refreshing}
          />
        )}
        showColumnHeaders
        showListHeader={false}
        rowHeight="auto"
        createSlot={permissions.create ? (
          <SquadCreate
            onCreated={() => {
              void manager.closeModalReplacing(true);
            }}
            onCancel={() => {
              void manager.closeModal();
            }}
          />
        ) : undefined}
        editSlot={item => (
          <SquadEdit
            key={item.id}
            id={item.id}
            isEditing={manager.isEditing}
            onIsEditingChange={manager.setIsEditing}
            onDelete={permissions.delete ? detail => {
              void deletion.handleDelete(detail);
            } : undefined}
          />
        )}
      />
    </PageContainer>
  );
}

export default SquadsPage;
