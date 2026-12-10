import { useResourcePermission } from '@/features/auth/AuthContext';
import { visibleEntityOperations } from '@/shared/governed-operations/governedEntityState';
import { useMemo } from 'react';
import type { GridColDef } from '@mui/x-data-grid';
import { Power, ShieldCheck } from 'lucide-react';
import { StatusIndicatorPill } from '@/components/PriorityPill';
import { DeleteButton, EditButton, ViewDetailButton } from '@/components/shared/actions/TableActions';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { UserCardIconBadge } from '@/components/svgIcon/svgIcon';
import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { useCatalogModalNavigation } from '@/shared/hooks/useCatalogModalNavigation';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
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
import { SysRoleCreate } from '../components/SysRoleCreate';
import { SysRoleEdit } from '../components/SysRoleEdit';
import { useSysRoleDelete } from '../hooks/useSysRoleDelete';
import { useSysRolesQuery, type SysRoleStatusFilter } from '../hooks/useSysRolesQuery';
import { useSysRoleStatusMutation } from '../hooks/useSysRoleStatusMutation';
import type { SysRoleRow } from '../sysRolesModel';
import { DEFAULT_PAGE_SIZE, type PageSizeProps } from '@/shared/pagination';
import { CatalogReportExportAction } from '@/features/reports-catalog/components/CatalogReportExportAction';
import { sysRoleListColumns } from '@/features/reports-catalog/report-columns/systemSecurityListColumns';

function assignmentSummary(item: SysRoleRow) {
  const users = item.directUserCount === 1 ? '1 usuario' : `${item.directUserCount} usuarios`;
  const groups = item.groupCount === 1 ? '1 grupo' : `${item.groupCount} grupos`;
  return { users, groups };
}

export function SysRolesPage({ pageSize = DEFAULT_PAGE_SIZE }: PageSizeProps = {}) {
  const canRead = useResourcePermission('SysRole.Read');
  return canRead ? <AuthorizedSysRolesPage pageSize={pageSize} /> : <PageContainer><p className="p-4 text-secondary-color">No tenés permiso para consultar los roles del sistema.</p></PageContainer>;
}

