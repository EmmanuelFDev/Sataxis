import { useAgileConfigurationPermissions } from '../../shared/hooks/useAgileConfigurationPermissions';
import { useMemo, useState } from 'react';
import { SortableColumnButton } from '@/shared/ui/DataTable/SortableHeader';
import {
  DataTableGroupingControl,
  type DataTableGroupDefinition,
  type DataTableGroupingOption,
  type DataTableRowGrouping,
} from '@/shared/ui/DataTable';
import type { GridColDef } from '@mui/x-data-grid';
import { Settings2, Power } from 'lucide-react';
import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import { canToggleConfiguredStatus, configuredStatusActionLabel } from '@/shared/status/configuredStatus';
import { useAgileRoleConfigurationStatusMutation } from '../hooks/useAgileRoleConfigurationStatusMutation';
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
import { AgileRoleConfigurationCreate } from '../components/AgileRoleConfigurationCreate';
import { AgileRoleConfigurationEdit } from '../components/AgileRoleConfigurationEdit';
import { PersonCountCell } from '@/shared/ui/PersonCountCell';
import { TechnicalAccessCell } from '@/shared/ui/TechnicalAccessCell';
import { useAgileRoleConfigurationsQuery } from '../hooks/useAgileRoleConfigurationsQuery';
import { useAgileRoleConfigurationDelete } from '../hooks/useAgileRoleConfigurationDelete';
import type { AgileRoleConfigurationSummary } from '../domain/agileRoleConfiguration.types';
import { AgileStatusFilter } from '../../shared/components/AgileStatusFilter';
import { AgileCatalogExportAction } from '../../shared/components/AgileCatalogExportAction';
import { agileRoleConfigurationListColumns } from '@/features/reports-catalog/report-columns/agileListColumns';
import { Pill } from '@/shared/ui/Pill/Pill';
import {
  AGILE_STRUCTURE_KINDS,
  agileStructureLabel,
  type AgileStructureKind,
} from '../../shared/domain/agileStructureKind';
import { useAgileModalManager } from '../../shared/hooks/useAgileModalManager';

type AgileRoleConfigurationGroupingMode = 'none' | 'structureType';

const ROLE_CONFIGURATION_GROUPING_OPTIONS = [
  {
    value: 'none',
    label: 'Sin grupo',
    description: 'Muestra una única lista sin separadores.',
  },
  {
    value: 'structureType',
    label: 'Tipo de estructura',
    description: 'Separa las configuraciones por tipo de estructura.',
  },
] satisfies readonly DataTableGroupingOption<AgileRoleConfigurationGroupingMode>[];

const STRUCTURE_TYPE_GROUPS = AGILE_STRUCTURE_KINDS.map((structureType) => ({
  type: structureType,
  title: agileStructureLabel(structureType, true),
})) satisfies readonly DataTableGroupDefinition<AgileStructureKind>[];

export function AgileRoleConfigurationsPage({ pageSize = 10 }: { pageSize?: number } = {}) {
  const permissions = useAgileConfigurationPermissions();
  if (!permissions.read) {
    return <PageContainer><p role="status">No tenés permiso para consultar configuraciones de Roles Agile.</p></PageContainer>;
  }
  return <AgileRoleConfigurationsPageCatalog pageSize={pageSize} permissions={permissions} />;
}

