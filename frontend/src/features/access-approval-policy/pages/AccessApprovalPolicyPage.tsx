import { useCatalogPermissions } from '@/features/auth/useCatalogPermissions';
import { useMemo } from "react";
import type { GridColDef } from "@mui/x-data-grid";
import { Box, FileCheck, Workflow } from "lucide-react";
import { StatusIndicatorPill } from "@/components/PriorityPill";
import { IconBadge } from "@/components/svgIcon/svgIcon";
import { DeleteButton, EditButton, StatusToggleButton } from "@/components/shared/actions/TableActions";
import { TableButtonDropdown } from "@/components/shared/tables/TableButtonDropdown";
import { CellTextStack } from "@/shared/ui/CellTextStack/CellTextStack";
import { RefreshButton } from "@/shared/ui/Buttons/RefreshButton";
import { SortableColumnButton } from "@/shared/ui/DataTable/SortableHeader";
import { PillGroup } from "@/shared/ui/FilterBar/PillGroup";
import { SearchInput } from "@/shared/ui/Inputs/ExpandableSearchInput";
import { PageContainer } from "@/shared/ui/PageContainer/PageContainer";
import { PageHeader } from "@/shared/ui/PageHeader/PageHeader";
import { SplitLayout } from "@/shared/ui/SplitLayout/SplitLayout";
import { useModalManager } from "@/shared/ui/SplitLayout/useModalManager";
import { useCatalogModalNavigation } from "@/shared/hooks/useCatalogModalNavigation";
import { TableFilters, type TableFilterDefinition } from "@/shared/ui/TableFilters";
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { policyAdministrationReasonPolicy } from '@/shared/governed-operations/governancePolicyModel';
import { useRelatedListPendingStates } from '@/shared/governed-operations/useRelatedListPendingStates';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { createGovernanceTasksColumn } from '@/shared/ui/GovernedOperationStatusPill';
import { governedQueryReadiness } from '@/shared/governed-operations/governedEntityState';
import { ApprovalPolicyForm } from "../components/ApprovalPolicyForm";
import { ApprovalPolicyEditor } from "../components/ApprovalPolicyEditor";
import { ActionGovernanceOperationsCell } from "../components/ActionGovernanceOperationsCell";
import {
  actionGovernanceEntityTypes,
  actionGovernanceEntityLabel,
  actionGovernanceOperationLabel,
} from "../domain/actionGovernancePresentation";
import type {
  ActionGovernancePolicy,
  GovernancePolicyStatus,
} from "../domain/accessApprovalPolicyTypes";
import { isPolicyOperationOwner, selectedPolicyOperations } from '../domain/accessApprovalPolicyTypes';
import { useAccessApprovalPoliciesQuery } from "../hooks/useAccessApprovalPoliciesQuery";
import { useAccessApprovalPolicyDelete } from "../hooks/useAccessApprovalPolicyDelete";
import { useAccessApprovalPolicySave } from "../hooks/useAccessApprovalPolicySave";
import { useAccessApprovalPolicyStatusMutation } from "../hooks/useAccessApprovalPolicyStatusMutation";
import { DEFAULT_PAGE_SIZE, type PageSizeProps } from '@/shared/pagination';
import { CatalogReportExportAction } from '@/features/reports-catalog/components/CatalogReportExportAction';
import { actionGovernancePolicyListColumns } from '@/features/reports-catalog/report-columns/governanceAndCertificationListColumns';

export function AccessApprovalPolicyPage({ pageSize = DEFAULT_PAGE_SIZE }: PageSizeProps = {}) {
  const permissions = useCatalogPermissions('ActionGovernancePolicy');
  if (!permissions.read) return <PageContainer><p role="status">No tenés permiso para consultar estas políticas.</p></PageContainer>;
  return <AccessApprovalPolicyPageContent pageSize={pageSize} permissions={permissions} />;
}

