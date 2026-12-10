import { useCallback, useMemo } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import type { EntityId } from '@/shared/entityId';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useRememberedViewState } from '@/shared/hooks/useRememberedViewState';
import { addDaysToSystemDate, systemLocalDateTimeToUtc, useSystemTimeZone } from '@/services/systemTimeZone';
import { nextColumnSort, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { getAccessDeviationPage } from '../api/accessDeviationsRepository';
import { mapAccessDeviation } from '../domain/accessDeviationMapper';
import type { AccessDeviationPageQuery, AccessDeviationView } from '../domain/accessDeviationTypes';
import type { AccessDeviationStatusFilter } from '../domain/accessDeviationStatus';
import { useAccessDeviationsRealtime } from './useAccessDeviationsRealtime';
import { useAccessDeviationMutations } from './useAccessDeviationMutations';
import { DEFAULT_PAGE_SIZE } from '@/shared/pagination';

export interface UseAccessDeviationsPageOptions {
  enabled?: boolean;
  deviationIds?: EntityId[];
  runId?: string;
  view?: AccessDeviationView;
  initialPageSize?: number;
}

export function useAccessDeviationsPage(options: UseAccessDeviationsPageOptions = {}) {
  const client = useQueryClient();
  useAccessDeviationsRealtime();
  const systemTimeZone = useSystemTimeZone();
  const ianaId = systemTimeZone.data?.ianaId;
  const view = options.view ?? 'pending';
  const viewStateScope = `access-deviations:deviations:${view}`;
  const [filter, setFilter] = useRememberedViewState(`${viewStateScope}:search`, '');
  const [statusFilter, setStatus] = useRememberedViewState<AccessDeviationStatusFilter>(
    `${viewStateScope}:status`,
    'all',
  );
  const [severity, setSeverity] = useRememberedViewState(`${viewStateScope}:severity`, 'all');
  const [category, setCategory] = useRememberedViewState(`${viewStateScope}:category`, 'all');
  const [personId, setPersonId] = useRememberedViewState(`${viewStateScope}:person-id`, '');
  const [businessApplicationId, setBusinessApplicationId] = useRememberedViewState(`${viewStateScope}:application-id`, '');
  const [campaignId, setCampaignId] = useRememberedViewState(`${viewStateScope}:campaign-id`, '');
  const [unique, setUnique] = useRememberedViewState(`${viewStateScope}:unique`, false);
  const [from, setFrom] = useRememberedViewState(`${viewStateScope}:from`, '');
  const [to, setTo] = useRememberedViewState(`${viewStateScope}:to`, '');
  const [sort, setSort] = useRememberedViewState<ColumnSort | null>(
    `${viewStateScope}:sort`,
    { field: 'createdAt', direction: 'desc' },
  );
  const [page, setPage] = useRememberedViewState(`${viewStateScope}:page`, 1);
  const [pageSize, setPageSize] = useRememberedViewState(
    `${viewStateScope}:page-size`,
    options.initialPageSize ?? DEFAULT_PAGE_SIZE,
  );

  const {
    resolveRecipientAccount,
    applyAction,
    isResolvingRecipient,
    isApplyingAction,
  } = useAccessDeviationMutations({ certificationRunId: options.runId });

  const query: AccessDeviationPageQuery = {
    view, unique, page, pageSize, search: filter, status: statusFilter, severity, category,
    personId: personId || undefined,
    businessApplicationId: businessApplicationId || undefined,
    campaignId: campaignId || undefined,
    runId: options.runId, deviationIds: options.deviationIds?.map(String),
    from: from && ianaId ? systemLocalDateTimeToUtc(`${from}T00:00`, ianaId) : undefined,
    to: to && ianaId ? systemLocalDateTimeToUtc(`${addDaysToSystemDate(`${to}T00:00`, 1)}T00:00`, ianaId) : undefined,
    sort: sort?.field, direction: sort?.direction,
  };
  const result = useQuery({ ...DOMAIN_QUERIES.accessDeviations.table,
    queryKey: [...DOMAIN_QUERIES.accessDeviations.keys.table, query],
    queryFn: ({ signal }) => getAccessDeviationPage(query, signal),
    enabled: options.enabled !== false && ((!from && !to) || Boolean(ianaId)),
    refetchInterval: 30_000,
    refetchIntervalInBackground: false,
  });
  const accessDeviations = useMemo(() => (result.data?.items ?? []).map(mapAccessDeviation), [result.data]);
  const refresh = useCallback(async () => {
    await client.invalidateQueries({ queryKey: DOMAIN_QUERIES.accessDeviations.keys.domain });
  }, [client]);
  const reset = (update: () => void) => { update(); setPage(1); };
  const setSearch = (value: string) => reset(() => setFilter(value));
  return {
    view, unique, from, to, severity, category, personId, businessApplicationId, campaignId,
    setUnique: (value: boolean) => reset(() => setUnique(value)),
    setFrom: (value: string) => reset(() => setFrom(value)),
    setTo: (value: string) => reset(() => setTo(value)),
    setDateRange: (value: { from: string; to: string }) => reset(() => {
      setFrom(value.from);
      setTo(value.to);
    }),
    setSeverity: (value: string) => reset(() => setSeverity(value)),
    setCategory: (value: string) => reset(() => setCategory(value)),
    setPersonId: (value: string) => reset(() => setPersonId(value)),
    setBusinessApplicationId: (value: string) => reset(() => setBusinessApplicationId(value)),
    setCampaignId: (value: string) => reset(() => setCampaignId(value)),
    accessDeviations, filteredAccessDeviations: accessDeviations, pagedAccessDeviations: accessDeviations,
    changePage: (value: number, size: number) => { setPage(size === pageSize ? value : 1); setPageSize(size); },
    changeSort: (field: string) => reset(() => setSort(current => nextColumnSort(current, field))),
    error: result.error?.message ?? systemTimeZone.error?.message ?? '', success: '', filter,
    isLoading: result.isPending, isFetching: result.isFetching,
    isApplyingAction, isResolvingRecipient,
    kpis: result.data?.kpis ?? { open: 0, critical: 0, high: 0, unauthorized: 0, missing: 0, total: 0, unique: 0 },
    // La configuración de vista es la fuente autoritativa de la paginación.
    // Durante un cambio de tab React Query puede conservar brevemente la última
    // respuesta observada; exponer su `page` pisaba visualmente la página que el
    // scope acababa de restaurar.
    load: refresh, page, pageSize, total: result.data?.total ?? 0,
    resolveRecipient: resolveRecipientAccount, resolveRecipientAccount, applyAction, setFilter: setSearch, setSearch,
    setStatusFilter: (value: AccessDeviationStatusFilter) => reset(() => setStatus(value)), sort, statusFilter,
  };
}

export type AccessDeviationsPageController = ReturnType<typeof useAccessDeviationsPage>;