function AgileRoleConfigurationsPageCatalog({ pageSize, permissions }: {
  pageSize: number;
  permissions: ReturnType<typeof useAgileConfigurationPermissions>;
}) {
  const query = useAgileRoleConfigurationsQuery(pageSize);
  const [groupingMode, setGroupingMode] = useState<AgileRoleConfigurationGroupingMode>('structureType');
  const { manager } = useAgileModalManager<AgileRoleConfigurationSummary>('roleConfigurationId', {
    items: query.items,
    ready: !query.loading,
    canEdit: permissions.update,
    canCreate: permissions.create,
  });
  const statusMutation = useAgileRoleConfigurationStatusMutation();
  const deletion = useAgileRoleConfigurationDelete(() => {
    void manager.closeModalReplacing(true);
  });
  const columns = useMemo<GridColDef<AgileRoleConfigurationSummary>[]>(() => [
    {
      field: 'agileRoleName',
      headerName: 'Rol Agile',
      renderHeader: () => <SortableColumnButton label="Rol Agile" field="agileRole" sort={query.sort} onSort={query.changeSort} />,
      flex: 1,
      minWidth: 230,
      renderCell: params => (
        <CellTextStack primary={params.row.agileRoleName} secondary={params.row.agileRoleCode} />
      ),
    },
    {
      field: 'structureType',
      headerName: 'Tipo de estructura',
      renderHeader: () => <SortableColumnButton label="Tipo de estructura" field="structureType" sort={query.sort} onSort={query.changeSort} />,
      width: 160,
      renderCell: params => (
        <Pill variant="slate" size="xs" showIcon={false}>
          {agileStructureLabel(params.row.structureType)}
        </Pill>
      ),
    },
    {
      field: 'structureName',
      headerName: 'Estructura',
      renderHeader: () => <SortableColumnButton label="Estructura" field="structure" sort={query.sort} onSort={query.changeSort} />,
      flex: 1,
      minWidth: 220,
      renderCell: params => (
        <CellTextStack
          primary={params.row.structureName}
          primaryClassName="text-sm font-normal text-primary-color"
          wrap
        />
      ),
    },
    {
      field: 'technicalAccess',
      sortable: false,
      headerName: 'Acceso técnico',
      flex: 1,
      minWidth: 160,
      renderCell: params => (
        <TechnicalAccessCell
          rolesCount={params.row.technicalRoleCount}
          permissionsCount={params.row.technicalPermissionCount}
        />
      ),
    },
    {
      field: 'assignedPeople',
      headerName: 'Identidades vigentes',
      renderHeader: () => <SortableColumnButton label="Identidades vigentes" field="assignedPeople" sort={query.sort} onSort={query.changeSort} />,
      minWidth: 125,
      flex: 1,
      renderCell: params => <PersonCountCell count={params.row.assignedPeople} />,
    },
    createGovernanceTasksColumn<AgileRoleConfigurationSummary>({ getOperations: row => row.pendingOperations ?? row.governedOperations }),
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
      field: 'actions', headerName: '', width: 70, sortable: false, filterable: false,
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

  const rowGrouping = useMemo<DataTableRowGrouping<AgileRoleConfigurationSummary> | undefined>(
    () => groupingMode === 'structureType'
      ? {
        getRowType: row => row.structureType,
        groups: STRUCTURE_TYPE_GROUPS,
      }
      : undefined,
    [groupingMode],
  );

  return (
    <PageContainer>
      <SplitLayout<AgileRoleConfigurationSummary>
        pageHeader={<PageHeader
          title="Asignación de Roles Agile"
          description="Define qué Rol Agile aplica en cada estructura y qué acceso técnico deriva."
          icon={<UserCardIconBadge icon={<Settings2 size={20} />} textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]" bgColor="bg-[#e4eafd]" />}
        />}
        breadcrumbActionsSlot={(
          <AgileCatalogExportAction
            reportCode="LIST_AGILE_ROLE_CONFIGURATIONS"
            title="Listado de asignaciones de Roles Agile"
            columns={agileRoleConfigurationListColumns}
            total={query.total}
            loading={query.loading}
            filters={query.reportContext}
          />
        )}
        rows={query.items}
        loading={query.loading}
        columns={columns}
        getRowId={row => row.id}
        getItemTitle={row => `${row.agileRoleName} · ${row.structureName}`}
        total={query.total}
        page={query.page}
        pageSize={query.pageSize}
        onPageChange={query.onPageChange}
        manager={manager}
        rowGrouping={rowGrouping}
        rowHeight="auto"
        createAction={permissions.create ? { label: 'Crear', tooltip: 'Crear configuración' } : undefined}
        layoutMode="modal"
        hasTabs
        modalMinHeight="small"
        modalHeight="auto"
        modalWidth="medium"
        expandedMaxWidth="wide"
        entitySingular="configuración"
        entityPlural="configuraciones"
        paginationMode="normal"
        searchSlot={<SearchInput value={query.search} onSearchChange={query.setSearch} placeholder="Buscar por estructura o Rol Agile..." />}
        filterSlot={<AgileStatusFilter value={query.statusFilter} onChange={query.setStatusFilter} />}
        hasActiveFilters={query.statusFilter !== 'all'}
        onClearFilters={() => {
          query.setSearch('');
          query.setStatusFilter('all');
        }}
        actionsSlot={(
          <div className="flex items-center gap-1.5">
            <DataTableGroupingControl
              value={groupingMode}
              options={ROLE_CONFIGURATION_GROUPING_OPTIONS}
              onChange={setGroupingMode}
            />
            <RefreshButton onRefresh={query.refresh} loading={query.refreshing} />
          </div>
        )}
        showColumnHeaders
        showListHeader={false}
        createSlot={permissions.create || manager.isCreating ? <AgileRoleConfigurationCreate onCreated={() => void manager.closeModalReplacing(true)} onCancel={() => void manager.closeModal()} /> : undefined}
        editSlot={item => (
          <AgileRoleConfigurationEdit
            key={item.id}
            id={item.id}
            reference={manager.selectedItem}
            isEditing={manager.isEditing}
            onIsEditingChange={manager.setIsEditing}
            onDelete={permissions.delete ? configuration => void deletion.handleDelete(configuration) : undefined}
          />
        )}
      />
    </PageContainer>
  );
}

export default AgileRoleConfigurationsPage;
