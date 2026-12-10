import { useCatalogPermissions } from '@/features/auth/useCatalogPermissions';
import { useMemo } from 'react';
import { SortableColumnButton } from '@/shared/ui/DataTable/SortableHeader';
import type { GridColDef } from '@mui/x-data-grid';
import { Network, Power } from 'lucide-react';
import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import { canToggleConfiguredStatus, configuredStatusActionLabel } from '@/shared/status/configuredStatus';
import { useTribeStatusMutation } from '../hooks/useTribeStatusMutation';
import { StatusIndicatorPill } from '@/components/PriorityPill';
import {
  DeleteButton,
  EditButton,
  ViewDetailButton,
} from '@/components/shared/actions/TableActions';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { UserCardIconBadge } from '@/components/svgIcon/svgIcon';
import {
  hasActiveGovernedOperationWork,
} from '@/shared/governed-operations/governedOperationSchema';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { createGovernanceTasksColumn } from '@/shared/ui/GovernedOperationStatusPill';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { AgileStatusFilter } from '../../../shared/components/AgileStatusFilter';
import { AgileCatalogExportAction } from '../../../shared/components/AgileCatalogExportAction';
import { agileTribeListColumns } from '@/features/reports-catalog/report-columns/agileListColumns';
import { TribeCreate } from '../components/TribeCreate';
import { TribeEdit } from '../components/TribeEdit';
import type { TribeSummary } from '../domain/tribe.types';
import { useTribeDelete } from '../hooks/useTribeDelete';
import { useTribesQuery } from '../hooks/useTribesQuery';
import { DEFAULT_PAGE_SIZE, type PageSizeProps } from '@/shared/pagination';
import { PersonCountCell } from '@/shared/ui/PersonCountCell';
import { useAgileModalManager } from '../../../shared/hooks/useAgileModalManager';

export function TribesPage({ pageSize = DEFAULT_PAGE_SIZE }: PageSizeProps) {
  const permissions = useCatalogPermissions('AgileTribe');
  if (!permissions.read) {
    return <PageContainer><p role="status">No tenés permiso para consultar Tribes.</p></PageContainer>;
  }
  return <TribesPageCatalog pageSize={pageSize} permissions={permissions} />;
}

function TribesPageCatalog({ pageSize, permissions }: {
  pageSize: number;
  permissions: ReturnType<typeof useCatalogPermissions>;
}) {
  const query = useTribesQuery(pageSize);
  const { manager } = useAgileModalManager<TribeSummary>('tribeId', {
    items: query.items,
    ready: !query.loading,
    canEdit: permissions.update || permissions.updateValidity,
    canCreate: permissions.create,
  });
  const statusMutation = useTribeStatusMutation();
  const deletion = useTribeDelete(() => {
    void manager.closeModalReplacing(true);
  });

  const columns = useMemo<GridColDef<TribeSummary>[]>(
    () => [
      {
        field: 'name',
        headerName: 'Nombre',
        renderHeader: () => <SortableColumnButton label="Nombre" field="name" sort={query.sort} onSort={query.changeSort} />,
        flex: 1,
        minWidth: 240,
        renderCell: params => (
          <CellTextStack
            primary={params.row.name}
            secondary={params.row.code}
          />
        ),
      },
      {
        field: 'ownerName',
        headerName: 'Responsable',
        renderHeader: () => <SortableColumnButton label="Responsable" field="ownerName" sort={query.sort} onSort={query.changeSort} />,
        flex: 1,
        minWidth: 190,
        renderCell: params => (
          <CellTextStack
            primary={params.row.ownerName || 'Sin responsable'}
            primaryClassName="font-normal text-primary-color text-sm truncate"
            secondary={params.row.ownerName ? params.row.parentName || 'Responsable Asignado' : null}
          />
        ),
      },
      {
        field: 'memberCount',
        headerName: 'Identidades vigentes',
        renderHeader: () => <SortableColumnButton label="Identidades vigentes" field="memberCount" sort={query.sort} onSort={query.changeSort} />,
        flex: 1,
        minWidth: 100,
        renderCell: params => <PersonCountCell count={params.row.memberCount} />,
      },
      createGovernanceTasksColumn<TribeSummary>({ getOperations: row => row.pendingOperations ?? row.governedOperations }),
      {
        field: 'status',
        headerName: 'Estado',
        renderHeader: () => <SortableColumnButton label="Estado" field="status" sort={query.sort} onSort={query.changeSort} />,
        width: 140,
        renderCell: params => (
          <StatusIndicatorPill value={params.row.status} minimal={false} />
        ),
      },
      {
        field: 'actions',
        headerName: '',
        width: 90,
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
      <SplitLayout<TribeSummary>
        pageHeader={(
          <PageHeader
            title="Tribes"
            description="Administración de dominios ágiles, responsables, procesos y vigencia."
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
            reportCode="LIST_AGILE_TRIBES"
            title="Listado de Tribes"
            columns={agileTribeListColumns}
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
        createAction={permissions.create ? { label: 'Crear', tooltip: 'Crear Tribe' } : undefined}
        layoutMode="modal"
        hasTabs
        modalMinHeight="small"
        modalHeight="auto"
        modalWidth="medium"
        expandedMaxWidth="wide"
        entitySingular="Tribe"
        entityPlural="Tribes"
        paginationMode="normal"
        searchSlot={(
          <SearchInput
            value={query.search}
            onSearchChange={query.setSearch}
            placeholder="Buscar tribes..."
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
        createSlot={permissions.create ? (
          <TribeCreate
            onCreated={() => {
              void manager.closeModalReplacing(true);
            }}
            onCancel={() => {
              void manager.closeModal();
            }}
          />
        ) : undefined}
        editSlot={item => (
          <TribeEdit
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

export default TribesPage;