function AccessApprovalPolicyPageContent({ pageSize, permissions }: { pageSize: number; permissions: ReturnType<typeof useCatalogPermissions> }) {
  const modal = useModalManager<ActionGovernancePolicy>();
  const {
    selectEntity: selectPolicy,
    clearSelection: clearPolicySelection,
    manager: navigationManager,
    closeModal: closePolicyModal,
    setEditing: setPolicyEditing,
  } = useCatalogModalNavigation('actionGovernancePolicyId', modal, permissions.update);
  const policies = useAccessApprovalPoliciesQuery(pageSize);
  const pendingStates = useRelatedListPendingStates('ActionGovernancePolicy', policies.items.map(item => item.id), true);
  const saveAction = useAccessApprovalPolicySave();
  const statusAction = useAccessApprovalPolicyStatusMutation();
  const deleteAction = useAccessApprovalPolicyDelete();
  const pendingId = statusAction.pendingId ?? deleteAction.pendingId;
  const entityFilterOptions = useMemo(() => (
    actionGovernanceEntityTypes(policies.actionPolicies.filter(isPolicyOperationOwner)).map(entityType => ({
      label: actionGovernanceEntityLabel(entityType),
      value: entityType,
    }))
  ), [policies.actionPolicies]);
  const operationFilterOptions = useMemo(() => {
    const source = policies.actionPolicies.filter(action => isPolicyOperationOwner(action)
      && (policies.entityFilter === 'all' || action.entityType === policies.entityFilter));
    const actionsByOperation = new Map<string, (typeof source)[number]>();
    source.forEach(action => {
      if (!actionsByOperation.has(action.operationType)) {
        actionsByOperation.set(action.operationType, action);
      }
    });
    return Array.from(actionsByOperation.values())
      .map(action => ({
        label: actionGovernanceOperationLabel(
          action.entityType,
          action.operationType,
          action.operationLabel,
        ),
        value: action.operationType,
      }))
      .sort((left, right) => left.label.localeCompare(right.label, 'es', { sensitivity: 'base' }));
  }, [policies.actionPolicies, policies.entityFilter]);
  const operationLabels = useMemo(() => new Map(
    policies.actionPolicies.map(action => [
      `${action.entityType}/${action.operationType}`,
      actionGovernanceOperationLabel(action.entityType, action.operationType, action.operationLabel),
    ]),
  ), [policies.actionPolicies]);
  const tableFilters = useMemo<TableFilterDefinition[]>(() => [
    {
      kind: 'single-select',
      id: 'entity-type',
      label: 'Entidad',
      icon: <Box />,
      value: policies.entityFilter === 'all' ? '' : policies.entityFilter,
      emptyValue: '',
      options: entityFilterOptions,
      onValueChange: value => policies.setEntityFilter(value || 'all'),
      buscador: true,
      searchPlaceholder: 'Buscar entidad...',
    },
    {
      kind: 'single-select',
      id: 'operation-type',
      label: 'Operación',
      icon: <Workflow />,
      value: policies.operationFilter === 'all' ? '' : policies.operationFilter,
      emptyValue: '',
      options: operationFilterOptions,
      onValueChange: value => policies.setOperationFilter(value || 'all'),
      buscador: true,
      searchPlaceholder: 'Buscar operación...',
    },
  ], [entityFilterOptions, operationFilterOptions, policies.entityFilter, policies.operationFilter,
    policies.setEntityFilter, policies.setOperationFilter]);

  async function toggleStatus(row: ActionGovernancePolicy) {
    const activating = row.status !== "Active";
    if (activating ? !permissions.activate : !permissions.deactivate) return;
    const policy = policyAdministrationReasonPolicy(policies.actionPolicies, 'ActionGovernancePolicy',
      [activating ? 'Activate' : 'Deactivate'], policies.generalOperationReasonMode);
    if (!policy) return;
    const reason = await confirmOperationReason('edit', policy, '', () => { },
      {
        title: activating ? 'Activar política' : 'Desactivar política',
        confirmLabel: activating ? 'Activar' : 'Desactivar',
        message: activating ? `¿Activar la política ${row.name}?` : `¿Desactivar la política ${row.name}?`
      });
    if (reason === null) return;
    await statusAction.toggleStatus(row, reason.trim() || null);
  }

  async function remove(row: ActionGovernancePolicy) {
    if (!permissions.delete) return;
    const policy = policyAdministrationReasonPolicy(policies.actionPolicies, 'ActionGovernancePolicy', ['Delete'], policies.generalOperationReasonMode);
    if (!policy) return;
    const reason = await confirmOperationReason('edit', policy, '', () => { },
      {
        title: 'Eliminar política', confirmLabel: 'Eliminar',
        message: `¿Eliminar la política ${row.code} · ${row.name}? El cambio seguirá la política de eliminación vigente.`
      });
    if (reason === null) return;
    await deleteAction.removePolicy(row, reason.trim() || null);
  }

  const columns = useMemo<GridColDef<ActionGovernancePolicy>[]>(() => [
    {
      field: "name",
      headerName: "Nombre",
      renderHeader: () => (
        <SortableColumnButton label="Nombre" field="name" sort={policies.sort} onSort={policies.changeSort} />
      ),
      minWidth: 240,
      flex: 1,
      renderCell: ({ row }) => <CellTextStack primary={row.name} secondary={row.code} />,
    },
    {
      field: "entityType",
      headerName: "Entidad",
      renderHeader: () => (
        <SortableColumnButton label="Entidad" field="entityType" sort={policies.sort} onSort={policies.changeSort} />
      ),
      minWidth: 210,
      flex: 1,
      renderCell: ({ row }) => <span className="text-sm font-normal">{actionGovernanceEntityLabel(row.entityType)}</span>,
    },
    {
      field: "operationType",
      headerName: "Operación",
      renderHeader: () => (
        <SortableColumnButton label="Operación" field="operationType" sort={policies.sort} onSort={policies.changeSort} />
      ),
      minWidth: 210,
      flex: 1,
      renderCell: ({ row }) => (
        <ActionGovernanceOperationsCell
          entityType={row.entityType}
          operationTypes={selectedPolicyOperations(row)}
          labels={operationLabels}
        />
      ),
    },
    {
      field: "requiredApprovalCount",
      headerName: "Requisitos",
      renderHeader: () => (
        <SortableColumnButton label="Requisitos" field="requiredApprovalCount" sort={policies.sort} onSort={policies.changeSort} />
      ),
      minWidth: 135,
      renderCell: ({ row }) => {
        const count = row.requiredApprovalCount;
        return (
          <CellTextStack
            primary={count === 0
              ? 'No requiere aprobación'
              : `Requiere ${count} ${count === 1 ? 'aprobación' : 'aprobaciones'}`}
            primaryClassName="text-sm font-normal text-primary-color truncate"
          />
        );
      },
    },
    createGovernanceTasksColumn<ActionGovernancePolicy>({ getOperations: row => pendingStates.byId.get(row.id), readiness: governedQueryReadiness(pendingStates.query) }),
    {
      field: "status",
      headerName: "Estado",
      minWidth: 100,
      width: 100,
      flex: 0,
      renderHeader: () => (
        <SortableColumnButton label="Estado" field="status" sort={policies.sort} onSort={policies.changeSort} />
      ),
      renderCell: ({ row }) => (
        <StatusIndicatorPill value={(pendingStates.statesById.get(row.id)?.creationPending ?? row.creationPending) ? 'Alta pendiente' : row.status === "Active" ? "Activo" : "Inactivo"} minimal={false} />
      ),
    },
    {
      field: "actions",
      headerName: "",
      width: 100,
      minWidth: 100,
      sortable: false,
      filterable: false,
      disableColumnMenu: true,
      renderCell: ({ row }) => {
        const pending = pendingId === String(row.id) || pendingStates.query.isFetching || pendingStates.query.isError
          || pendingStates.byId.get(row.id)?.some(hasActiveGovernedOperationWork) === true;
        return (
          <TableButtonDropdown
            headerMode="none"
            buttons={[
              permissions.update && <EditButton key="edit" disabled={pending} onClick={() => selectPolicy(String(row.id), 'edit')} />,
              (row.status === 'Active' ? permissions.deactivate : permissions.activate) && <StatusToggleButton
                key="status"
                label={row.status === "Active" ? "Desactivar" : "Activar"}
                disabled={pending || (pendingStates.statesById.get(row.id)?.creationPending ?? row.creationPending)}
                onClick={() => void toggleStatus(row)}
              />,
              permissions.delete && <DeleteButton
                key="delete"
                isDanger
                disabled={pending}
                onClick={() => void remove(row)}
              />,
            ]}
          />
        );
      },
    },
  ], [operationLabels, pendingId, policies.changeSort, policies.sort, selectPolicy, pendingStates.byId,
    pendingStates.query.isFetching, pendingStates.query.isError, policies.actionPolicies, policies.generalOperationReasonMode,
    permissions.activate, permissions.deactivate, permissions.delete, permissions.update]);

  const reportContext = useMemo<Readonly<Record<string, string>>>(() => ({
    search: policies.search.trim(),
    status: policies.statusFilter === 'all' ? '' : policies.statusFilter,
    entityType: policies.entityFilter === 'all' ? '' : policies.entityFilter,
    operationType: policies.operationFilter === 'all' ? '' : policies.operationFilter,
    sortBy: policies.sort?.field ?? 'name',
    sortDir: policies.sort?.direction ?? 'asc',
  }), [
    policies.entityFilter,
    policies.operationFilter,
    policies.search,
    policies.sort?.direction,
    policies.sort?.field,
    policies.statusFilter,
  ]);

  return (
    <PageContainer>
      <SplitLayout<ActionGovernancePolicy>
        pageHeader={(
          <PageHeader
            title="Gobierno de cambios"
            description="Define cómo se ejecutan y aprueban las operaciones gobernadas de la aplicación."
            icon={<IconBadge icon={<FileCheck size={20} />} textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]" bgColor="bg-[#e4eafd]" className="rounded-lg shrink-0" />}
          />
        )}
        breadcrumbActionsSlot={
          <CatalogReportExportAction
            reportCode="LIST_ACTION_GOVERNANCE_POLICIES"
            title="Listado de Políticas de gobierno de cambios"
            columns={actionGovernancePolicyListColumns}
            total={policies.total}
            loading={policies.loading}
            filters={reportContext}
          />
        }
        rows={policies.items}
        columns={columns}
        rowHeight="auto"
        getRowId={row => row.id}
        loading={policies.loading}
        total={policies.total}
        page={policies.page}
        pageSize={policies.pageSize}
        onPageChange={policies.onPageChange}
        manager={navigationManager}
        onSelect={item => {
          if (item) selectPolicy(String(item.id), 'view');
          else clearPolicySelection();
        }}
        createAction={permissions.create ? { label: "Crear", tooltip: "Crear política de aprobación" } : undefined}
        layoutMode="modal"
        modalMinHeight={540}
        modalHeight="auto"
        modalWidth="standard"
        hasTabs
        paginationMode="normal"
        showColumnHeaders
        showListHeader={false}
        searchSlot={(
          <SearchInput
            value={policies.search}
            onSearchChange={policies.setSearch}
            placeholder="Buscar políticas..."
          />
        )}
        filterSlot={(
          <div className="flex flex-nowrap items-center gap-2">
            <PillGroup groups={{
              id: "status",
              options: [
                { label: "Todos", value: "all" },
                { label: "Activos", value: "Active" },
                { label: "Inactivos", value: "Inactive" },
              ],
              value: policies.statusFilter,
              onChange: value => policies.setStatusFilter(value as "all" | GovernancePolicyStatus),
            }} />
            <TableFilters filters={tableFilters} />
          </div>
        )}
        actionsSlot={<RefreshButton onRefresh={policies.refresh} loading={policies.refreshing} />}
        createSlot={permissions.create ? (
          <ApprovalPolicyForm
            actionPolicies={policies.actionPolicies}
            generalReasonMode={policies.generalOperationReasonMode}
            busy={saveAction.isSaving}
            onCancel={() => { void navigationManager.closeModal(); }}
            onSavePolicy={saveAction.savePolicy}
          />
        ) : undefined}
        editSlot={item => {
          const targetId = modal.selectedId ?? item.id;
          const placeholder = typeof item.code === 'string' ? item : undefined;
          return (
            <ApprovalPolicyEditor
              key={String(targetId)}
              id={targetId}
              placeholder={placeholder}
              actionPolicies={policies.actionPolicies}
              generalReasonMode={policies.generalOperationReasonMode}
              busy={saveAction.isSaving}
              onCancel={() => { void closePolicyModal(); }}
              onSavePolicy={saveAction.savePolicy}
              isEditing={modal.isEditing}
              canEdit={permissions.update}
              onIsEditingChange={setPolicyEditing}
            />
          );
        }}
      />
    </PageContainer>
  );
}
