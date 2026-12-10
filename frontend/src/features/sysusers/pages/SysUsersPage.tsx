import { useResourcePermission } from '@/features/auth/AuthContext';
import { visibleEntityOperations } from '@/shared/governed-operations/governedEntityState';
import { useMemo } from 'react';
import type { GridColDef } from '@mui/x-data-grid';
import { Power, ShieldCheck, UserRound } from 'lucide-react';
import { StatusIndicatorPill } from '@/components/PriorityPill';
import { DeleteButton, EditButton, ViewDetailButton } from '@/components/shared/actions/TableActions';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { UserCardIconBadge } from '@/components/svgIcon/svgIcon';
import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { useCatalogModalNavigation } from '@/shared/hooks/useCatalogModalNavigation';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { SortableColumnButton } from '@/shared/ui/DataTable/SortableHeader';
import { PillGroup } from '@/shared/ui/FilterBar/PillGroup';
import { createGovernanceTasksColumn } from '@/shared/ui/GovernedOperationStatusPill';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { useModalManager } from '@/shared/ui/SplitLayout/useModalManager';
import { TableFilters, type TableFilterDefinition } from '@/shared/ui/TableFilters';
import { SysUserCreate } from '../components/SysUserCreate';
import { SysUserEdit } from '../components/SysUserEdit';
import { SysUserAssignedRolesCell } from '../components/SysUserAssignedRolesCell';
import { sysUserTitle } from '../domain/sysUserPresentation';
import type { SysUser } from '../domain/sysUserTypes';
import { useSysUserDelete } from '../hooks/useSysUserDelete';
import { useSysUsersQuery, type SysUserStatusFilter } from '../hooks/useSysUsersQuery';
import { useSysUserStatusMutation } from '../hooks/useSysUserStatusMutation';
import { DEFAULT_PAGE_SIZE, type PageSizeProps } from '@/shared/pagination';
import { CatalogReportExportAction } from '@/features/reports-catalog/components/CatalogReportExportAction';
import { sysUserListColumns } from '@/features/reports-catalog/report-columns/systemSecurityListColumns';

export function SysUsersPage({ pageSize = DEFAULT_PAGE_SIZE }: PageSizeProps = {}) {
  const canRead = useResourcePermission('SysUser.Read');
  return canRead ? <AuthorizedSysUsersPage pageSize={pageSize} /> : <PageContainer><p className="p-4 text-secondary-color">No tenés permiso para consultar los usuarios del sistema.</p></PageContainer>;
}

