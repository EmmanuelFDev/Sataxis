import { useResourcePermission } from '@/features/auth/AuthContext';
import { visibleEntityOperations } from '@/shared/governed-operations/governedEntityState';
import { useMemo } from 'react';
import type { GridColDef } from '@mui/x-data-grid';
import { Power, UsersRound } from 'lucide-react';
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
import { COMPACT_DATE_COLUMN_PROPS, TableDateCell } from '@/shared/ui/DateCell/DateCell';
import { SortableColumnButton } from '@/shared/ui/DataTable/SortableHeader';
import { PillGroup } from '@/shared/ui/FilterBar/PillGroup';
import { createGovernanceTasksColumn } from '@/shared/ui/GovernedOperationStatusPill';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { useModalManager } from '@/shared/ui/SplitLayout/useModalManager';
import { SysGroupCreate } from '../components/SysGroupCreate';
import { SysGroupEdit } from '../components/SysGroupEdit';
import { useSysGroupDelete } from '../hooks/useSysGroupDelete';
import { useSysGroupsQuery, type SysGroupStatusFilter } from '../hooks/useSysGroupsQuery';
import { useSysGroupStatusMutation } from '../hooks/useSysGroupStatusMutation';
import type { SysGroup } from '../sysGroupTypes';
import { DEFAULT_PAGE_SIZE, type PageSizeProps } from '@/shared/pagination';
import { CatalogReportExportAction } from '@/features/reports-catalog/components/CatalogReportExportAction';
import { sysGroupListColumns } from '@/features/reports-catalog/report-columns/systemSecurityListColumns';

export function SysGroupsPage({ pageSize = DEFAULT_PAGE_SIZE }: PageSizeProps = {}) {
  const canRead = useResourcePermission('SysGroup.Read');
  return canRead ? <AuthorizedSysGroupsPage pageSize={pageSize} /> : <PageContainer><p className="p-4 text-secondary-color">No tenés permiso para consultar los grupos de acceso.</p></PageContainer>;
}

