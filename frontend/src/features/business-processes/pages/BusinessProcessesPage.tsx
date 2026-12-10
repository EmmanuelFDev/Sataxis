import { useMemo, useState } from 'react';
import { ModelActionReasonModal } from '@/shared/governed-operations/ModelActionReasonModal';
import type { GridColDef } from '@mui/x-data-grid';
import { Power, Workflow } from 'lucide-react';
import { StatusIndicatorPill } from '@/components/PriorityPill';
import { CatalogReportExportAction } from '@/features/reports-catalog/components/CatalogReportExportAction';
import { businessProcessListColumns } from '@/features/reports-catalog/report-columns/formalOrganizationListColumns';
import { DeleteButton, EditButton, ViewDetailButton } from '@/components/shared/actions/TableActions';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import { UserCardIconBadge } from '@/components/svgIcon/svgIcon';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { SortableColumnButton } from '@/shared/ui/DataTable/SortableHeader';
import { createGovernanceTasksColumn } from '@/shared/ui/GovernedOperationStatusPill';
import { PillGroup } from '@/shared/ui/FilterBar/PillGroup';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { useModalManager } from '@/shared/ui/SplitLayout/useModalManager';
import { useCatalogModalNavigation } from '@/shared/hooks/useCatalogModalNavigation';
import { canChangeCatalogStatus, canEditCatalogItem, useCatalogPermissions } from '@/features/auth/useCatalogPermissions';
import { BusinessProcessCreate } from '../components/BusinessProcessCreate';
import { BusinessProcessEdit } from '../components/BusinessProcessEdit';
import { useBusinessProcessDelete } from '../hooks/useBusinessProcessDelete';
import { useBusinessProcessStatusMutation } from '../hooks/useBusinessProcessStatusMutation';
import { useBusinessProcessesQuery } from '../hooks/useBusinessProcessesQuery';
import type { BusinessProcessItem, BusinessProcessStatus } from '../types/businessProcess.types';

export function BusinessProcessesPage({ pageSize = 10 }: { pageSize?: number } = {}) {
  const permissions = useCatalogPermissions('BusinessProcess');
  if (!permissions.read) return <PageContainer><p role="status">No tenés permiso para consultar procesos de negocio.</p></PageContainer>;
  return <BusinessProcessesCatalog pageSize={pageSize} permissions={permissions} />;
}

