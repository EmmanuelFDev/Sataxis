import { StatusIndicatorPill } from '@/components/PriorityPill';
import { CatalogReportExportAction } from '@/features/reports-catalog/components/CatalogReportExportAction';
import { organizationUnitListColumns } from '@/features/reports-catalog/report-columns/formalOrganizationListColumns';
import { DeleteButton, EditButton, ViewDetailButton } from '@/components/shared/actions/TableActions';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import { UserCardIconBadge } from '@/components/svgIcon/svgIcon';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { ModelActionReasonModal } from '@/shared/governed-operations/ModelActionReasonModal';
import { sataxisAlert } from '@/features/dialogs/SataxisDialogs';
import { FeedbackMessages } from '@/shared/components/FeedbackMessages';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { createGovernanceTasksColumn } from '@/shared/ui/GovernedOperationStatusPill';
import { SortableColumnButton } from '@/shared/ui/DataTable/SortableHeader';
import PillGroup from '@/shared/ui/FilterBar/PillGroup';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import { TableFilters, type TableFilterDefinition } from '@/shared/ui/TableFilters';
import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { useModalManager } from '@/shared/ui/SplitLayout/useModalManager';
import type { GridColDef } from '@mui/x-data-grid';
import { Building, Power, Shapes, UserRound } from 'lucide-react';
import { useEffect, useMemo, useState } from 'react';
import { Link, useLocation, useSearchParams } from 'react-router-dom';
import { useCatalogEntityNavigation } from '@/shared/hooks/useCatalogEntityNavigation';
import { useCatalogModalCoordinator } from '@/shared/hooks/useCatalogModalNavigation';
import { useEntityNavigation } from '@/shared/hooks/useEntityNavigation';
import type { OrganizationUnit } from '../api/organizationUnitContracts';
import { organizationUnitEntityIdSchema } from '../api/organizationUnitSchemas';
import { OrganizationUnitCreate, OrganizationUnitEdit } from '../components';
import { useOrganizationUnitDelete } from '../hooks/useOrganizationUnitDelete';
import { useOrganizationUnitTableQuery } from '../hooks/useOrganizationUnitTableQuery';
import { useOrganizationUnitQuery } from '../hooks/useOrganizationUnitQuery';
import { useOrganizationUnitStatusMutation } from '../hooks/useOrganizationUnitStatusMutation';
import { hasPendingOrganizationUnitOperation } from '../domain/organizationUnitGovernance';
import { useOrgUnitTypesInfiniteQuery } from '@/features/organization-unit-types';
import { usePeopleInfiniteQuery } from '@/features/persons/hooks/usePeopleInfiniteQuery';
import { canChangeCatalogStatus, useCatalogPermissions } from '@/features/auth/useCatalogPermissions';
import { useResourcePermission } from '@/features/auth/AuthContext';

export function OrgUnitsPage({ pageSize = 10 }: { pageSize?: number } = {}) {
  const permissions = useCatalogPermissions('OrganizationUnit');
  if (!permissions.read) {
    return <PageContainer><p role="status">No tenés permiso para consultar unidades organizativas.</p></PageContainer>;
  }
  return <OrganizationUnitsCatalog pageSize={pageSize} permissions={permissions} />;
}

