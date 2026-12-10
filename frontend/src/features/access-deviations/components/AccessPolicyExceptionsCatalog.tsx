import { useResourcePermission } from '@/features/auth/AuthContext';
import { useCallback, useEffect, useMemo } from 'react';
import { mergePreservingGovernedEntityMetadata } from '@/shared/governed-operations/governedEntityState';
import { useRememberedViewState } from '@/shared/hooks/useRememberedViewState';
import type { EntityId } from '@/shared/entityId';
import { useModalSelection } from '@/shared/hooks/useModalSelection';
import type { DataTableRowGrouping } from '@/shared/ui/DataTable';
import { DataTableGroupingControl } from '@/shared/ui/DataTable';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import PillGroup from '@/shared/ui/FilterBar/PillGroup';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { useModalManager } from '@/shared/ui/SplitLayout/useModalManager';
import type { AccessPolicyException } from '../domain/accessPolicyExceptionTypes';
import {
  ACCESS_POLICY_EXCEPTION_STATUSES,
  type AccessPolicyExceptionStatusFilter,
} from '../domain/accessPolicyExceptionPresentation';
import { useAccessPolicyExceptionsQuery } from '../hooks/useAccessPolicyExceptionsQuery';
import { getAccessPolicyExceptionColumns } from './accessPolicyExceptionColumns';
import { AccessPolicyExceptionDetail } from './AccessPolicyExceptionDetail';
import {
  ACCESS_POLICY_EXCEPTION_GROUPING_OPTIONS,
  ACCESS_POLICY_EXCEPTION_STATUS_GROUPS,
  resolveAccessPolicyExceptionStatus,
  type AccessPolicyExceptionGroupingMode,
} from './accessPolicyExceptionGrouping';
import { CatalogReportExportAction } from '@/features/reports-catalog/components/CatalogReportExportAction';
import { accessPolicyExceptionListColumns } from '@/features/reports-catalog/report-columns/governanceAndCertificationListColumns';

interface AccessPolicyExceptionsCatalogProps {
  initialPageSize?: number;
  selectedExceptionId?: EntityId | null;
  onSelectException: (exceptionId: EntityId) => void;
  onCloseException: () => void;
}

