import { visibleEntityOperations } from '@/shared/governed-operations/governedEntityState';
import { useCallback, useMemo, useState } from 'react';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { certificationProcessApi, type CertificationCampaignTablePage } from '../services/certificationProcessApi';
import { isCertificationCampaignStatusFilter, type CertificationCampaignStatusFilter, type CampaignRow } from '../certificationProcessModel';
import { nextColumnSort, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useTableQueryRefresh } from '@/shared/hooks/useTableQueryRefresh';
import { governedOperationDependencyRefreshQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { selectNewestCertificationProgress } from '../domain/certificationExecutionProgress';
import { governedOperationFallbackInterval, governedOperationRefetchOnMount } from '@/shared/governed-operations/governedOperationFallback';
import type { EntityId } from '@/shared/entityId';

export const CERTIFICATION_QUERY_KEYS = DOMAIN_QUERIES.certificationCampaigns.keys;

export interface UseCertificationCampaignsQueryOptions {
  initialPageSize?: number;
  executionLaunches?: Readonly<Record<string, { showTransientStatus?: boolean }>>;
  contextIds?: readonly (EntityId | null | undefined)[];
}

/** Página remota y referencias explícitas de fichas/lanzamientos, sin acumular el catálogo. */
export function useCertificationCampaignsQuery({ initialPageSize = 10, executionLaunches, contextIds }: UseCertificationCampaignsQueryOptions = {}) {
  const queryClient = useQueryClient();
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(initialPageSize);
  const [search, setSearchValue] = useState('');
  const [statusFilter, setStatusFilterValue] = useState<CertificationCampaignStatusFilter>('all');
  const [sort, setSort] = useState<ColumnSort | null>({ field: 'name', direction: 'asc' });
  const launchingIds = Object.entries(executionLaunches ?? {}).filter(([, launch]) => launch.showTransientStatus).map(([id]) => id).sort();
  const requestedContextIds = [...new Set([
    ...(contextIds ?? []).filter((id): id is EntityId => id != null).map(String),
    ...Object.keys(executionLaunches ?? {}),
  ])].sort();
  const key = CERTIFICATION_QUERY_KEYS.tablePage(page, pageSize, search, statusFilter, sort?.field ?? '', sort?.direction ?? 'asc', requestedContextIds, launchingIds);
  const recordsOf = (data: CertificationCampaignTablePage | undefined) => data ? [...data.items, ...data.contextItems] : [];
  const query = useQuery<CertificationCampaignTablePage, Error>({
    ...DOMAIN_QUERIES.certificationCampaigns.table,
    queryKey: key,
    queryFn: async ({ signal }) => {
      const response = await certificationProcessApi.fetchCampaignTable({
        page, pageSize, search, status: statusFilter, sortBy: sort?.field ?? '', sortDir: sort?.direction ?? 'asc',
        contextIds: requestedContextIds, launchingIds,
      }, signal);
      const cached = queryClient.getQueryData<CertificationCampaignTablePage>(key);
      const previous = new Map(recordsOf(cached).map(campaign => [String(campaign.id), campaign.activeRunProgress]));
      const merge = (campaign: CampaignRow) => {
        const before = previous.get(String(campaign.id));
        return campaign.activeRunProgress && before && String(campaign.activeRunProgress.queueItemId) === String(before.queueItemId)
          ? { ...campaign, activeRunProgress: selectNewestCertificationProgress(campaign.activeRunProgress, before) } : campaign;
      };
      return { ...response, items: response.items.map(merge), contextItems: response.contextItems.map(merge) };
    },
    placeholderData: keepPreviousData,
    gcTime: 0,
    meta: governedOperationDependencyRefreshQueryMeta('CertificationCampaign'),
    refetchOnMount: current => governedOperationRefetchOnMount(recordsOf(current.state.data).flatMap(visibleEntityOperations)),
    refetchInterval: current => governedOperationFallbackInterval(recordsOf(current.state.data).flatMap(visibleEntityOperations)),
    refetchIntervalInBackground: false,
  });
  const { refresh, refreshing } = useTableQueryRefresh({ queryKeys: [CERTIFICATION_QUERY_KEYS.table] });
  const allCampaigns = useMemo(() => refreshing ? [] : [...new Map(recordsOf(query.data).map(row => [String(row.id), row])).values()], [query.data, refreshing]);
  const changeSort = useCallback((field: string) => { setSort(current => nextColumnSort(current, field)); setPage(1); }, []);
  const setSearch = useCallback((value: string) => { setSearchValue(value.trimStart()); setPage(1); }, []);
  const setStatusFilter = useCallback((value: string | number) => {
    const normalized = String(value);
    if (isCertificationCampaignStatusFilter(normalized)) { setStatusFilterValue(normalized); setPage(1); }
  }, []);
  const onPageChange = useCallback((nextPage: number, nextPageSize?: number) => {
    setPage(nextPage);
    if (nextPageSize !== undefined && nextPageSize > 0) setPageSize(nextPageSize);
  }, []);
  return {
    allCampaigns, campaigns: allCampaigns, items: refreshing ? [] : query.data?.items ?? [], total: query.data?.total ?? 0,
    page: query.data?.page ?? page, pageSize: query.data?.pageSize ?? pageSize,
    search, setSearch, statusFilter, setStatusFilter, onPageChange, sort, changeSort,
    loading: query.isPending || query.isPlaceholderData || refreshing,
    refreshing, isFetching: query.isFetching, isError: query.isError, error: query.error, refresh,
  };
}
