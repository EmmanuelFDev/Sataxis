import { StatusIndicatorPill } from '@/components/PriorityPill';
import { CatalogReportExportAction } from '@/features/reports-catalog/components/CatalogReportExportAction';
import { organizationUnitTypeListColumns } from '@/features/reports-catalog/report-columns/formalOrganizationListColumns';
import {
  DeleteButton,
  EditButton,
  ViewDetailButton,
} from '@/components/shared/actions/TableActions';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import { UserCardIconBadge } from '@/components/svgIcon/svgIcon';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { createGovernanceTasksColumn } from '@/shared/ui/GovernedOperationStatusPill';
import { SortableColumnButton } from '@/shared/ui/DataTable/SortableHeader';
import { PillGroup } from '@/shared/ui/FilterBar/PillGroup';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { useModalManager } from '@/shared/ui/SplitLayout/useModalManager';
import type { GridColDef } from '@mui/x-data-grid';
import { Layers, Power } from 'lucide-react';
import { useMemo, useState } from 'react';
import { useCatalogModalCoordinator } from '@/shared/hooks/useCatalogModalNavigation';
import { useCatalogEntityNavigation } from '@/shared/hooks/useCatalogEntityNavigation';
import {
  OrganizationUnitTypeCreate,
  OrganizationUnitTypeEdit,
  OrganizationUnitTypeForm,
} from '../components';
import { useOrganizationUnitTypeDelete } from '../hooks/useOrganizationUnitTypeDelete';
import { useOrganizationUnitTypeStatusMutation } from '../hooks/useOrganizationUnitTypeStatusMutation';
import { useOrganizationUnitTypesQuery } from '../hooks/useOrganizationUnitTypesQuery';
import { ModelActionReasonModal } from '@/shared/governed-operations/ModelActionReasonModal';
import { useOrganizationUnitTypePermissions } from '../types/organizationUnitTypePermissions';
import type {
  OrganizationUnitTypeFormState,
  OrganizationUnitTypeItem,
} from '../types/organizationUnitType.types';
export { OrganizationUnitTypeCreate, OrganizationUnitTypeEdit, OrganizationUnitTypeForm };
export type { OrganizationUnitTypeFormState, OrganizationUnitTypeItem };

export function OrganizationUnitTypesPage({ pageSize = 10 }: { pageSize?: number } = {}) {
  const permissions = useOrganizationUnitTypePermissions();
  if (!permissions.read) {
    return <PageContainer><p role="status">No tenés permiso para consultar tipos de unidad.</p></PageContainer>;
  }
  return <OrganizationUnitTypesCatalog pageSize={pageSize} permissions={permissions} />;
}