export function AccessPolicyExceptionsCatalog({
  initialPageSize,
  selectedExceptionId,
  onSelectException,
  onCloseException,
}: AccessPolicyExceptionsCatalogProps) {
  const canRevoke = useResourcePermission('AccessPolicyException.Revoke');
  const exceptionsQuery = useAccessPolicyExceptionsQuery(initialPageSize);
  const modalManager = useModalManager<AccessPolicyException>();
  const [groupingMode, setGroupingMode] = useRememberedViewState<AccessPolicyExceptionGroupingMode>(
    'access-deviations:exceptions:grouping',
    'none',
  );
  const selectionManager = useMemo(() => ({
    openViewById: async (id: EntityId) => {
      if (
        modalManager.isViewing
        && String(modalManager.selectedId) === String(id)
        && String(modalManager.selectedItem?.id) === String(id)
      ) {
        return true;
      }
      const item = await exceptionsQuery.getById(id);
      if (!item) {
        onCloseException();
        return false;
      }
      return modalManager.openView(item);
    },
    openEditById: modalManager.openEditById,
    closeModal: modalManager.closeModal,
  }), [exceptionsQuery.getById, modalManager, onCloseException]);
  // La fila sólo elige el ID. La ficha se abre tras consultar su detalle actual.
  const navigationManager = useMemo(() => ({
    ...modalManager,
    openView: async (_item: AccessPolicyException) => true,
  }), [modalManager]);

  useEffect(() => {
    const selected = modalManager.selectedItem;
    if (!selected || !modalManager.isOpen) return;
    const current = exceptionsQuery.items.find(item => String(item.id) === String(selected.id));
    if (!current) return;
    const synchronized = mergePreservingGovernedEntityMetadata(current, selected);
    if (synchronized !== selected) modalManager.setSelectedItem(synchronized);
  }, [exceptionsQuery.items, modalManager.isOpen, modalManager.selectedItem, modalManager.setSelectedItem]);

  useModalSelection({
    manager: selectionManager,
    id: selectedExceptionId ?? null,
    mode: selectedExceptionId ? 'view' : null,
    ready: !exceptionsQuery.isLoading,
    closeWhenUnselected: true,
  });

  const revoke = useCallback(async (item: AccessPolicyException): Promise<boolean> => {
    if (!canRevoke) return false;
    const succeeded = await exceptionsQuery.revoke(item);
    if (succeeded && modalManager.isOpen && modalManager.selectedId === item.id) {
      const closed = await modalManager.closeModal(true);
      if (closed) onCloseException();
    }
    return succeeded;
  }, [canRevoke, exceptionsQuery.revoke, modalManager, onCloseException]);

  const columns = useMemo(
    () => getAccessPolicyExceptionColumns({
      busyId: exceptionsQuery.busyId,
      revokeReady: canRevoke && exceptionsQuery.revokeReady,
      sort: exceptionsQuery.sort,
      onSort: exceptionsQuery.changeSort,
      onOpen: item => onSelectException(item.id),
      onRevoke: item => void revoke(item),
    }),
    [
      exceptionsQuery.busyId,
      canRevoke,
      exceptionsQuery.revokeReady,
      exceptionsQuery.sort,
      exceptionsQuery.changeSort,
      modalManager,
      onSelectException,
      revoke,
    ],
  );

  const rowGrouping = useMemo<DataTableRowGrouping<AccessPolicyException> | undefined>(
    () => groupingMode === 'status'
      ? {
          getRowType: resolveAccessPolicyExceptionStatus,
          groups: ACCESS_POLICY_EXCEPTION_STATUS_GROUPS,
        }
      : undefined,
    [groupingMode],
  );

  return (
    <div className="flex min-h-0 flex-1 flex-col">
      <SplitLayout<AccessPolicyException>
        rows={exceptionsQuery.items}
        loading={exceptionsQuery.loading}
        columns={columns}
        getRowId={row => row.id}
        getItemTitle={row => row.justification || 'Excepción de acceso'}
        total={exceptionsQuery.total}
        page={exceptionsQuery.page}
        pageSize={exceptionsQuery.pageSize}
        onPageChange={exceptionsQuery.changePage}
        manager={navigationManager}
        onSelect={(item) => {
          if (item) onSelectException(item.id);
          else onCloseException();
        }}
        rowGrouping={rowGrouping}
        layoutMode="drawer"
        showNavigationInDetailHeader
        entitySingular="excepción de acceso"
        entityPlural="excepciones de acceso"
        breadcrumbActionsSlot={
          <CatalogReportExportAction
            reportCode="LIST_ACCESS_POLICY_EXCEPTIONS"
            title="Listado de Excepciones de acceso"
            columns={accessPolicyExceptionListColumns}
            total={exceptionsQuery.total}
            loading={exceptionsQuery.loading}
            filters={{
              search: exceptionsQuery.search.trim(),
              status: exceptionsQuery.statusFilter === 'all' ? '' : exceptionsQuery.statusFilter,
              sortBy: exceptionsQuery.sort?.field ?? 'createdAt',
              sortDir: exceptionsQuery.sort?.direction ?? 'desc',
            }}
          />
        }
        paginationMode="normal"
        showListHeader={false}
        searchSlot={
          <SearchInput
            value={exceptionsQuery.search}
            onSearchChange={exceptionsQuery.setSearch}
            placeholder="Buscar por justificación o estado..."
          />
        }
        filterSlot={
          <PillGroup
            maxVisible={3}
            groups={{
              id: 'access-policy-exception-status',
              options: [
                { label: 'Todos', value: 'all' },
                { label: 'Pendientes de aprobación', value: ACCESS_POLICY_EXCEPTION_STATUSES.PendingApproval },
                { label: 'Pendientes de aplicación', value: ACCESS_POLICY_EXCEPTION_STATUSES.PendingApplication },
                { label: 'Propuestas', value: ACCESS_POLICY_EXCEPTION_STATUSES.Proposed },
                { label: 'Vigentes', value: ACCESS_POLICY_EXCEPTION_STATUSES.Active },
                { label: 'Revocadas', value: ACCESS_POLICY_EXCEPTION_STATUSES.Revoked },
              ],
              value: exceptionsQuery.statusFilter,
              onChange: value => exceptionsQuery.setStatusFilter(
                value as AccessPolicyExceptionStatusFilter,
              ),
            }}
          />
        }
        actionsSlot={
          <div className="flex items-center gap-1.5">
            <DataTableGroupingControl
              value={groupingMode}
              options={ACCESS_POLICY_EXCEPTION_GROUPING_OPTIONS}
              onChange={setGroupingMode}
            />
            <RefreshButton
              onRefresh={exceptionsQuery.refresh}
              loading={exceptionsQuery.isFetching}
            />
          </div>
        }
        editTitle="Excepción de acceso"
        editSlot={item => (
          <AccessPolicyExceptionDetail
            item={item}
            busy={exceptionsQuery.busyId === item.id}
            revokeReady={canRevoke && exceptionsQuery.revokeReady}
            onRevoke={revoke}
          />
        )}
      />
    </div>
  );
}
