import { StatusIndicatorPill } from '@/components/PriorityPill';
import { CatalogReportExportAction } from '@/features/reports-catalog/components/CatalogReportExportAction';
import { costCenterListColumns } from '@/features/reports-catalog/report-columns/formalOrganizationListColumns';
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
import PillGroup from '@/shared/ui/FilterBar/PillGroup';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { useModalManager } from '@/shared/ui/SplitLayout/useModalManager';
import type { GridColDef } from '@mui/x-data-grid';
import { Landmark, Power } from 'lucide-react';
import { useMemo, useState } from 'react';
import { ModelActionReasonModal } from '@/shared/governed-operations/ModelActionReasonModal';
import { useCatalogModalNavigation } from '@/shared/hooks/useCatalogModalNavigation';
import { canChangeCatalogStatus, canEditCatalogItem, useCatalogPermissions } from '@/features/auth/useCatalogPermissions';
import { CostCenterCreate, CostCenterEdit } from '../components';
import type { CostCenter } from '../domain/costCenterTypes';
import { useCostCenterDelete } from '../hooks/useCostCenterDelete';
import { useCostCentersQuery } from '../hooks/useCostCentersQuery';
import { useCostCenterStatusMutation } from '../hooks/useCostCenterStatusMutation';

export function CostCentersPage({ pageSize = 10 }: { pageSize?: number } = {}) {
  const permissions = useCatalogPermissions('CostCenter');
  if (!permissions.read) return <PageContainer><p role="status">No tenés permiso para consultar centros de costo.</p></PageContainer>;
  return <CostCentersCatalog pageSize={pageSize} permissions={permissions} />;
}

