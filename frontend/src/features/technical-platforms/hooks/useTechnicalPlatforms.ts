import { visibleEntityOperations } from '@/shared/governed-operations/governedEntityState';
import { governedOperationStatusLabel } from '@/shared/ui/GovernedOperationStatusPill/GovernedOperationStatusPill';
import { useEffect, useRef, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useModalManager } from '@/shared/ui/SplitLayout/useModalManager';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { governedOperationFallbackInterval } from '@/shared/governed-operations/governedOperationFallback';
import { governedOperationPagedQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import { useCatalogEntityNavigation } from '@/shared/hooks/useCatalogEntityNavigation';
import { useCatalogModalCoordinator } from '@/shared/hooks/useCatalogModalNavigation';
import { tableQueryLoading } from '@/shared/query/tableQueryLoading';
import type { TechnicalPlatform, SaveTechnicalPlatformRequest } from '../api/technicalPlatformContracts';
import { createTechnicalPlatform, deleteTechnicalPlatform, listTechnicalPlatforms, loadTechnicalPlatformRecords, updateTechnicalPlatform } from '../api/technicalPlatformsRepository';
import { useTechnicalPlatformQuery } from './useTechnicalPlatformQuery';
import { criticalityLabel, platformOwnerLabel, platformTypeLabel, type TechnicalPlatformSortColumn, type TechnicalPlatformStatusFilter } from '../domain/technicalPlatformModel';
import { DEFAULT_PAGE_SIZE } from '@/shared/pagination';
import { canEditCatalogItem, useCatalogPermissions } from '@/features/auth/useCatalogPermissions';

function escapeCsv(value: string) { return /[",\n]/.test(value) ? `"${value.replace(/"/g, '""')}"` : value; }

export function useTechnicalPlatforms(initialPageSize = DEFAULT_PAGE_SIZE) {
  const permissions = useCatalogPermissions('TechnicalPlatform');
  const canEdit = (item: TechnicalPlatform) => canEditCatalogItem(item, permissions);
  const canToggleStatus = (item: TechnicalPlatform) => item.status === 'Active' ? permissions.deactivate : permissions.activate;
  const queryClient = useQueryClient();
  const manager = useModalManager<TechnicalPlatform>();
  const detailQuery = useTechnicalPlatformQuery(manager.selectedId);
  const entityNavigation = useCatalogEntityNavigation('technicalPlatformId');
  const {
    selectEntity: selectTechnicalPlatform,
    clearSelection: clearTechnicalPlatformSelection,
  } = entityNavigation;
  const operationBusy = useRef(false);
  const [pendingId, setPendingId] = useState<string | null>(null);
  const [actionTarget, setActionTarget] = useState<{ item: TechnicalPlatform; kind: 'status' | 'delete' } | null>(null);
  const { notifyWarning } = useToastNotification();
  const { runTrackedOperation } = useGovernedOperationToast();
  const [search, setSearchState] = useState('');
  const [statusFilter, setStatusFilterState] = useState<TechnicalPlatformStatusFilter>('All');
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(initialPageSize);
  const [sortBy, setSortBy] = useState<TechnicalPlatformSortColumn>('name');
  const [sortDir, setSortDir] = useState<'asc' | 'desc'>('asc');
  const deletePolicy = useActionExecutionPolicy({ entityType: 'TechnicalPlatform', operationType: 'Delete' });
  const query = useQuery({
    ...DOMAIN_QUERIES.technicalPlatforms.table,
    queryKey: [...DOMAIN_QUERIES.technicalPlatforms.keys.table, { page, pageSize, search, sortBy, sortDir, statusFilter }],
    queryFn: ({ signal }) => listTechnicalPlatforms({ page, pageSize, search: search || undefined, sortBy, sortDir, status: statusFilter }, signal),
    meta: governedOperationPagedQueryMeta<TechnicalPlatform>('TechnicalPlatform', loadTechnicalPlatformRecords),
    refetchOnMount: true,
    refetchOnWindowFocus: false,
    refetchInterval: current => governedOperationFallbackInterval(current.state.data?.items.flatMap(item => visibleEntityOperations(item))),
    refetchIntervalInBackground: false,
  });
  const invalidate = () => queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.technicalPlatforms.keys.domain });
  const saveMutation = useMutation({
    mutationFn: ({ request, original }: { request: SaveTechnicalPlatformRequest; original?: TechnicalPlatform | null }) =>
      original ? updateTechnicalPlatform(original, request) : createTechnicalPlatform(request),
  });
  async function save(request: SaveTechnicalPlatformRequest, original?: TechnicalPlatform | null) {
    if (original ? !canEdit(original) : !permissions.create) return false as const;
    try {
      const result = await runTrackedOperation(saveMutation.mutateAsync({ request, original }), {
        kind: 'technicalPlatform',
        action: original ? 'update' : 'create',
        entityId: original ? String(original.id) : null,
        itemLabel: request.name.trim() || original?.name,
        errorTitle: original
          ? 'No se pudo guardar la plataforma técnica'
          : 'No se pudo crear la plataforma técnica',
      });
      if (result === false) return false as const;
      queryClient.setQueryData(DOMAIN_QUERIES.technicalPlatforms.keys.item(result.id), result);
      await invalidate();
      return result;
    } catch {
      return false as const;
    }
  }
  const blocked = (item: TechnicalPlatform) => item.deletionPending || item.governedOperations.some(hasActiveGovernedOperationWork);
  useEffect(() => {
    if (detailQuery.data) manager.setSelectedItem(detailQuery.data);
  }, [detailQuery.data, manager.setSelectedItem]);
  function openEdit(item: TechnicalPlatform) {
    if (!canEdit(item)) { openView(item); return; }
    if (blocked(item)) { notifyWarning('Hay un cambio gobernado en curso. Podés consultar la definición.'); return; }
    selectTechnicalPlatform(item.id, 'edit');
  }
  function openView(item: TechnicalPlatform) {
    selectTechnicalPlatform(item.id, 'view');
  }
  async function runAction(item: TechnicalPlatform, kind: 'status' | 'delete', operationReason: string | null) {
    if (kind === 'delete' ? !permissions.delete : !canToggleStatus(item)) return false;
    if (operationBusy.current || blocked(item) || (kind === 'delete' && !deletePolicy.isReady)) return false;
    operationBusy.current = true;
    setPendingId(item.id);
    try {
      if (kind === 'delete') {
        const result = await runTrackedOperation(
          deleteTechnicalPlatform(item.id, operationReason),
          {
            kind: 'technicalPlatform',
            action: 'delete',
            entityId: String(item.id),
            itemLabel: item.name,
            errorTitle: 'No se pudo eliminar la plataforma técnica',
          },
        );
        if (result === false) return false;
      } else {
        const activating = item.status !== 'Active';
        const result = await runTrackedOperation(
          updateTechnicalPlatform(item, { status: activating ? 'Active' : 'Inactive', operationReason }),
          {
            kind: 'technicalPlatform',
            action: activating ? 'activate' : 'deactivate',
            entityId: String(item.id),
            itemLabel: item.name,
            errorTitle: 'No se pudo cambiar el estado',
          },
        );
        if (result === false) return false;
      }
      await invalidate();
      if (kind === 'delete' && manager.selectedId === item.id) {
        await manager.closeModal(true);
        clearTechnicalPlatformSelection();
      }
      return true;
    } catch {
      return false;
    } finally {
      operationBusy.current = false;
      setPendingId(null);
    }
  }
  const { manager: navigableManager } = useCatalogModalCoordinator(
    entityNavigation,
    manager,
    { mode: entityNavigation.navigation.mode === 'edit' && !permissions.update && !permissions.create && !manager.isEditing
      ? 'view' : entityNavigation.navigation.mode },
  );
  const total = query.data?.total ?? 0;
  useEffect(() => {
    if (query.isSuccess && !query.isFetching && page > Math.max(1, Math.ceil(total / pageSize))) {
      setPage(Math.max(1, Math.ceil(total / pageSize)));
    }
  }, [total, page, pageSize, query.isSuccess, query.isFetching]);
  function exportCsv() {
    const rows = query.data?.items ?? [];
    const lines = [['Nombre', 'Tipo', 'Criticidad', 'Responsable técnico', 'Responsable funcional', 'Responsable de seguridad', 'Tareas pendientes', 'Estado'],
      ...rows.map(item => [item.name, platformTypeLabel(item.type), criticalityLabel(item.criticality),
        platformOwnerLabel(item, 'technical'), platformOwnerLabel(item, 'functional'), platformOwnerLabel(item, 'security'),
        item.governedOperations.map(governedOperationStatusLabel).join('; '), item.status === 'Active' ? 'Activo' : 'Inactivo'])];
    const url = URL.createObjectURL(new Blob(['\ufeff' + lines.map(line => line.map(escapeCsv).join(',')).join('\r\n')], { type: 'text/csv;charset=utf-8;' }));
    const link = document.createElement('a');
    link.href = url; link.download = 'plataformas-tecnicas.csv'; link.click(); URL.revokeObjectURL(url);
  }
  return {
    permissions, canEdit, canToggleStatus,
    manager: navigableManager, detailQuery, rows: query.data?.items ?? [], total, page, pageSize, search, statusFilter, sortBy, sortDir,
    loading: tableQueryLoading(query), refreshing: query.isFetching, error: query.error, pendingId,
    deleteReady: deletePolicy.isReady, save, saving: saveMutation.isPending, openEdit, openView,
    selectTechnicalPlatform, clearTechnicalPlatformSelection,
    actionTarget, closeAction: () => setActionTarget(null),
    confirmAction: (reason: string | null) => actionTarget ? runAction(actionTarget.item, actionTarget.kind, reason) : Promise.resolve(false),
    remove: (item: TechnicalPlatform) => { if (permissions.delete) setActionTarget({ item, kind: 'delete' }); },
    toggleStatus: (item: TechnicalPlatform) => { if (canToggleStatus(item)) setActionTarget({ item, kind: 'status' }); },
    setSearch: (value: string) => { setSearchState(value); setPage(1); },
    setStatusFilter: (value: TechnicalPlatformStatusFilter) => { setStatusFilterState(value); setPage(1); },
    onPageChange: (nextPage: number, size: number) => { setPageSize(size); setPage(size === pageSize ? nextPage : 1); },
    toggleSort: (field: TechnicalPlatformSortColumn) => { setPage(1); setSortBy(field); setSortDir(field === sortBy && sortDir === 'asc' ? 'desc' : 'asc'); },
    refresh: () => query.refetch(), exportCsv,
  };
}
export type TechnicalPlatformsController = ReturnType<typeof useTechnicalPlatforms>;
