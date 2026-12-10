import { useCatalogPermissions } from '@/features/auth/useCatalogPermissions';
import { t } from '../../../utils/display';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { useRelatedListPendingStates } from '@/shared/governed-operations/useRelatedListPendingStates';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { createGovernanceTasksColumn } from '@/shared/ui/GovernedOperationStatusPill';
import { governedQueryReadiness } from '@/shared/governed-operations/governedEntityState';
import type { GridColDef } from '@mui/x-data-grid';
import { StatusIndicatorPill } from '@/components/PriorityPill';
import { IconBadge } from '@/components/svgIcon/svgIcon';
import { DeleteButton, EditButton, StatusToggleButton } from '@/components/shared/actions/TableActions';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { SortableColumnButton } from '@/shared/ui/DataTable/SortableHeader';
import { PillGroup } from '@/shared/ui/FilterBar/PillGroup';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { useModalManager } from '@/shared/ui/SplitLayout/useModalManager';
import { useCatalogModalNavigation } from '@/shared/hooks/useCatalogModalNavigation';
import { KeyRound, ShieldCheck, ShieldX } from 'lucide-react';
import CriticidadIndicator from '@/shared/ui/Pill/CriticidadIndicator';
import { COMPACT_DATE_COLUMN_PROPS, TableDateCell } from '@/shared/ui/DateCell/DateCell';
import {
  createCriticalityTableFilter,
  TableFilters,
  type TableFilterDefinition,
} from '@/shared/ui/TableFilters';
import { AccessGovernancePolicyEditor } from '../components/AccessGovernancePolicyEditor';
import { AccessGovernancePolicyIdentityCell } from '../components/AccessGovernancePolicyIdentityCell';
import { AccessGovernancePolicyOperationsCell } from '../components/AccessGovernancePolicyOperationsCell';
import { AccessGovernancePolicyRequirementsCell } from '../components/AccessGovernancePolicyRequirementsCell';
import { useAccessGovernancePolicyCatalogs } from '../hooks/useAccessGovernancePolicyCatalogs';
import { useAccessGovernancePolicyTechnicalScopeMaps } from '../hooks/useAccessGovernancePolicyTechnicalScopeMaps';
import { useAccessGovernancePoliciesQuery } from '../hooks/useAccessGovernancePoliciesQuery';
import { useAccessGovernancePolicyDelete } from '../hooks/useAccessGovernancePolicyDelete';
import { useAccessGovernancePolicySave } from '../hooks/useAccessGovernancePolicySave';
import { useAccessGovernancePolicyStatusMutation } from '../hooks/useAccessGovernancePolicyStatusMutation';
import {
  accessGovernancePolicyCatalogLabel as catalogLabel,
  accessGovernancePolicyPayloadFrom as payloadFrom,
  isGlobalAccessGovernancePolicy as isGlobalPolicy,
  type AccessGovernancePolicy,
  type AccessGovernancePolicyDraft,
  type AccessGovernancePolicyStatus as Status,
} from '../domain/accessGovernancePolicyModel';
import { DEFAULT_PAGE_SIZE, type PageSizeProps } from '@/shared/pagination';
import { CatalogReportExportAction } from '@/features/reports-catalog/components/CatalogReportExportAction';
import { accessGovernancePolicyListColumns } from '@/features/reports-catalog/report-columns/governanceAndCertificationListColumns';

const compactColumnSpacing = {
  cellClassName: '!px-2',
  headerClassName: '!px-2',
} as const;

const compactDateColumn = {
  ...COMPACT_DATE_COLUMN_PROPS,
  width: 100,
  minWidth: 100,
} as const;

export function AccessGovernancePoliciesPage({ pageSize = DEFAULT_PAGE_SIZE }: PageSizeProps = {}) {
  const permissions = useCatalogPermissions('AccessGovernancePolicy');
  if (!permissions.read) return <PageContainer><p role="status">No tenés permiso para consultar estas políticas.</p></PageContainer>;
  return <AccessGovernancePoliciesPageContent pageSize={pageSize} permissions={permissions} />;
}