function CostCentersCatalog({ pageSize, permissions }: { pageSize: number; permissions: ReturnType<typeof useCatalogPermissions> }) {
  const modalManager = useModalManager<CostCenter>();
  const costCentersQuery = useCostCentersQuery({ initialPageSize: pageSize });
  const statusMutation = useCostCenterStatusMutation();
  const [statusItem, setStatusItem] = useState<CostCenter | null>(null);
  const [deleteTarget, setDeleteTarget] = useState<{ item: CostCenter; fromDetail: boolean } | null>(null);
  const deletePolicy = useActionExecutionPolicy({
    entityType: 'CostCenter',
    operationType: 'Delete',
  });
  const deletion = useCostCenterDelete({ mode: deletePolicy.mode });

  const {
    selectEntity: selectCostCenter,
    clearSelection: clearCostCenterSelection,
    manager: navigationManager,
    setEditing: handleEditingChange,
  } = useCatalogModalNavigation('costCenterId', modalManager, permissions.create || permissions.update);

  const columns = useMemo<GridColDef<CostCenter>[]>(() => [
    {
      field: 'name',
      headerName: 'Nombre',
      renderHeader: () => <SortableColumnButton label="Nombre" field="name" sort={costCentersQuery.sort} onSort={costCentersQuery.changeSort} />,
      flex: 1,
      minWidth: 240,
      renderCell: (params) => (
        <CellTextStack primary={params.row.name} secondary={params.row.code} />
      ),
    },
    createGovernanceTasksColumn<CostCenter>({
      getOperations: row => row.pendingOperations ?? row.governedOperations,
      getDeletionPending: row => row.deletionPending,
      getDeletionTaskId: row => row.deletionTaskId,
    }),
    {
      field: 'status',
      headerName: 'Estado',
      renderHeader: () => <SortableColumnButton label="Estado" field="status" sort={costCentersQuery.sort} onSort={costCentersQuery.changeSort} />,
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
      minWidth: 100,
      width: 100,
      flex: 0,
      sortable: false,
      filterable: false,
      disableColumnMenu: true,
      renderCell: (params) => {
        const governedPending = params.row.governedOperations?.some(operation => operation.isPending) ?? false;
        const statusPending = params.row.deletionPending
          || governedPending
          || statusMutation.pendingId === params.row.id
          || deletion.pendingId === params.row.id;
        const deletePending = !deletePolicy.isReady || statusPending;

        return (
          <TableButtonDropdown
            headerMode="none"
            buttons={[
              <ViewDetailButton
                key="view"
                onClick={() => selectCostCenter(String(params.row.id), 'view')}
              />,
              canEditCatalogItem(params.row, permissions) && <EditButton
                key="edit"
                disabled={params.row.deletionPending || governedPending}
                onClick={() => selectCostCenter(String(params.row.id), 'edit')}
              />,
              canChangeCatalogStatus(params.row, permissions) && <DropdownListItem
                key="status"
                icon={<Power className="h-4 w-4" />}
                label={params.row.status === 'Active' ? 'Desactivar' : 'Activar'}
                isDisabled={statusPending}
                onClick={() => setStatusItem(params.row)}
              />,
              permissions.delete && <DeleteButton
                key="delete"

                disabled={deletePending}
                isDanger
                onClick={() => setDeleteTarget({ item: params.row, fromDetail: false })}
              />,
            ].filter(Boolean)}
          />
        );
      },
    },
  ], [costCentersQuery.changeSort, costCentersQuery.sort, deletePolicy.isReady, deletion, permissions, selectCostCenter, statusMutation]);

  return (
    <PageContainer>
      <SplitLayout<CostCenter>
        pageHeader={
          <PageHeader
            title="Centros de costo"
            description="Administración del catálogo de centros de costo."
            icon={
              <UserCardIconBadge
                icon={<Landmark size={20} />}
                textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]"
                bgColor="bg-[#e4eafd]"
              />
            }
          />
        }
        rows={costCentersQuery.items}
        loading={costCentersQuery.loading}
        columns={columns}
        getRowId={(row) => row.id}
        getItemTitle={(row) => row.name}
        total={costCentersQuery.total}
        page={costCentersQuery.page}
        pageSize={costCentersQuery.pageSize}
        onPageChange={costCentersQuery.onPageChange}
        manager={navigationManager}
        onSelect={(item) => {
          if (item) selectCostCenter(String(item.id), 'view');
          else clearCostCenterSelection();
        }}
        createAction={permissions.create ? {
          label: 'Crear',
          tooltip: 'Crear centro de costo',
        } : undefined}
        layoutMode="modal"
        modalMinHeight="extraSmall"
        modalHeight="auto"
        modalWidth="standard"
        hasTabs
        expandedMaxWidth="wide"
        createTitle="Centro de costo"
        entitySingular="centro de costo"
        entityPlural="centros de costo"
        paginationMode="normal"
        searchSlot={
          <SearchInput
            value={costCentersQuery.search}
            onSearchChange={costCentersQuery.setSearch}
            placeholder="Buscar por código o nombre..."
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
              value: costCentersQuery.statusFilter,
              onChange: (value) => costCentersQuery.setStatusFilter(
                value as 'all' | 'Active' | 'Inactive',
              ),
            }}
          />
        }
        actionsSlot={
          <RefreshButton
            onRefresh={costCentersQuery.refresh}
            loading={costCentersQuery.refreshing}
          />
        }
        breadcrumbActionsSlot={
          <CatalogReportExportAction
            reportCode="LIST_COST_CENTERS"
            title="Listado de Centros de costo"
            columns={costCenterListColumns}
            total={costCentersQuery.total}
            loading={costCentersQuery.loading}
            filters={costCentersQuery.reportContext}
          />
        }
        showColumnHeaders
        showListHeader={false}
        createSlot={permissions.create || modalManager.isCreating ? (
          <CostCenterCreate
            onCancel={() => void modalManager.closeModal()}
          />
        ) : undefined}
        editSlot={(item) => (
          <CostCenterEdit
            key={String(modalManager.selectedId ?? item.id)}
            id={modalManager.selectedId ?? item.id}
            isEditing={modalManager.isEditing}
            onIsEditingChange={handleEditingChange}
            isDeleting={deletion.isDeleting}
            onDelete={permissions.delete && deletePolicy.isReady ? current => setDeleteTarget({ item: current, fromDetail: true }) : undefined}
          />
        )}
      />
      {statusItem && <ModelActionReasonModal item={statusItem} entityType="CostCenter" entityLabel="centro de costo"
        onClose={() => setStatusItem(null)} onSave={statusMutation.handleToggle} />}
      {deleteTarget && <ModelActionReasonModal item={deleteTarget.item} entityType="CostCenter" entityLabel="centro de costo" action="Delete"
        onClose={() => setDeleteTarget(null)} onSave={deletion.handleDelete} onSuccess={() => {
          if (deleteTarget.fromDetail) { void modalManager.closeModal(true); clearCostCenterSelection(); }
        }} />}
    </PageContainer>
  );
}