function AuthorizedSysRolesPage({ pageSize }: { pageSize: number }) {
  const canUpdateAttributes = useResourcePermission('SysRole.UpdateAttributes');
  const canUpdateSystemPermissions = useResourcePermission('SysRole.UpdateSystemPermissions');
  const canUpdateSystemGroups = useResourcePermission('SysGroup.UpdateSystemRoles');
  const canUpdateSystemUsers = useResourcePermission('SysUser.UpdateSystemAssignments');
  const canCreate = useResourcePermission('SysRole.Create');
  const canActivate = useResourcePermission('SysRole.Activate');
  const canDeactivate = useResourcePermission('SysRole.Deactivate');
  const canDelete = useResourcePermission('SysRole.Delete');
  const canEdit = canUpdateAttributes || canUpdateSystemPermissions || canUpdateSystemGroups || canUpdateSystemUsers;
  const modalManager = useModalManager<SysRoleRow>();
  const query = useSysRolesQuery(pageSize);
  const statusMutation = useSysRoleStatusMutation();
  const deletePolicy = useActionExecutionPolicy({ entityType: 'SysRole', operationType: 'Delete' });
  const deletion = useSysRoleDelete(deletePolicy.mode, deletePolicy.requiredApprovalCount);
  const {
    selectEntity: selectSysRole,
    clearSelection: clearSysRoleSelection,
    manager: navigationManager,
    setEditing: handleEditingChange,
  } = useCatalogModalNavigation('sysRoleId', modalManager, canEdit);

  const columns = useMemo<GridColDef<SysRoleRow>[]>(() => [
    {
      field: 'name',
      headerName: 'Rol de acceso',
      renderHeader: () => <SortableColumnButton label="Rol de acceso" field="name" sort={query.sort} onSort={query.changeSort} />,
      minWidth: 280,
      flex: 1.25,
      renderCell: params => <CellTextStack primary={params.row.name || params.row.code} secondary={params.row.code} />,
    },
    {
      field: 'type',
      headerName: 'Tipo',
      minWidth: 150,
      flex: 0.55,
      sortable: false,
      renderCell: params => params.row.isSystemRole ? 'Sistema' : 'Personalizado',
    },
    {
      field: 'assignments',
      headerName: 'Asignaciones',
      minWidth: 190,
      flex: 0.75,
      sortable: false,
      renderCell: params => {
        const summary = assignmentSummary(params.row);
        return <CellTextStack primary={summary.users} secondary={summary.groups} />;
      },
    },
    createGovernanceTasksColumn<SysRoleRow>({
      getOperations: row => visibleEntityOperations(row),
      getDeletionPending: row => row.deletionPending,
      getDeletionTaskId: row => row.deletionTaskId,
    }),
    {
      field: 'status',
      headerName: 'Estado',
      renderHeader: () => <SortableColumnButton label="Estado" field="status" sort={query.sort} onSort={query.changeSort} />,
      width: 145,
      minWidth: 145,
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
          || (params.row.governedOperations ?? []).some(hasActiveGovernedOperationWork);
        const actionPending = governedPending
          || statusMutation.pendingId === params.row.id
          || deletion.isDeleting;
        const protectedActiveRole = params.row.code.toUpperCase() === 'SUPER_ADMIN' && params.row.isActive;
        return (
          <TableButtonDropdown
            headerMode="none"
            buttons={[
              <ViewDetailButton key="view" onClick={() => selectSysRole(String(params.row.id), 'view')} />,
              ...(canEdit ? [<EditButton key="edit" disabled={governedPending} onClick={() => selectSysRole(String(params.row.id), 'edit')} />] : []),
              ...((params.row.isActive ? canDeactivate : canActivate) ? [<DropdownListItem
                key="status"
                icon={<Power className="h-4 w-4" />}
                label={params.row.isActive ? 'Desactivar' : 'Activar'}
                isDisabled={actionPending || protectedActiveRole}
                onClick={() => void statusMutation.handleToggle(params.row)}
              />] : []),
              ...(canDelete ? [<DeleteButton key="delete" disabled={!deletePolicy.isReady || actionPending || params.row.isSystemRole} onClick={() => void deletion.handleDelete(params.row)} />] : []),
            ]}
          />
        );
      },
    },
  ], [canEdit, canActivate, canDeactivate, canDelete, deletePolicy.isReady, deletion, query.changeSort, query.sort, selectSysRole, statusMutation]);

  const reportContext = useMemo<Readonly<Record<string, string>>>(() => ({
    search: query.search.trim(),
    status: query.statusFilter === 'all' ? '' : query.statusFilter,
    sortBy: query.sort?.field ?? 'name',
    sortDir: query.sort?.direction ?? 'asc',
  }), [query.search, query.sort?.direction, query.sort?.field, query.statusFilter]);

  return (
    <PageContainer>
      <SplitLayout<SysRoleRow>
        pageHeader={<PageHeader
          title="Roles de acceso del sistema"
          description="Definición de roles y de las acciones que pueden realizar sobre cada recurso de SATAxis."
          icon={<UserCardIconBadge icon={<ShieldCheck size={20} />} textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]" bgColor="bg-[#e4eafd]" />}
        />}
        breadcrumbActionsSlot={
          <CatalogReportExportAction
            reportCode="LIST_SYS_ROLES"
            title="Listado de Roles de acceso del sistema"
            columns={sysRoleListColumns}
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
          if (item) selectSysRole(String(item.id), 'view');
          else clearSysRoleSelection();
        }}
        createAction={canCreate ? { label: 'Crear', tooltip: 'Crear rol de acceso' } : undefined}
        layoutMode="modal"
        modalHeight="compact"
        modalWidth="wide"
        expandedMaxWidth="wide"
        hasTabs
        createTitle="Rol de acceso"
        paginationMode="normal"
        searchSlot={<SearchInput value={query.search} onSearchChange={query.setSearch} placeholder="Buscar por nombre o código..." />}
        filterSlot={<PillGroup groups={{
          id: 'sys-role-status',
          options: [
            { label: 'Todos', value: 'all' },
            { label: 'Activos', value: 'active' },
            { label: 'Inactivos', value: 'inactive' },
          ],
          value: query.statusFilter,
          onChange: value => query.setStatusFilter(value as SysRoleStatusFilter),
        }} />}
        actionsSlot={<RefreshButton onRefresh={query.refresh} loading={query.refreshing} />}
        showColumnHeaders
        showListHeader={false}
        createSlot={canCreate ? <SysRoleCreate
          onCreated={async () => {
            await query.refreshSilently();
            await modalManager.closeModal(true);
          }}
          onCancel={() => { void modalManager.closeModal(); }}
        /> : undefined}
        editSlot={item => (
          <SysRoleEdit
            key={String(modalManager.selectedId ?? item.id)}
            id={modalManager.selectedId ?? item.id}
            isEditing={modalManager.isEditing}
            onIsEditingChange={value => { if (canEdit || !value) handleEditingChange(value); }}
            isDeleting={deletion.isDeleting}
            onSaved={() => query.refreshSilently()}
            onDelete={canDelete && deletePolicy.isReady ? async current => {
              if (await deletion.handleDelete(current)) {
                await modalManager.closeModal(true);
                clearSysRoleSelection();
              }
            } : undefined}
          />
        )}
      />
    </PageContainer>
  );
}
