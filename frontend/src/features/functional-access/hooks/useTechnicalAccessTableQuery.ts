import { applyGovernedEntityStates, visibleEntityOperations } from '@/shared/governed-operations/governedEntityState';
import { invalidateOrganizationCatalogs } from '@/shared/utils/invalidateOrganizationCatalogs';
import { useGovernedTerminalTransition } from '@/shared/governed-operations/useGovernedTerminalTransition';
import { useEffect, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import { useDebouncedValue } from '@/hooks/useDebouncedValue';
import { nextColumnSort, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import type { OrganizationScope } from '@/shared/api/organizationScope';
import type { TechnicalAccessEntityKind } from '../functionalAccessTypes';
import type { PagedResult } from '@/services/api';
import type { TechnicalAccessTableItem } from '@/features/catalog/technicalAccessTableTypes';
import { getTechnicalAccessTable } from '@/features/catalog/technicalAccessTableRepository';
import { DEFAULT_PAGE_SIZE } from '@/shared/pagination';
import { useRelatedListPendingStates } from '@/shared/governed-operations/useRelatedListPendingStates';
import { governedOperationPagedQueryMeta } from '@/shared/governed-operations/governedOperationQuery';

export function useTechnicalAccessTableQuery(kind: TechnicalAccessEntityKind, options: {
  enabled?: boolean;
  organizationScope?: OrganizationScope;
  initialPageSize?: number;
} = {}) {
  const [search, setSearch] = useState('');
  const debounced = useDebouncedValue(search, 300);
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(options.initialPageSize ?? DEFAULT_PAGE_SIZE);
  const [sort, setSort] = useState<ColumnSort>({ field: 'name', direction: 'asc' });
  const [statusFilter, setStatusFilter] = useState<'All' | 'Active' | 'Inactive'>('All');
  const domain = kind === 'technicalRole' ? DOMAIN_QUERIES.technicalRoles : DOMAIN_QUERIES.technicalPermissions;
  const scope = options.organizationScope;
  useEffect(() => setPage(1), [kind, debounced, scope?.type, scope?.id, scope?.includeDescendants]);
  function changeSort(field: string) { setSort(current => nextColumnSort(current, field)); setPage(1); }
  const catalogQuery = useQuery<PagedResult<TechnicalAccessTableItem>>({ ...domain.table,
    enabled: options.enabled !== false,
    refetchOnMount: 'always', refetchOnWindowFocus: false,
    meta: governedOperationPagedQueryMeta<TechnicalAccessTableItem, PagedResult<TechnicalAccessTableItem>>(
      kind === 'technicalRole' ? 'TechnicalRole' : 'TechnicalPermission',
    ),
    queryKey: scope ? [...domain.keys.organizationScopeTable, scope.type, scope.id, scope.includeDescendants ?? true, debounced, page, pageSize, statusFilter, sort]
      : [...domain.keys.table, debounced, page, pageSize, statusFilter, sort],
    queryFn: ({ signal }) => getTechnicalAccessTable({ kind, page, pageSize, search: debounced, status: statusFilter, sort, organizationScope: scope }, signal),
  });
  const sourceCatalog = catalogQuery.data ?? { items: [], total: 0, page, pageSize };
  const pendingStates = useRelatedListPendingStates(
    kind === 'technicalRole' ? 'TechnicalRole' : 'TechnicalPermission',
    sourceCatalog.items.map(item => item.id),
    options.enabled !== false && sourceCatalog.items.length > 0,
  );
  const catalog = {
    ...sourceCatalog,
    items: applyGovernedEntityStates(sourceCatalog.items, pendingStates.query.data?.states),
  };
  const { notifyError } = useToastNotification();
  useEffect(() => { if (catalogQuery.error) notifyError(catalogQuery.error, 'No se pudo cargar el catálogo técnico'); }, [catalogQuery.error, notifyError]);
  useEffect(() => { if (catalogQuery.data && catalogQuery.data.page !== page) setPage(catalogQuery.data.page); }, [catalogQuery.data, page]);
  const queryClient = useQueryClient();
  useGovernedTerminalTransition(catalog.items.flatMap(item => visibleEntityOperations(item)), async () => {
    await invalidateOrganizationCatalogs(queryClient, ['persons', 'technicalRoles', 'technicalPermissions']);
  });
  async function refresh() {
    await Promise.all([
      invalidateOrganizationCatalogs(queryClient, ['persons']),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.technicalRoles.keys.domain }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.technicalPermissions.keys.domain }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.technicalAccessResources.keys.domain }),
    ]);
  }
  return { catalog, catalogSuccess: catalogQuery.isSuccess, catalogLoading: catalogQuery.isLoading, catalogRefreshing: catalogQuery.isFetching,
    search, setSearch, page, setPage, pageSize, setPageSize, statusFilter, setStatusFilter,
    sort, changeSort, refresh, pages: Math.max(1, Math.ceil(catalog.total / pageSize)) };
}
