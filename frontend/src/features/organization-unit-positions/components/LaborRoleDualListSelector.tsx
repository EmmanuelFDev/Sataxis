import { SELECTOR_REFRESH_OPTIONS } from '@/shared/constants/queryKeys';
import { ReactNode, useCallback, useMemo, useState } from 'react';
import { ShieldCheck } from 'lucide-react';
import { useQuery } from '@tanstack/react-query';
import {
  ListDualSelector,
  type ListSelectorItem,
  type ListDualSelectorProps,
  type SelectorPaginationMode,
} from '@/shared/ui/ItemListSelector';
import { useSelectorAppendQuery } from '@/shared/hooks/useSelectorAppendQuery';
import { governedOperationPagedQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { listLaborRoles } from '@/features/labor-roles';
import type { LaborRoleListItem } from '@/features/labor-roles';
import type { PagedResult } from '@/services/api';
import {
  laborRoleToItem,
  applyLaborRoleAvailability,
  ensureLaborRoleNavigation,
} from './LaborRoleListSelector';

export interface LaborRoleDualListSelectorProps {
  selectedIds: string[];
  selectedItems?: ListSelectorItem[];
  onSelectionChange: (ids: string[]) => void;
  disabled?: boolean;
  readOnly?: boolean;
  transferPermissions?: ListDualSelectorProps['transferPermissions'];
  maxHeight?: string | number;
  minHeight?: string | number;
  label?: string;
  subtitle?: ReactNode;
  className?: string;
  pageSize?: number;
  paginationMode?: SelectorPaginationMode;
  disabledIds?: string[];
  disabledReason?: string;
  workerPendingIds?: string[];
}

export function LaborRoleDualListSelector({
  selectedIds,
  selectedItems,
  onSelectionChange,
  disabled = false,
  readOnly = false,
  transferPermissions,
  maxHeight,
  minHeight,
  label = 'Roles Laborales',
  subtitle,
  className,
  pageSize = 20,
  paginationMode = 'infinite',
  disabledIds,
  disabledReason,
  workerPendingIds,
}: LaborRoleDualListSelectorProps) {
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);

  const mapRole = useCallback(
    (role: { id?: string | number; name?: string; code?: string }) =>
      applyLaborRoleAvailability(
        laborRoleToItem(role),
        workerPendingIds,
        disabledIds,
        disabledReason,
      ),
    [disabledIds, disabledReason, workerPendingIds],
  );

  const paginatedQuery = useQuery({
    ...SELECTOR_REFRESH_OPTIONS,
    meta: governedOperationPagedQueryMeta<LaborRoleListItem, PagedResult<LaborRoleListItem>>('LaborRole'),
    queryKey: ['labor-roles', 'dual-list-selector', 'paginated', page, pageSize, search],
    queryFn: ({ signal }) => listLaborRoles(page, pageSize, search || '', undefined, signal),
    enabled: paginationMode === 'paginated',
    staleTime: SELECTOR_REFRESH_OPTIONS.staleTime,
    gcTime: 300_000,
  });

  const appendQuery = useSelectorAppendQuery({
    queryKeyPrefix: ['labor-roles', 'dual-list-selector', 'infinite'],
    meta: governedOperationPagedQueryMeta<LaborRoleListItem, PagedResult<LaborRoleListItem>>('LaborRole'),
    fetchPage: (page: number, size: number, query: string, signal) =>
      listLaborRoles(page, size, query || '', undefined, signal),
    mapToSelectorItem: mapRole,
    pageSize,
    search,
    enabled: paginationMode === 'infinite',
    staleTime: SELECTOR_REFRESH_OPTIONS.staleTime,
    gcTime: 300_000,
  });

  const paginatedItems = useMemo(
    () => (paginatedQuery.data?.items ?? []).map(mapRole),
    [mapRole, paginatedQuery.data?.items],
  );
  const items = paginationMode === 'infinite' ? appendQuery.items : paginatedItems;
  const total = paginationMode === 'infinite'
    ? appendQuery.total
    : (paginatedQuery.data?.total ?? 0);
  const isLoading = paginationMode === 'infinite' ? appendQuery.isLoading : paginatedQuery.isLoading;
  const navigableSelectedItems = useMemo(() => selectedItems?.map(item => applyLaborRoleAvailability(
    ensureLaborRoleNavigation(item),
    workerPendingIds,
    disabledIds,
    disabledReason,
  )), [
    disabledIds,
    disabledReason,
    selectedItems,
    workerPendingIds,
  ]);

  const handleFetchAll = async (searchTerm?: string): Promise<ListSelectorItem[]> => {
    const res = await listLaborRoles(1, 200, searchTerm ?? search ?? '');
    return res.items.map((role) =>
      applyLaborRoleAvailability(
        laborRoleToItem(role),
        workerPendingIds,
        disabledIds,
        disabledReason,
      ),
    );
  };

  return (
    <ListDualSelector
      label={label}
      subtitle={subtitle}
      className={className}
      disabled={disabled || readOnly}
      transferPermissions={transferPermissions}
      items={items}
      totalAvailable={total}
      onFetchAll={handleFetchAll}
      selectedIds={selectedIds}
      selectedItems={navigableSelectedItems}
      onSelectionChange={onSelectionChange}
      maxHeight={maxHeight}
      minHeight={minHeight}
      searchPlaceholder="Buscar rol laboral..."
      search={search}
      onSearchChange={(value) => {
        setSearch(value);
        setPage(1);
      }}
      emptyIcon={<ShieldCheck className="w-6 h-6 text-placeholder-color opacity-50" />}
      emptyCreateAction="laborRole"
      pagination={paginationMode === 'paginated' ? {
        page,
        pageSize,
        totalResults: total,
        onPageChange: setPage,
      } : undefined}
      hasNextPage={paginationMode === 'infinite' ? appendQuery.hasNextPage : false}
      isFetchingNextPage={paginationMode === 'infinite' && appendQuery.isFetchingNextPage}
      fetchNextPage={paginationMode === 'infinite' ? appendQuery.fetchNextPage : undefined}
      isLoading={isLoading}
    />
  );
}
