import { useCatalogPermissions } from '@/features/auth/useCatalogPermissions';
import { useMemo } from 'react';
import { SortableColumnButton } from '@/shared/ui/DataTable/SortableHeader';
import type { GridColDef } from '@mui/x-data-grid';
import { BadgeCheck, Power } from 'lucide-react';
import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import { canToggleConfiguredStatus, configuredStatusActionLabel } from '@/shared/status/configuredStatus';
import { UserCardIconBadge } from '@/components/svgIcon/svgIcon';
import { StatusIndicatorPill } from '@/components/PriorityPill';
import { DeleteButton, EditButton, ViewDetailButton } from '@/components/shared/actions/TableActions';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { createGovernanceTasksColumn } from '@/shared/ui/GovernedOperationStatusPill';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { AgileRoleCreate } from '../components/AgileRoleCreate';
import { AgileRoleEdit } from '../components/AgileRoleEdit';
import { useAgileRolesQuery } from '../hooks/useAgileRolesQuery';
import { ConfigurationCountCell } from '@/shared/ui/ConfigurationCountCell';
import { PersonCountCell } from '@/shared/ui/PersonCountCell';
import { useAgileRoleDelete } from '../hooks/useAgileRoleDelete';
import { useAgileRoleStatusMutation } from '../hooks/useAgileRoleStatusMutation';
import type { AgileRoleSummary } from '../domain/agileRole.types';
import { AgileStatusFilter } from '../../shared/components/AgileStatusFilter';
import { AgileCatalogExportAction } from '../../shared/components/AgileCatalogExportAction';
import { agileRoleListColumns } from '@/features/reports-catalog/report-columns/agileListColumns';
import { useAgileModalManager } from '../../shared/hooks/useAgileModalManager';

export function AgileRolesPage({ pageSize = 10 }: { pageSize?: number } = {}) {
  const permissions = useCatalogPermissions('AgileRole');
  if (!permissions.read) {
    return <PageContainer><p role="status">No tenés permiso para consultar Roles Agile.</p></PageContainer>;
  }
  return <AgileRolesPageCatalog pageSize={pageSize} permissions={permissions} />;
}

function AgileRolesPageCatalog({ pageSize, permissions }: {
  pageSize: number;
  permissions: ReturnType<typeof useCatalogPermissions>;
}) {
  const query = useAgileRolesQuery(pageSize);
  const { manager } = useAgileModalManager<AgileRoleSummary>('agileRoleId', {
    items: query.items,
    ready: !query.loading,
    canEdit: permissions.update,
    canCreate: permissions.create,
  });
  const statusMutation = useAgileRoleStatusMutation();
  const deletion = useAgileRoleDelete(() => {
    void manager.closeModalReplacing(true);
  });
  const columns = useMemo<GridColDef<AgileRoleSummary>[]>(() => [
    {
      field: 'name',
      headerName: 'Nombre',
      renderHeader: () => <SortableColumnButton label="Nombre" field="name" sort={query.sort} onSort={query.changeSort} />,
      flex: 1,
      minWidth: 240,
      renderCell: params => (
        <CellTextStack primary={params.row.name} secondary={params.row.code} />
      ),
    },
    {
      field: 'structureConfigurationCount',
      headerName: 'Configuraciones',
      renderHeader: () => <SortableColumnButton label="Configuraciones" field="structureConfigurationCount" sort={query.sort} onSort={query.changeSort} />,
      flex: 1,
      minWidth: 170,
      renderCell: params => (
        <ConfigurationCountCell count={params.row.structureConfigurationCount} />
      ),
    },
    {
      field: 'assignedPeople',
      headerName: 'Identidades vigentes',
      renderHeader: () => <SortableColumnButton label="Identidades vigentes" field="assignedPeople" sort={query.sort} onSort={query.changeSort} />,
      flex: 1,
      minWidth: 160,
      renderCell: params => <PersonCountCell count={params.row.assignedPeople} />,
    },
    createGovernanceTasksColumn<AgileRoleSummary>({ getOperations: row => row.pendingOperations ?? row.governedOperations }),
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
      field: 'actions', headerName: '', width: 90, sortable: false, filterable: false,
      renderCell: params => {
        const blocked = params.row.governedOperations.some(hasActiveGovernedOperationWork);
        return <TableButtonDropdown headerMode="none" buttons={[
          <ViewDetailButton key="view" onClick={() => void manager.openView(params.row)} />,
          ...((permissions.update) ? [<EditButton key="edit" disabled={blocked || statusMutation.pendingId === params.row.id} onClick={() => void manager.openEdit(params.row)} />] : []),
          ...((configuredStatusActionLabel(params.row.status) === 'Activar' ? permissions.activate : permissions.deactivate) ? [<DropdownListItem
            key="status"
            icon={<Power className="h-4 w-4" />}
            label={configuredStatusActionLabel(params.row.status)}
            isDisabled={blocked || statusMutation.pendingId !== null || deletion.pendingId === params.row.id
              || !canToggleConfiguredStatus(params.row.status)}
            onClick={() => void statusMutation.handleToggle(params.row)}
          />] : []),
          ...((permissions.delete) ? [<DeleteButton key="delete" disabled={blocked || deletion.pendingId === params.row.id || statusMutation.pendingId === params.row.id} onClick={() => void deletion.handleDelete(params.row)} />] : []),
        ]} />;
      },
    },
  ], [deletion, manager, statusMutation, query.sort, query.changeSort, permissions]);

  return (
    <PageContainer>
      <SplitLayout<AgileRoleSummary>
        pageHeader={<PageHeader
          title="Roles Agile"
          description="Catálogo de responsabilidades ágiles reutilizables en la estructura."
          icon={<UserCardIconBadge icon={<BadgeCheck size={20} />} textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]" bgColor="bg-[#e4eafd]" />}
        />}
        breadcrumbActionsSlot={(
          <AgileCatalogExportAction
            reportCode="LIST_AGILE_ROLES"
            title="Listado de Roles Agile"
            columns={agileRoleListColumns}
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
        createAction={permissions.create ? { label: 'Crear', tooltip: 'Crear Rol Agile' } : undefined}
        layoutMode="modal"
        hasTabs
        modalMinHeight="small"
        modalHeight="auto"
        modalWidth="medium"
        expandedMaxWidth="wide"
        entitySingular="Rol Agile"
        entityPlural="Roles Agile"
        paginationMode="normal"
        searchSlot={<SearchInput value={query.search} onSearchChange={query.setSearch} placeholder="Buscar Roles Agile..." />}
        filterSlot={<AgileStatusFilter value={query.statusFilter} onChange={query.setStatusFilter} />}
        hasActiveFilters={query.statusFilter !== 'all'}
        onClearFilters={() => {
          query.setSearch('');
          query.setStatusFilter('all');
        }}
        actionsSlot={<RefreshButton onRefresh={query.refresh} loading={query.refreshing} />}
        showColumnHeaders
        showListHeader={false}
        createSlot={permissions.create || manager.isCreating ? <AgileRoleCreate onCreated={() => void manager.closeModalReplacing(true)} onCancel={() => void manager.closeModal()} /> : undefined}
        editSlot={item => (
          <AgileRoleEdit
            key={item.id}
            id={item.id}
            isEditing={manager.isEditing}
            onIsEditingChange={manager.setIsEditing}
            onDelete={permissions.delete ? role => void deletion.handleDelete(role) : undefined}
          />
        )}
      />
    </PageContainer>
  );
}

export default AgileRolesPage;