function AuthorizedSysUsersPage({ pageSize }: { pageSize: number }) {
  const canUpdateAttributes = useResourcePermission('SysUser.UpdateAttributes');
  const canUpdateSystemAssignments = useResourcePermission('SysUser.UpdateSystemAssignments');
  const canUpdateAuthentication = useResourcePermission('SysUser.UpdateAuthentication');
  const canCreate = useResourcePermission('SysUser.Create');
  const canActivate = useResourcePermission('SysUser.Activate');
  const canDeactivate = useResourcePermission('SysUser.Deactivate');
  const canDelete = useResourcePermission('SysUser.Delete');
  const canEdit = canUpdateAttributes || canUpdateSystemAssignments || canUpdateAuthentication;
  const modalManager = useModalManager<SysUser>();
  const query = useSysUsersQuery(pageSize);
  const statusMutation = useSysUserStatusMutation();
  const deletePolicy = useActionExecutionPolicy({ entityType: 'SysUser', operationType: 'Delete' });
  const deletion = useSysUserDelete(deletePolicy.mode, deletePolicy.requiredApprovalCount);
  const {
    selectEntity: selectSysUser,
    clearSelection: clearSysUserSelection,
    manager: navigationManager,
    setEditing: handleEditingChange,
  } = useCatalogModalNavigation('sysUserId', modalManager, canEdit);

  const columns = useMemo<GridColDef<SysUser>[]>(() => [
    {
      field: 'title',
      headerName: 'Usuario',
      renderHeader: () => <SortableColumnButton label="Usuario" field="title" sort={query.sort} onSort={query.changeSort} />,
      minWidth: 260,
      flex: 1.2,
      renderCell: params => (
        <CellTextStack primary={sysUserTitle(params.row)} secondary={params.row.username || 'Sin nombre de usuario'} />
      ),
    },
    {
      field: 'email',
      headerName: 'Correo',
      renderHeader: () => <SortableColumnButton label="Correo" field="email" sort={query.sort} onSort={query.changeSort} />,
      minWidth: 220,
      flex: 1,
    },
    {
      field: 'assignedRoles',
      headerName: 'Roles asignados',
      minWidth: 210,
      flex: 0.9,
      sortable: false,
      filterable: false,
      disableColumnMenu: true,
      renderCell: params => <SysUserAssignedRolesCell roles={params.row.assignedRoles} maxVisible={1} />,
    },
    {
      field: 'userType',
      headerName: 'Tipo',
      renderHeader: () => <SortableColumnButton label="Tipo" field="userType" sort={query.sort} onSort={query.changeSort} />,
      minWidth: 165,
      flex: 0.65,
      renderCell: params => params.row.userType === 'ExternalAd' ? 'Active Directory' : 'Interno',
    },
    createGovernanceTasksColumn<SysUser>({
      getOperations: row => visibleEntityOperations(row),
      getDeletionPending: row => row.deletionPending,
      getDeletionTaskId: row => row.deletionTaskId,
    }),
    {
      field: 'status',
      headerName: 'Estado',
      renderHeader: () => <SortableColumnButton label="Estado" field="status" sort={query.sort} onSort={query.changeSort} />,
      minWidth: 145,
      width: 145,
      renderCell: params => <StatusIndicatorPill value={params.row.isActive ? 'Activo' : 'Inactivo'} minimal={false} />,
    },
    {
      field: 'actions',
      headerName: '',
      width: 92,
      minWidth: 92,
      sortable: false,
      filterable: false,
      disableColumnMenu: true,
      renderCell: params => {
        const governedPending = params.row.deletionPending
          || (params.row.governedOperations ?? []).some(operation => operation.isPending);
        const actionPending = governedPending
          || statusMutation.pendingId === params.row.id
          || deletion.isDeleting;
        return (
          <TableButtonDropdown
            headerMode="none"
            buttons={[
              <ViewDetailButton key="view" onClick={() => selectSysUser(String(params.row.id), 'view')} />,
              ...(canEdit ? [<EditButton key="edit" disabled={governedPending} onClick={() => selectSysUser(String(params.row.id), 'edit')} />] : []),
              ...((params.row.isActive ? canDeactivate : canActivate) ? [<DropdownListItem
                key="status"
                icon={<Power className="h-4 w-4" />}
                label={params.row.isActive ? 'Desactivar' : 'Activar'}
                isDisabled={actionPending}
                onClick={() => void statusMutation.handleToggle(params.row)}
              />] : []),
              ...(canDelete ? [<DeleteButton
                key="delete"
                disabled={!deletePolicy.isReady || actionPending || params.row.isBootstrapUser}
                onClick={() => void deletion.handleDelete(params.row)}
              />] : []),
            ]}
          />
        );
      },
    },
  ], [canEdit, canActivate, canDeactivate, canDelete, deletePolicy.isReady, deletion, query.changeSort, query.sort, selectSysUser, statusMutation]);

  const reportContext = useMemo<Readonly<Record<string, string>>>(() => ({
    search: query.search.trim(),
    status: query.statusFilter === 'all' ? '' : query.statusFilter,
    roleIds: query.selectedRoleIds.join(','),
    sortBy: query.sort?.field ?? 'title',
    sortDir: query.sort?.direction ?? 'asc',
  }), [query.search, query.selectedRoleIds, query.sort?.direction, query.sort?.field, query.statusFilter]);

  return (
    <PageContainer>
      <SplitLayout<SysUser>
        pageHeader={<PageHeader
          title="Usuarios del sistema"
          description="Administración de autenticación, identidades, grupos y roles de acceso a SATAxis."
          icon={<UserCardIconBadge icon={<UserRound size={20} />} textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]" bgColor="bg-[#e4eafd]" />}
        />}
        breadcrumbActionsSlot={
          <CatalogReportExportAction
            reportCode="LIST_SYS_USERS"
            title="Listado de Usuarios del sistema"
            columns={sysUserListColumns}
            total={query.total}
            loading={query.loading}
            filters={reportContext}
          />
        }
        rows={query.items}
        loading={query.loading}
        columns={columns}
        getRowId={row => row.id}
        total={query.total}
        page={query.page}
        pageSize={query.pageSize}
        onPageChange={query.onPageChange}
        manager={navigationManager}
        onSelect={item => {
          if (item) selectSysUser(String(item.id), 'view');
          else clearSysUserSelection();
        }}
        createAction={canCreate ? { label: 'Crear', tooltip: 'Crear usuario del sistema' } : undefined}
        layoutMode="modal"
        modalMinHeight="compact"
        modalHeight="auto"
        modalWidth="wide"
        expandedMaxWidth="wide"
        hasTabs
        createTitle="Usuario del sistema"
        paginationMode="normal"
        searchSlot={<SearchInput
          value={query.search}
          onSearchChange={query.setSearch}
          placeholder="Buscar por usuario, nombre o correo..."
        />}
        filterSlot={(
          <div className="flex flex-nowrap items-center gap-2">
            <PillGroup groups={{
              id: 'sys-user-status',
              options: [
                { label: 'Todos', value: 'all' },
                { label: 'Activos', value: 'active' },
                { label: 'Inactivos', value: 'inactive' },
              ],
              value: query.statusFilter,
              onChange: value => query.setStatusFilter(value as SysUserStatusFilter),
            }} />
            <TableFilters filters={[{
              kind: 'multi-select',
              id: 'assigned-roles',
              label: 'Roles',
              icon: <ShieldCheck />,
              values: query.selectedRoleIds,
              options: query.roleOptions,
              onValuesChange: query.setSelectedRoleIds,
              buscador: true,
              searchValue: query.roleSearch,
              onSearchChange: query.setRoleSearch,
              searchPlaceholder: 'Buscar rol...',
              disabled: query.rolesLoading,
            } satisfies TableFilterDefinition]} />
          </div>
        )}
        actionsSlot={<RefreshButton onRefresh={query.refresh} loading={query.refreshing} />}
        showColumnHeaders
        showListHeader={false}
        createSlot={canCreate ? <SysUserCreate
          onCreated={async () => {
            await query.refreshSilently();
            await modalManager.closeModal(true);
          }}
          onCancel={() => { void modalManager.closeModal(); }}
        /> : undefined}
        editSlot={item => (
          <SysUserEdit
            key={String(modalManager.selectedId ?? item.id)}
            id={modalManager.selectedId ?? item.id}
            isEditing={modalManager.isEditing}
            onIsEditingChange={value => { if (canEdit || !value) handleEditingChange(value); }}
            isDeleting={deletion.isDeleting}
            onSaved={() => query.refreshSilently()}
            onDelete={canDelete && deletePolicy.isReady ? async current => {
              if (await deletion.handleDelete(current)) {
                await modalManager.closeModal(true);
                clearSysUserSelection();
              }
            } : undefined}
          />
        )}
      />
    </PageContainer>
  );
}