function AccessGovernancePoliciesPageContent({ pageSize, permissions }: { pageSize: number; permissions: ReturnType<typeof useCatalogPermissions> }) {
  const modal = useModalManager<AccessGovernancePolicy>();
  const {
    selectEntity: selectPolicy,
    clearSelection: clearPolicySelection,
    manager: navigationManager,
    closeModal: closePolicyModal,
    setEditing: setPolicyEditing,
  } = useCatalogModalNavigation('accessGovernancePolicyId', modal, permissions.update);
  const policies = useAccessGovernancePoliciesQuery(pageSize);
  const pendingStates = useRelatedListPendingStates('AccessGovernancePolicy', policies.items.map(item => item.id), true);
  const isPending = (row: AccessGovernancePolicy) => pendingId === row.id || pendingStates.query.isFetching || pendingStates.query.isError
    || pendingStates.byId.get(row.id)?.some(hasActiveGovernedOperationWork) === true;
  const saveAction = useAccessGovernancePolicySave();
  const statusAction = useAccessGovernancePolicyStatusMutation();
  const deleteAction = useAccessGovernancePolicyDelete();
  const activatePolicy = useActionExecutionPolicy({ entityType: 'AccessGovernancePolicy', operationType: 'Activate' });
  const deactivatePolicy = useActionExecutionPolicy({ entityType: 'AccessGovernancePolicy', operationType: 'Deactivate' });
  const deletePolicy = useActionExecutionPolicy({ entityType: 'AccessGovernancePolicy', operationType: 'Delete' });
  const pendingId = statusAction.pendingId ?? deleteAction.pendingId;
  const catalogs = useAccessGovernancePolicyCatalogs();
  const technicalScopes = useAccessGovernancePolicyTechnicalScopeMaps(policies.items);
  const tableFilters: TableFilterDefinition[] = [
    createCriticalityTableFilter({
      id: 'minimum-criticality',
      value: policies.criticalityFilter === 'Any' ? 'all' : policies.criticalityFilter,
      onValueChange: value => policies.setCriticalityFilter(
        value as 'all' | 'Low' | 'Medium' | 'High' | 'Critical',
      ),
    }),
    {
      kind: 'single-select',
      id: 'applies-to-grant',
      label: 'Otorgamiento',
      icon: <ShieldCheck />,
      value: policies.grantFilter === 'all' ? '' : policies.grantFilter,
      emptyValue: '',
      options: [
        { label: 'Incluida', value: 'true' },
        { label: 'No incluida', value: 'false' },
      ],
      onValueChange: value => policies.setGrantFilter((value || 'all') as 'all' | 'true' | 'false'),
    },
    {
      kind: 'single-select',
      id: 'applies-to-revoke',
      label: 'Revocación',
      icon: <ShieldX />,
      value: policies.revokeFilter === 'all' ? '' : policies.revokeFilter,
      emptyValue: '',
      options: [
        { label: 'Incluida', value: 'true' },
        { label: 'No incluida', value: 'false' },
      ],
      onValueChange: value => policies.setRevokeFilter((value || 'all') as 'all' | 'true' | 'false'),
    },
  ];

  async function saveDraft(
    nextDraft: AccessGovernancePolicyDraft,
    original?: AccessGovernancePolicy,
  ) {
    return saveAction.savePolicy(nextDraft, original);
  }

  async function closeEditor() {
    return closePolicyModal();
  }

  async function changeActivation(row: AccessGovernancePolicy) {
    const activating = row.status !== 'Active';
    if (activating ? !permissions.activate : !permissions.deactivate) return;
    const globalScope = isGlobalPolicy(row);
    const policy = activating ? activatePolicy : deactivatePolicy;
    if (!policy.isReady || !policy.operationReasonMode) return;
    const reason = await confirmOperationReason('edit', { mode: policy.operationReasonMode, requiredByApproval: policy.operationReasonRequiredByApproval === true }, '', () => { }, {
      title: activating ? 'Activar política de gobierno' : 'Desactivar política de gobierno',
      confirmLabel: activating ? 'Activar' : 'Desactivar',
      message:
        activating
          ? globalScope
            ? `La política ${row.name} tiene alcance global. ¿Confirmás expresamente su activación?`
            : `¿Activar la política ${row.name}?`
          : `¿Desactivar la política ${row.name}? Se actualizarán las aprobaciones pendientes que dependan de ella.`,
    });
    if (reason === null) return;
    await statusAction.changeStatus(row, globalScope, reason.trim() || null);
  }

  async function remove(row: AccessGovernancePolicy) {
    if (!permissions.delete) return;
    if (!deletePolicy.isReady || !deletePolicy.operationReasonMode) return;
    const reason = await confirmOperationReason('edit', { mode: deletePolicy.operationReasonMode, requiredByApproval: deletePolicy.operationReasonRequiredByApproval === true }, '', () => { },
      {
        title: 'Eliminar política de gobierno', confirmLabel: 'Eliminar',
        message: `¿Eliminar la política ${row.name}? El cambio seguirá la política de eliminación vigente. Al aplicarlo se actualizarán las aprobaciones pendientes que dependan de ella.`
      });
    if (reason === null) return;
    await deleteAction.removePolicy(row, reason.trim() || null);
  }

  function scopeParts(row: AccessGovernancePolicy | ReturnType<typeof payloadFrom>) {
    const scopes = [
      row.technicalRoleId ? `Rol: ${catalogLabel(technicalScopes.roleMap.get(row.technicalRoleId)) || `#${row.technicalRoleId}`}` : '',
      row.technicalPermissionId ? `Permiso: ${catalogLabel(technicalScopes.permissionMap.get(row.technicalPermissionId)) || `#${row.technicalPermissionId}`}` : '',
      row.businessApplicationId ? `Aplicación: ${catalogLabel(catalogs.applicationMap.get(row.businessApplicationId)) || `#${row.businessApplicationId}`}` : '',
      row.technicalPlatformId ? `Plataforma: ${catalogLabel(catalogs.platformMap.get(row.technicalPlatformId)) || `#${row.technicalPlatformId}`}` : '',
      row.connectorType ? `Tipo: ${t(row.connectorType)}` : '',
      row.connectorId ? `Conector: ${catalogLabel(catalogs.connectorMap.get(row.connectorId)) || `#${row.connectorId}`}` : '',
      row.technicalAction ? `Acción: ${t(row.technicalAction)}` : '',
    ].filter(Boolean);
    return scopes.length ? scopes : ['Global'];
  }

  const columns: GridColDef<AccessGovernancePolicy>[] = [
    {
      field: 'name', headerName: 'Nombre', minWidth: 300, flex: 1,
      ...compactColumnSpacing,
      renderHeader: () => <SortableColumnButton label="Nombre" field="name" sort={policies.sort} onSort={policies.changeSort} />,
      renderCell: ({ row }) => {
        const scope = scopeParts(row).join(' · ');
        return <AccessGovernancePolicyIdentityCell name={row.name} code={row.code} scope={scope} />;
      },
    },
    {
      field: 'requiredApprovalCount', headerName: 'Requisitos', width: 180,
      ...compactColumnSpacing,
      renderHeader: () => <SortableColumnButton label="Requisitos" field="requiredApprovalCount" sort={policies.sort} onSort={policies.changeSort} />,
      renderCell: ({ row }) => (
        <AccessGovernancePolicyRequirementsCell
          approvalCount={row.requiredApprovalCount}
          requiresEvidence={row.requiresEvidence}
        />
      ),
    },
    {
      field: 'appliesToGrant', headerName: 'Otorgamiento', width: 120,
      ...compactColumnSpacing,
      renderCell: ({ row }) => (
        <AccessGovernancePolicyOperationsCell operation="grant" applies={row.appliesToGrant} />
      ),
    },
    {
      field: 'appliesToRevoke', headerName: 'Revocación', width: 120,
      ...compactColumnSpacing,
      renderCell: ({ row }) => (
        <AccessGovernancePolicyOperationsCell operation="revoke" applies={row.appliesToRevoke} />
      ),
    },
    {
      field: 'createdAt', headerName: 'Fecha creación', ...compactDateColumn, ...compactColumnSpacing,
      renderHeader: () => <SortableColumnButton label="Fecha creación" field="createdAt" sort={policies.sort} onSort={policies.changeSort} />,
      renderCell: ({ row }) => <TableDateCell value={row.createdAt} fallback="-" />,
    },
    {
      field: 'updatedAt', headerName: 'Fecha modificación', ...compactDateColumn, ...compactColumnSpacing,
      renderHeader: () => <SortableColumnButton label="Fecha modificación" field="updatedAt" sort={policies.sort} onSort={policies.changeSort} />,
      renderCell: ({ row }) => <TableDateCell value={row.updatedAt} fallback="-" />,
    },
    {
      field: 'minimumCriticality', headerName: 'Criticidad', width: 110,
      ...compactColumnSpacing,
      renderHeader: () => <SortableColumnButton label="Criticidad" field="minimumCriticality" sort={policies.sort} onSort={policies.changeSort} />,
      renderCell: ({ row }) => row.minimumCriticality
        ? <CriticidadIndicator value={row.minimumCriticality} size="sm" />
        : <span className="text-sm font-normal text-primary-color">Cualquiera</span>,
    },
    createGovernanceTasksColumn<AccessGovernancePolicy>({ getOperations: row => pendingStates.byId.get(row.id), readiness: governedQueryReadiness(pendingStates.query), columnWidth: 180 }),
    {
      field: 'status', headerName: 'Estado', width: 130, minWidth: 130,
      ...compactColumnSpacing,
      renderHeader: () => <SortableColumnButton label="Estado" field="status" sort={policies.sort} onSort={policies.changeSort} />,
      renderCell: ({ row }) => <StatusIndicatorPill value={(pendingStates.statesById.get(row.id)?.creationPending ?? row.creationPending) ? 'Alta pendiente' : row.status === 'Active' ? 'Activo' : 'Inactivo'} minimal={false} />,
    },
    {
      field: 'actions', headerName: '', width: 100, minWidth: 100, sortable: false, filterable: false, disableColumnMenu: true,
      ...compactColumnSpacing,
      renderCell: ({ row }) => <TableButtonDropdown headerMode="none" buttons={[
        permissions.update && <EditButton key="edit" disabled={isPending(row)} onClick={() => selectPolicy(String(row.id), 'edit')} />,
        (row.status === 'Active' ? permissions.deactivate : permissions.activate) && <StatusToggleButton key="status" label={row.status === 'Active' ? 'Desactivar' : 'Activar'} disabled={isPending(row) || (pendingStates.statesById.get(row.id)?.creationPending ?? row.creationPending)} onClick={() => void changeActivation(row)} />,
        permissions.delete && <DeleteButton key="delete" isDanger disabled={isPending(row)} onClick={() => void remove(row)} />,
      ]} />,
    },
  ];

  const reportContext: Readonly<Record<string, string>> = {
    search: policies.search.trim(),
    status: policies.statusFilter === 'all' ? '' : policies.statusFilter,
    minimumCriticality: policies.criticalityFilter === 'all' || policies.criticalityFilter === 'Any' ? '' : policies.criticalityFilter,
    appliesToGrant: policies.grantFilter === 'all' ? '' : policies.grantFilter,
    appliesToRevoke: policies.revokeFilter === 'all' ? '' : policies.revokeFilter,
    sortBy: policies.sort?.field ?? 'name',
    sortDir: policies.sort?.direction ?? 'asc',
  };

  return <PageContainer>
    <SplitLayout<AccessGovernancePolicy>
      pageHeader={<PageHeader title="Gobierno de accesos" description="Define los requisitos de aprobación, justificación y evidencia para otorgar o revocar accesos." icon={<IconBadge icon={<KeyRound size={20} />} textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]" bgColor="bg-[#e4eafd]" className="rounded-lg shrink-0" />} />}
      breadcrumbActionsSlot={
        <CatalogReportExportAction
          reportCode="LIST_ACCESS_GOVERNANCE_POLICIES"
          title="Listado de Políticas de gobierno de accesos"
          columns={accessGovernancePolicyListColumns}
          total={policies.total}
          loading={policies.loading}
          filters={reportContext}
        />
      }
      rows={policies.items}
      columns={columns}
      getRowId={row => row.id}
      total={policies.total}
      page={policies.page}
      pageSize={policies.pageSize}
      onPageChange={policies.onPageChange}
      loading={policies.loading}
      manager={navigationManager}
      onSelect={item => {
        if (item) selectPolicy(String(item.id), 'view');
        else clearPolicySelection();
      }}
      createAction={permissions.create ? { label: 'Crear', tooltip: 'Crear política de gobierno de acceso' } : undefined}
      layoutMode="modal"
      modalMinHeight={540}
      modalHeight="auto"
      modalWidth="medium"
      hasTabs
      paginationMode="normal"
      showColumnHeaders
      showListHeader={false}
      searchSlot={<SearchInput value={policies.search} onSearchChange={policies.setSearch} placeholder="Buscar políticas..." />}
      filterSlot={(
        <div className="flex flex-nowrap items-center gap-2">
          <PillGroup groups={{ id: 'status', value: policies.statusFilter, onChange: value => policies.setStatusFilter(value as 'all' | Status), options: [{ label: 'Todos', value: 'all' }, { label: 'Activos', value: 'Active' }, { label: 'Inactivos', value: 'Inactive' }] }} />
          <TableFilters filters={tableFilters} />
        </div>
      )}
      actionsSlot={<RefreshButton onRefresh={policies.refresh} loading={policies.refreshing} />}
      createSlot={permissions.create ? () => (
        <AccessGovernancePolicyEditor
          policyId={null}
          onSubmit={saveDraft}
          onClose={closeEditor}
        />
      ) : undefined}
      editSlot={item => {
        const targetId = modal.selectedId ?? item.id;
        const placeholder = typeof item.code === 'string' ? item : undefined;
        return (
          <AccessGovernancePolicyEditor
            key={String(targetId)}
            policyId={targetId}
            placeholder={placeholder}
            onSubmit={saveDraft}
            onClose={closeEditor}
            isEditing={modal.isEditing}
            canEdit={permissions.update}
            onIsEditingChange={setPolicyEditing}
          />
        );
      }}
    />
  </PageContainer>;
}