function OrganizationUnitsCatalog({ pageSize, permissions }: {
  pageSize: number;
  permissions: ReturnType<typeof useCatalogPermissions>;
}) {
  const canMove = useResourcePermission('OrganizationUnit.Move');
  const canAddPosition = useResourcePermission('OrganizationUnit.AddPosition');
  const canRemovePosition = useResourcePermission('OrganizationUnit.RemovePosition');
  const canReadTypes = useResourcePermission('OrganizationUnitType.Read');
  const canReadPeople = useResourcePermission('Person.Read');
  const canAddContextualRole = useResourcePermission('OrganizationUnit.AddContextualLaborRole');
  const canRemoveContextualRole = useResourcePermission('OrganizationUnit.RemoveContextualLaborRole');
  const canEdit = permissions.update || canMove || canAddPosition || canRemovePosition
    || canAddContextualRole || canRemoveContextualRole;
  const location = useLocation();
  const [searchParams] = useSearchParams();
  const navigateEntity = useEntityNavigation();
  const modalManager = useModalManager<OrganizationUnit>();
  const unitsQuery = useOrganizationUnitTableQuery(pageSize);
  const [typeFilterOpen, setTypeFilterOpen] = useState(false);
  const [typeFilterSearch, setTypeFilterSearch] = useState('');
  const [responsibleFilterOpen, setResponsibleFilterOpen] = useState(false);
  const [responsibleFilterSearch, setResponsibleFilterSearch] = useState('');
  const typeOptions = useOrgUnitTypesInfiniteQuery(
    20,
    typeFilterSearch,
    canReadTypes && (typeFilterOpen || Boolean(unitsQuery.typeFilter)),
  );
  const responsibleOptions = usePeopleInfiniteQuery(
    20,
    responsibleFilterSearch,
    canReadPeople && (responsibleFilterOpen || Boolean(unitsQuery.responsibleFilter)),
  );
  const { typeFilter, setTypeFilter, responsibleFilter, setResponsibleFilter } = unitsQuery;
  useEffect(() => {
    if (!canReadTypes && typeFilter) setTypeFilter('');
    if (!canReadPeople && responsibleFilter) setResponsibleFilter('');
  }, [canReadPeople, canReadTypes, responsibleFilter, setResponsibleFilter, setTypeFilter, typeFilter]);
  const [navigationError, setNavigationError] = useState('');
  const [statusItem, setStatusItem] = useState<OrganizationUnit | null>(null);
  const [deleteTarget, setDeleteTarget] = useState<{ item: OrganizationUnit; fromDetail: boolean } | null>(null);
  const deletePolicy = useActionExecutionPolicy({
    entityType: 'OrganizationUnit',
    operationType: 'Delete',
  });

  const statusMutation = useOrganizationUnitStatusMutation();
  const deletion = useOrganizationUnitDelete(deletePolicy.mode);

  const origin = location.state && typeof location.state === 'object'
    ? (location.state as Record<string, unknown>).origin
    : null;
  const fromOrgTree = origin === 'org-tree';

  useEffect(() => {
    if (!searchParams.has('from')) return;
    const legacyOrigin = searchParams.get('from') === 'org-tree'
      ? 'org-tree'
      : fromOrgTree
        ? 'org-tree'
        : null;
    navigateEntity({
      strategy: 'state',
      selection: [
        ['from', null],
        ['origin', legacyOrigin],
      ],
    }, { replace: true });
  }, [fromOrgTree, navigateEntity, searchParams]);

  const entityNavigation = useCatalogEntityNavigation('organizationUnitId');
  const {
    navigation,
    selectEntity: selectOrganizationUnit,
    replaceSelection: replaceOrganizationUnitSelection,
    clearSelection: clearOrganizationUnitSelection,
  } = entityNavigation;

  const parsedNavigationId = navigation.id
    ? organizationUnitEntityIdSchema.safeParse(String(navigation.id))
    : null;
  const validatedNavigationId = parsedNavigationId?.success
    ? parsedNavigationId.data
    : null;
  const navigationRow = unitsQuery.items.find(unit => unit.id === validatedNavigationId);
  const selectedQuery = useOrganizationUnitQuery(!navigationRow && !unitsQuery.loading ? validatedNavigationId : null);
  const selectedNavigationItem = navigationRow ?? selectedQuery.data ?? null;
  const modalNavigationId = selectedNavigationItem?.id ?? null;
  const modalNavigationMode = modalNavigationId
    ? navigation.mode === 'edit' && !canEdit && !modalManager.isEditing ? 'view' : navigation.mode
    : null;

  useEffect(() => {
    if (!navigation.id) {
      setNavigationError('');
      return;
    }
    if (!validatedNavigationId) {
      setNavigationError('El identificador de la unidad organizativa no es válido.');
      clearOrganizationUnitSelection();
      return;
    }
    if (!navigationRow && (unitsQuery.loading || selectedQuery.isPending || selectedQuery.isFetching)) return;
    if (!selectedNavigationItem) {
      setNavigationError('No se encontró la unidad organizativa seleccionada.');
      clearOrganizationUnitSelection();
      return;
    }
    setNavigationError('');
  }, [
    clearOrganizationUnitSelection,
    navigation.id,
    selectedNavigationItem,
    selectedQuery.isPending,
    selectedQuery.isFetching,
    navigationRow,
    unitsQuery.loading,
    validatedNavigationId,
  ]);

  const {
    manager: navigationManager,
    setEditing: handleEditingChange,
  } = useCatalogModalCoordinator(entityNavigation, modalManager, {
    id: modalNavigationId,
    mode: modalNavigationMode,
    selectionManager: {
      openViewById: modalManager.openViewById,
      // Validar al intentar entrar. Un refresco o el cierre de un guardado
      // no son otra solicitud de edición.
      openEditById: async id => {
        if (selectedNavigationItem && hasPendingOrganizationUnitOperation(selectedNavigationItem)) {
          void sataxisAlert(
            'La unidad organizativa tiene un cambio pendiente y no puede modificarse.',
            { title: 'Cambio pendiente', tone: 'danger' },
          );
          replaceOrganizationUnitSelection(String(id), 'view');
          return true;
        }
        return modalManager.openEditById(id);
      },
    },
  });

  const columns = useMemo<GridColDef<OrganizationUnit>[]>(() => [
    {
      field: 'name',
      headerName: 'Nombre',
      renderHeader: () => <SortableColumnButton label="Nombre" field="name" sort={unitsQuery.sort} onSort={unitsQuery.changeSort} />,
      flex: 1,
      minWidth: 240,
      sortable: false,
      renderCell: (params) => (
        <CellTextStack primary={params.row.name} secondary={params.row.code} />
      ),
    },
    {
      field: 'typeName',
      headerName: 'Tipo',
      renderHeader: () => <SortableColumnButton label="Tipo" field="typeName" sort={unitsQuery.sort} onSort={unitsQuery.changeSort} />,
      flex: 1,
      minWidth: 160,
      sortable: false,
      renderCell: ({ row }) => (
        <span className="text-primary-color text-normal font-normal text-sm">{row.typeName || '—'}</span>
      ),
    },
    {
      field: 'responsiblePersonId',
      headerName: 'Responsable',
      renderHeader: () => <SortableColumnButton label="Responsable" field="responsiblePersonId" sort={unitsQuery.sort} onSort={unitsQuery.changeSort} />,
      flex: 1,
      minWidth: 180,
      sortable: false,
      renderCell: ({ row }) => {
        if (!row.responsiblePersonId) {
          return <span className="text-primary-color text-normal font-normal text-sm">Sin responsable</span>;
        }
        const responsable = unitsQuery.personMap.get(row.responsiblePersonId);
        return (
          <span className="text-primary-color text-normal font-normal text-sm">
            {responsable?.name ?? '—'}
          </span>
        );
      },
    },
    createGovernanceTasksColumn<OrganizationUnit>({
      getOperations: row => row.pendingOperations ?? row.governedOperations,
      getDeletionPending: row => row.deletionPending,
      getDeletionTaskId: row => row.deletionTaskId,
    }),
    {
      field: 'status',
      headerName: 'Estado',
      renderHeader: () => <SortableColumnButton label="Estado" field="status" sort={unitsQuery.sort} onSort={unitsQuery.changeSort} />,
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
        const governedPending = hasPendingOrganizationUnitOperation(params.row);
        const statusPending = governedPending
          || statusMutation.pendingId === params.row.id
          || deletion.pendingId === params.row.id;
        const deletePending = !deletePolicy.isReady || statusPending;
        return (
          <TableButtonDropdown
            headerMode="none"
            buttons={[
              <ViewDetailButton key="view" onClick={() => selectOrganizationUnit(String(params.row.id), 'view')} />,
              ...(canEdit ? [<EditButton
                key="edit"
                disabled={params.row.deletionPending || governedPending}
                onClick={() => selectOrganizationUnit(String(params.row.id), 'edit')}
              />] : []),
              ...(canChangeCatalogStatus(params.row, permissions) ? [<DropdownListItem
                key="status"
                icon={<Power className="h-4 w-4" />}
                label={params.row.status === 'Active' ? 'Desactivar' : 'Activar'}
                isDisabled={statusPending}
                onClick={() => setStatusItem(params.row)}
              />] : []),
              ...(permissions.delete ? [<DeleteButton
                key="delete"
                disabled={deletePending}
                isDanger
                onClick={() => setDeleteTarget({ item: params.row, fromDetail: false })}
              />] : []),
            ]}
          />
        );
      },
    },
  ], [canEdit, permissions, deletePolicy.isReady, deletion, selectOrganizationUnit, statusMutation,
    unitsQuery.changeSort, unitsQuery.personMap, unitsQuery.sort]);

  const tableFilters = useMemo<readonly TableFilterDefinition[]>(() => [
    ...(canReadTypes ? [{
      id: 'organization-unit-type',
      label: 'Tipo',
      icon: <Shapes />,
      kind: 'single-select' as const,
      value: unitsQuery.typeFilter,
      emptyValue: '',
      options: typeOptions.items.map(item => ({
        value: String(item.id),
        label: item.name,
        description: item.secondaryText,
      })),
      onValueChange: unitsQuery.setTypeFilter,
      buscador: true,
      searchValue: typeFilterSearch,
      onSearchChange: setTypeFilterSearch,
      searchPlaceholder: 'Buscar tipo...',
      isLoading: typeOptions.isLoading,
      hasNextPage: typeOptions.hasNextPage,
      isFetchingNextPage: typeOptions.isFetchingNextPage,
      fetchNextPage: typeOptions.fetchNextPage,
      onOpenChange: setTypeFilterOpen,
    }] : []),
    ...(canReadPeople ? [{
      id: 'responsible-person',
      label: 'Responsable',
      icon: <UserRound />,
      kind: 'single-select' as const,
      value: unitsQuery.responsibleFilter,
      emptyValue: '',
      options: responsibleOptions.items.map(item => ({
        value: String(item.id),
        label: item.name,
        description: item.secondaryText,
      })),
      onValueChange: unitsQuery.setResponsibleFilter,
      buscador: true,
      searchValue: responsibleFilterSearch,
      onSearchChange: setResponsibleFilterSearch,
      searchPlaceholder: 'Buscar responsable...',
      isLoading: responsibleOptions.isLoading,
      hasNextPage: responsibleOptions.hasNextPage,
      isFetchingNextPage: responsibleOptions.isFetchingNextPage,
      fetchNextPage: responsibleOptions.fetchNextPage,
      onOpenChange: setResponsibleFilterOpen,
    }] : []),
  ], [
    canReadPeople,
    canReadTypes,
    responsibleFilterSearch,
    responsibleOptions.fetchNextPage,
    responsibleOptions.hasNextPage,
    responsibleOptions.isFetchingNextPage,
    responsibleOptions.isLoading,
    responsibleOptions.items,
    typeFilterSearch,
    typeOptions.fetchNextPage,
    typeOptions.hasNextPage,
    typeOptions.isFetchingNextPage,
    typeOptions.isLoading,
    typeOptions.items,
    unitsQuery.responsibleFilter,
    unitsQuery.setResponsibleFilter,
    unitsQuery.setTypeFilter,
    unitsQuery.typeFilter,
  ]);
  return (
    <PageContainer>
      <FeedbackMessages messages={[{
        key: 'organization-units-error',
        variant: 'error',
        value: navigationError,
      }]} />

      <SplitLayout<OrganizationUnit>
        pageHeader={
          <PageHeader
            title="Unidades organizativas"
            description="Administrá la estructura jerárquica y la identidad responsable de cada unidad."
            actions={fromOrgTree
              ? <Link className="ghostButton" to="/org-tree">Volver al organigrama</Link>
              : undefined}
            icon={
              <UserCardIconBadge
                icon={<Building size={20} />}
                textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]"
                bgColor="bg-[#e4eafd]"
              />
            }
          />
        }
        rows={unitsQuery.items}
        loading={unitsQuery.loading}
        columns={columns}
        getRowId={(row) => row.id}
        getItemTitle={(row) => row.name}
        total={unitsQuery.total}
        totalCount={unitsQuery.totalCount}
        hasActiveFilters={Boolean(unitsQuery.search) || unitsQuery.statusFilter !== 'all'
          || Boolean(unitsQuery.typeFilter) || Boolean(unitsQuery.responsibleFilter)}
        onClearFilters={() => {
          unitsQuery.setSearch('');
          unitsQuery.setStatusFilter('all');
          unitsQuery.setTypeFilter('');
          unitsQuery.setResponsibleFilter('');
        }}
        page={unitsQuery.page}
        pageSize={unitsQuery.pageSize}
        onPageChange={unitsQuery.onPageChange}
        manager={navigationManager}
        selected={modalNavigationId ? selectedNavigationItem : null}
        onSelect={(item) => {
          if (item) selectOrganizationUnit(String(item.id), 'view');
          else clearOrganizationUnitSelection();
        }}
        createAction={permissions.create ? {
          label: 'Crear',
          tooltip: 'Crear unidad organizativa',
        } : undefined}
        layoutMode="modal"
        modalMinHeight="compact"
        modalHeight="auto"
        expandedMaxWidth="wide"
        createTitle="Unidad organizativa"
        entitySingular="unidad organizativa"
        entityPlural="unidades organizativas"
        hasTabs
        paginationMode="normal"
        searchSlot={
          <SearchInput
            value={unitsQuery.search}
            onSearchChange={unitsQuery.setSearch}
            placeholder="Buscar por código, nombre, tipo o descripción..."
          />
        }
        filterSlot={
          <div className="flex flex-nowrap items-center gap-2">
            <PillGroup groups={{
              id: 'status',
              options: [
                { label: 'Todos', value: 'all' },
                { label: 'Activos', value: 'Active' },
                { label: 'Inactivos', value: 'Inactive' },
              ],
              value: unitsQuery.statusFilter,
              onChange: (value) => unitsQuery.setStatusFilter(value as 'all' | 'Active' | 'Inactive'),
            }} />
            <TableFilters filters={tableFilters} />
          </div>
        }
        actionsSlot={
          <RefreshButton onRefresh={unitsQuery.refresh} loading={unitsQuery.refreshing} />
        }
        breadcrumbActionsSlot={
          <CatalogReportExportAction
            reportCode="LIST_ORGANIZATION_UNITS"
            title="Listado de Unidades organizativas"
            columns={organizationUnitListColumns}
            total={unitsQuery.total}
            loading={unitsQuery.loading}
            filters={unitsQuery.reportContext}
          />
        }
        showColumnHeaders
        showListHeader={false}
        createSlot={permissions.create ? (
          <OrganizationUnitCreate
            onCancel={() => void modalManager.closeModal()}
          />
        ) : undefined}
        editSlot={(item) => (
          <OrganizationUnitEdit
            key={String(modalManager.selectedId ?? item.id)}
            id={modalManager.selectedId ?? item.id}
            isEditing={modalManager.isEditing}
            onIsEditingChange={handleEditingChange}
            isDeleting={deletion.isDeleting}
            onDelete={permissions.delete && deletePolicy.isReady ? current => setDeleteTarget({ item: current, fromDetail: true }) : undefined}
          />
        )}
      />
      {statusItem && <ModelActionReasonModal item={statusItem} entityType="OrganizationUnit" entityLabel="unidad organizativa" entityArticle="la"
        onClose={() => setStatusItem(null)} onSave={statusMutation.handleToggle} />}
      {deleteTarget && <ModelActionReasonModal item={deleteTarget.item} entityType="OrganizationUnit" entityLabel="unidad organizativa" entityArticle="la" action="Delete"
        onClose={() => setDeleteTarget(null)} onSave={deletion.handleDelete} onSuccess={() => {
          if (deleteTarget.fromDetail) { void modalManager.closeModal(true); clearOrganizationUnitSelection(); }
        }} />}
    </PageContainer>
  );
}