function BusinessProcessesCatalog({ pageSize, permissions }: { pageSize: number; permissions: ReturnType<typeof useCatalogPermissions> }) {
  const [statusItem, setStatusItem] = useState<BusinessProcessItem | null>(null);
  const [deleteTarget, setDeleteTarget] = useState<{ item: BusinessProcessItem; fromDetail: boolean } | null>(null);
  const modalManager = useModalManager<BusinessProcessItem>();
  const query = useBusinessProcessesQuery(pageSize);
  const statusMutation = useBusinessProcessStatusMutation();
  const deletePolicy = useActionExecutionPolicy({
    entityType: 'BusinessProcess',
    operationType: 'Delete',
  });
  const deletion = useBusinessProcessDelete(deletePolicy.mode);

  const {
    selectEntity: selectBusinessProcess,
    clearSelection: clearBusinessProcessSelection,
    manager: navigationManager,
    setEditing: handleEditingChange,
  } = useCatalogModalNavigation('businessProcessId', modalManager, permissions.create || permissions.update);

  const columns = useMemo<GridColDef<BusinessProcessItem>[]>(() => [
    {
      field: 'name',
      headerName: 'Nombre',
      renderHeader: () => <SortableColumnButton label="Nombre" field="name" sort={query.sort} onSort={query.changeSort} />,
      flex: 1,
      minWidth: 240,
      renderCell: (params) => (
        <CellTextStack primary={params.row.name} secondary={params.row.code} />
      ),
    },
    createGovernanceTasksColumn<BusinessProcessItem>({
      readiness: query.governanceReadiness,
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
      width: 100,
      minWidth: 100,
      sortable: false,
      filterable: false,
      disableColumnMenu: true,
      renderCell: params => {
        const governedPending = params.row.governedOperations?.some(operation => operation.isPending) ?? false;
        const statusPending = params.row.deletionPending
          || query.governanceReadiness !== 'ready'
          || governedPending
          || statusMutation.pendingId === params.row.id
          || deletion.isDeleting;
        const deletePending = !deletePolicy.isReady || statusPending;
        return <TableButtonDropdown
          headerMode="none"
          buttons={[
            <ViewDetailButton key="view" onClick={() => selectBusinessProcess(String(params.row.id), 'view')} />,
            canEditCatalogItem(params.row, permissions) && <EditButton key="edit" disabled={query.governanceReadiness !== 'ready' || params.row.deletionPending || governedPending} onClick={() => selectBusinessProcess(String(params.row.id), 'edit')} />,
            canChangeCatalogStatus(params.row, permissions) && <DropdownListItem
              key="status"
              icon={<Power className="h-4 w-4" />}
              label={params.row.status === 'Active' ? 'Desactivar' : 'Activar'}
              isDisabled={statusPending}
              onClick={() => setStatusItem(params.row)}
            />,
            permissions.delete && <DeleteButton key="delete" disabled={deletePending} onClick={() => setDeleteTarget({ item: params.row, fromDetail: false })} />,
          ].filter(Boolean)}
        />;
      },
    },
  ], [deletePolicy.isReady, deletion, permissions, query.changeSort, query.sort, query.governanceReadiness, selectBusinessProcess, statusMutation]);

  return (
    <PageContainer>
      <SplitLayout<BusinessProcessItem>
        pageHeader={<PageHeader
          title="Procesos de negocio"
          description="Administración del catálogo de dominios y capacidades funcionales del negocio."
          icon={<UserCardIconBadge icon={<Workflow size={20} />} textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]" bgColor="bg-[#e4eafd]" />}
        />}
        rows={query.items}
        loading={query.loading}
        columns={columns}
        getRowId={row => row.id}
        total={query.total}
        page={query.page}
        pageSize={query.pageSize}
        onPageChange={query.onPageChange}
        manager={navigationManager}
        onSelect={(item) => {
          if (item) selectBusinessProcess(String(item.id), 'view');
          else clearBusinessProcessSelection();
        }}
        createAction={permissions.create ? { label: 'Crear', tooltip: 'Crear proceso de negocio' } : undefined}
        layoutMode="modal"
        modalMinHeight="extraSmall"
        modalHeight="auto"
        hasTabs
        modalWidth="standard"
        expandedMaxWidth="standard"
        createTitle="Proceso de negocio"
        paginationMode="normal"
        searchSlot={<div className="flex items-center gap-2">
          <SearchInput value={query.search} onSearchChange={query.setSearch} placeholder="Buscar procesos de negocio..." />
        </div>}
        filterSlot={<div className="flex flex-wrap items-center gap-2">
          <PillGroup groups={{
            id: 'status',
            options: [
              { label: 'Todos', value: 'all' },
              { label: 'Activos', value: 'Active' },
              { label: 'Inactivos', value: 'Inactive' },
            ],
            value: query.statusFilter,
            onChange: value => query.setStatusFilter(value as 'all' | BusinessProcessStatus),
          }} />
        </div>}
        actionsSlot={<RefreshButton onRefresh={query.refresh} loading={query.refreshing} />}
        breadcrumbActionsSlot={
          <CatalogReportExportAction
            reportCode="LIST_BUSINESS_PROCESSES"
            title="Listado de Procesos de negocio"
            columns={businessProcessListColumns}
            total={query.total}
            loading={query.loading}
            filters={query.reportContext}
          />
        }
        showColumnHeaders
        showListHeader={false}
        createSlot={permissions.create || modalManager.isCreating
          ? <BusinessProcessCreate onCreated={item => { query.addItem(item); modalManager.closeModal(true); }} onCancel={modalManager.closeModal} />
          : undefined}
        editSlot={item => <BusinessProcessEdit key={String(modalManager.selectedId ?? item.id)} id={modalManager.selectedId ?? item.id} isEditing={modalManager.isEditing}
          onIsEditingChange={handleEditingChange} isDeleting={deletion.isDeleting}
          onDelete={permissions.delete && deletePolicy.isReady ? current => setDeleteTarget({ item: current, fromDetail: true }) : undefined} />}
      />
      {statusItem && <ModelActionReasonModal item={statusItem} entityType="BusinessProcess" entityLabel="proceso de negocio"
        onClose={() => setStatusItem(null)} onSave={statusMutation.handleToggle} />}
      {deleteTarget && <ModelActionReasonModal item={deleteTarget.item} entityType="BusinessProcess" entityLabel="proceso de negocio" action="Delete"
        onClose={() => setDeleteTarget(null)} onSave={deletion.handleDelete} onSuccess={() => {
          if (deleteTarget.fromDetail) { void modalManager.closeModal(true); clearBusinessProcessSelection(); }
        }} />}
    </PageContainer>
  );
}