function AuthorizedSysGroupsPage({ pageSize }: { pageSize: number }) {
  const canUpdateAttributes = useResourcePermission('SysGroup.UpdateAttributes');
  const canUpdateSystemRoles = useResourcePermission('SysGroup.UpdateSystemRoles');
  const canUpdateSystemUsers = useResourcePermission('SysUser.UpdateSystemAssignments');
  const canCreate = useResourcePermission('SysGroup.Create');
  const canActivate = useResourcePermission('SysGroup.Activate');
  const canDeactivate = useResourcePermission('SysGroup.Deactivate');
  const canDelete = useResourcePermission('SysGroup.Delete');
  const canEdit = canUpdateAttributes || canUpdateSystemRoles || canUpdateSystemUsers;
  const modalManager = useModalManager<SysGroup>();
  const query = useSysGroupsQuery(pageSize);
  const statusMutation = useSysGroupStatusMutation();
  const deletePolicy = useActionExecutionPolicy({ entityType: 'SysGroup', operationType: 'Delete' });
  const deletion = useSysGroupDelete(deletePolicy.mode, deletePolicy.requiredApprovalCount);
  const {
    selectEntity: selectSysGroup,
    clearSelection: clearSysGroupSelection,
    manager: navigationManager,
    setEditing: handleEditingChange,
  } = useCatalogModalNavigation('sysGroupId', modalManager, canEdit);

  const columns = useMemo<GridColDef<SysGroup>[]>(() => [
    {
      field: 'name',
      headerName: 'Grupo de acceso',
      renderHeader: () => <SortableColumnButton label="Grupo de acceso" field="name" sort={query.sort} onSort={query.changeSort} />,
      minWidth: 280,
      flex: 1.2,
      renderCell: params => <CellTextStack primary={params.row.name || params.row.code} secondary={params.row.code} />,
    },
    {
      field: 'groupSource',
      headerName: 'Origen',
      renderHeader: () => <SortableColumnButton label="Origen" field="groupSource" sort={query.sort} onSort={query.changeSort} />,
      minWidth: 175,
      flex: 0.7,
    },
    {
      field: 'createdAt',
      headerName: 'Creación',
      ...COMPACT_DATE_COLUMN_PROPS,
      renderHeader: () => <SortableColumnButton label="Creación" field="createdAt" sort={query.sort} onSort={query.changeSort} />,
      renderCell: params => <TableDateCell value={params.row.createdAt} fallback="" />,
    },
    {
      field: 'updatedAt',
      headerName: 'Modificación',
      ...COMPACT_DATE_COLUMN_PROPS,
      renderHeader: () => <SortableColumnButton label="Modificación" field="updatedAt" sort={query.sort} onSort={query.changeSort} />,
      renderCell: params => <TableDateCell value={params.row.updatedAt} fallback="" />,
    },
    createGovernanceTasksColumn<SysGroup>({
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
          || (params.row.governedOperations ?? []).some(hasActiveGovernedOperationWork);
        const actionPending = governedPending
          || statusMutation.pendingId === params.row.id
          || deletion.isDeleting;
        return (
          <TableButtonDropdown
            headerMode="none"
            buttons={[
              <ViewDetailButton key="view" onClick={() => selectSysGroup(String(params.row.id), 'view')} />,
              ...(canEdit ? [<EditButton key="edit" disabled={governedPending} onClick={() => selectSysGroup(String(params.row.id), 'edit')} />] : []),
              ...((params.row.isActive ? canDeactivate : canActivate) ? [<DropdownListItem
                key="status"
                icon={<Power className="h-4 w-4" />}
                label={params.row.isActive ? 'Desactivar' : 'Activar'}
                isDisabled={actionPending}
                onClick={() => void statusMutation.handleToggle(params.row)}
              />] : []),
              ...(canDelete ? [<DeleteButton key="delete" disabled={!deletePolicy.isReady || actionPending || params.row.isSystemGroup} onClick={() => void deletion.handleDelete(params.row)} />] : []),
            ]}
          />
        );
      },
    },
  ], [canEdit, canActivate, canDeactivate, canDelete, deletePolicy.isReady, deletion, query.changeSort, query.sort, selectSysGroup, statusMutation]);

  const reportContext = useMemo<Readonly<Record<string, string>>>(() => ({
    search: query.search.trim(),
    status: query.statusFilter === 'all' ? '' : query.statusFilter,
    sortBy: query.sort?.field ?? 'name',
    sortDir: query.sort?.direction ?? 'asc',
  }), [query.search, query.sort?.direction, query.sort?.field, query.statusFilter]);

  return (
    <PageContainer>
      <SplitLayout<SysGroup>
        pageHeader={<PageHeader
          title="Grupos de acceso del sistema"
          description="Administración de grupos internos y externos y de sus roles de acceso a SATAxis."
          icon={<UserCardIconBadge icon={<UsersRound size={20} />} textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]" bgColor="bg-[#e4eafd]" />}
        />}
        breadcrumbActionsSlot={
          <CatalogReportExportAction
            reportCode="LIST_SYS_GROUPS"
            title="Listado de Grupos de acceso del sistema"
            columns={sysGroupListColumns}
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
          if (item) selectSysGroup(String(item.id), 'view');
          else clearSysGroupSelection();
        }}
        createAction={canCreate ? { label: 'Crear', tooltip: 'Crear grupo de acceso' } : undefined}
        layoutMode="modal"
        modalMinHeight="compact"
        modalHeight="auto"
        modalWidth="wide"
        expandedMaxWidth="wide"
        hasTabs
        createTitle="Grupo de acceso"
        paginationMode="normal"
        searchSlot={<SearchInput value={query.search} onSearchChange={query.setSearch} placeholder="Buscar por nombre o código..." />}
        filterSlot={<PillGroup groups={{
          id: 'sys-group-status',
          options: [
            { label: 'Todos', value: 'all' },
            { label: 'Activos', value: 'active' },
            { label: 'Inactivos', value: 'inactive' },
          ],
          value: query.statusFilter,
          onChange: value => query.setStatusFilter(value as SysGroupStatusFilter),
        }} />}
        actionsSlot={<RefreshButton onRefresh={query.refresh} loading={query.refreshing} />}
        showColumnHeaders
        showListHeader={false}
        createSlot={canCreate ? <SysGroupCreate
          onCreated={async () => {
            await query.refreshSilently();
            await modalManager.closeModal(true);
          }}
          onCancel={() => { void modalManager.closeModal(); }}
        /> : undefined}
        editSlot={item => (
          <SysGroupEdit
            key={String(modalManager.selectedId ?? item.id)}
            id={modalManager.selectedId ?? item.id}
            isEditing={modalManager.isEditing}
            onIsEditingChange={value => { if (canEdit || !value) handleEditingChange(value); }}
            isDeleting={deletion.isDeleting}
            onSaved={() => query.refreshSilently()}
            onDelete={canDelete && deletePolicy.isReady ? async current => {
              if (await deletion.handleDelete(current)) {
                await modalManager.closeModal(true);
                clearSysGroupSelection();
              }
            } : undefined}
          />
        )}
      />
    </PageContainer>
  );
}