function OrganizationUnitTypesCatalog({ pageSize, permissions }: {
  pageSize: number; permissions: ReturnType<typeof useOrganizationUnitTypePermissions>;
}) {
  const modalManager = useModalManager<OrganizationUnitTypeItem>();
  const query = useOrganizationUnitTypesQuery({ initialPageSize: pageSize });
  const statusMutation = useOrganizationUnitTypeStatusMutation();
  const [statusItem, setStatusItem] = useState<OrganizationUnitTypeItem | null>(null);
  const [deleteTarget, setDeleteTarget] = useState<{ item: OrganizationUnitTypeItem; fromDetail: boolean } | null>(null);
  const deletePolicy = useActionExecutionPolicy({
    entityType: 'OrganizationUnitType',
    operationType: 'Delete',
  });
  const deletion = useOrganizationUnitTypeDelete({
    mode: deletePolicy.mode,
  });

  const route = useCatalogEntityNavigation('organizationUnitTypeId');
  const canRequestEdit = permissions.create || permissions.update;
  const {
    selectEntity: selectOrganizationUnitType,
    manager: navigationManager,
    setEditing: handleEditingChange,
  } = useCatalogModalCoordinator(route, modalManager, {
    mode: route.navigation.mode === 'edit' && !canRequestEdit && !modalManager.isEditing ? 'view' : route.navigation.mode,
  });
  const clearOrganizationUnitTypeSelection = route.clearSelection;

  const columns = useMemo<GridColDef<OrganizationUnitTypeItem>[]>(() => [
    {
      field: 'name',
      headerName: 'Nombre',
      renderHeader: () => <SortableColumnButton label="Nombre" field="name" sort={query.sort} onSort={query.changeSort} />,
      flex: 1,
      minWidth: 240,
      renderCell: (params) => (
        <CellTextStack
          primary={params.row.name}
          secondary={params.row.code}
        />
      ),
    },
    createGovernanceTasksColumn<OrganizationUnitTypeItem>({
      getOperations: row => row.pendingOperations ?? row.governedOperations,
      getDeletionPending: row => row.deletionPending,
      getDeletionTaskId: row => row.deletionTaskId,
    }),
    {
      field: 'status',
      headerName: 'Estado',
      renderHeader: () => <SortableColumnButton label="Estado" field="status" sort={query.sort} onSort={query.changeSort} />,
      minWidth: 150,
      flex: 0,
      sortable: false,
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
      sortable: false,
      minWidth: 100,
      width: 100,
      flex: 0,
      filterable: false,
      disableColumnMenu: true,
      renderCell: (params) => {
        const governedPending = params.row.governedOperations?.some(operation => operation.isPending) ?? false;
        const statusPending = params.row.deletionPending
          || governedPending
          || statusMutation.pendingId === params.row.id
          || deletion.isDeleting;
        const deletePending = !deletePolicy.isReady || statusPending;
        return <TableButtonDropdown
          headerMode="none"
          buttons={[
            <ViewDetailButton
              key="view"
              onClick={() => selectOrganizationUnitType(String(params.row.id), 'view')}
            />,
            (params.row.creationPending ? permissions.create : permissions.update) && <EditButton
              key="edit"
              disabled={params.row.deletionPending || governedPending}
              onClick={() => selectOrganizationUnitType(String(params.row.id), 'edit')}
            />,
            (params.row.creationPending ? permissions.create : params.row.status === 'Active' ? permissions.deactivate : permissions.activate) && <DropdownListItem
              key="status"
              icon={<Power className="h-4 w-4" />}
              label={params.row.status === 'Active' ? 'Desactivar' : 'Activar'}
              isDisabled={statusPending}
              onClick={() => setStatusItem(params.row)}
            />,
            permissions.delete && <DeleteButton
              key="delete"
              disabled={deletePending}
              onClick={() => setDeleteTarget({ item: params.row, fromDetail: false })}
            />,
          ].filter(Boolean)}
        />;
      },
    },
  ], [deletePolicy.isReady, deletion, permissions, query.changeSort, query.sort, selectOrganizationUnitType, statusMutation]);

  return (
    <PageContainer>
      <SplitLayout<OrganizationUnitTypeItem>
        pageHeader={
          <PageHeader
            title="Tipos de unidades organizativas"
            description="Administración del catálogo de niveles y clasificaciones jerárquicas del organigrama corporativo."
            icon={
              <UserCardIconBadge
                icon={<Layers size={20} />}
                textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]"
                bgColor="bg-[#e4eafd]"
              />
            }
          />
        }
        rows={query.items}
        loading={query.loading}
        columns={columns}
        getRowId={(row) => row.id}
        total={query.total}
        page={query.page}
        pageSize={query.pageSize}
        onPageChange={query.onPageChange}
        manager={navigationManager}
        onSelect={(item) => {
          if (item) selectOrganizationUnitType(String(item.id), 'view');
          else clearOrganizationUnitTypeSelection();
        }}
        createAction={permissions.create ? {
          label: 'Crear',
          tooltip: 'Crear tipo de unidad',
        } : undefined}
        layoutMode="modal"
        hasTabs
        modalMinHeight="extraSmall"
        modalHeight="auto"
        modalWidth="standard"
        expandedMaxWidth="standard"
        createTitle="Tipo de Unidad"
        paginationMode="normal"
        searchSlot={
          <SearchInput
            value={query.search}
            onSearchChange={query.setSearch}
            placeholder="Buscar tipos de unidad..."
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
              value: query.statusFilter,
              onChange: (val) => query.setStatusFilter(val as 'all' | 'Active' | 'Inactive'),
            }}
          />
        }
        actionsSlot={
          <RefreshButton
            onRefresh={query.refresh}
            loading={query.refreshing}
          />
        }
        breadcrumbActionsSlot={
          <CatalogReportExportAction
            reportCode="LIST_ORGANIZATION_UNIT_TYPES"
            title="Listado de Tipos de unidad"
            columns={organizationUnitTypeListColumns}
            total={query.total}
            loading={query.loading}
            filters={query.reportContext}
          />
        }
        showColumnHeaders={true}
        showListHeader={false}
        createSlot={permissions.create || modalManager.isCreating ? (
          <OrganizationUnitTypeCreate
            onCreated={() => {
              modalManager.closeModal(true);
            }}
            onCancel={modalManager.closeModal}
          />
        ) : undefined
        }
        editSlot={(item) => (
          <OrganizationUnitTypeEdit
            key={String(modalManager.selectedId ?? item.id)}
            id={modalManager.selectedId ?? item.id}
            isEditing={modalManager.isEditing}
            onIsEditingChange={handleEditingChange}
            isDeleting={deletion.isDeleting}
            onDelete={permissions.delete && deletePolicy.isReady ? current => setDeleteTarget({ item: current, fromDetail: true }) : undefined}
          />
        )}
      />
      {statusItem && <ModelActionReasonModal item={statusItem} entityType="OrganizationUnitType" entityLabel="tipo de unidad"
        onClose={() => setStatusItem(null)} onSave={statusMutation.handleToggle} />}
      {deleteTarget && <ModelActionReasonModal item={deleteTarget.item} entityType="OrganizationUnitType" entityLabel="tipo de unidad" action="Delete"
        onClose={() => setDeleteTarget(null)} onSave={deletion.handleDelete} onSuccess={() => {
          if (deleteTarget.fromDetail) { void modalManager.closeModal(true); clearOrganizationUnitTypeSelection(); }
        }} />}
    </PageContainer>
  );
}
