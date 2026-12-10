import { visibleEntityOperations } from '@/shared/governed-operations/governedEntityState';
import { governedOperationPagedQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { governedOperationFallbackInterval } from '@/shared/governed-operations/governedOperationFallback';
import { useCallback, useEffect, useMemo, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import { useDisplayTimeZone } from '@/services/displayTimeZone';
import {
  useSystemTimeZone,
  utcToSystemDateTimeInput,
  addDaysToSystemDate,
} from '@/services/systemTimeZone';
import { nextColumnSort, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import type { DateRangeMode } from '@/shared/ui/FilterBar/DateRangePillFilter';
import {
  fetchWorkbenchDashboard,
  buildDashboardRangeQuery,
} from '@/features/dashboard/api/dashboardRepository';
import { useCanReadExecutiveDashboard } from '@/features/dashboard/hooks/useCanReadExecutiveDashboard';
import { certificationExecutionsApi } from '../services/certificationExecutionsApi';
import type {
  CampaignExecutionKPIs,
  CertificationCampaignExecutionPageDto,
  CertificationCampaignRunProgressDto,
  CertificationCampaignRunSummaryDto,
} from '../domain/certificationExecution.types';
import type { CampaignExecutionRange } from '../services/certificationExecutionsApi';
import { useTableQueryRefresh } from '@/shared/hooks/useTableQueryRefresh';
import { CERTIFICATION_PROGRESS_FALLBACK_INTERVAL_MS, certificationRunHasActiveJob, selectNewestCertificationProgress } from '../domain/certificationExecutionProgress';
import {
  isCertificationExecutionStatusFilter,
  type CertificationExecutionStatusFilter,
} from '../domain/certificationExecutionStatusFilters';
import { DEFAULT_PAGE_SIZE } from '@/shared/pagination';

function defaultExecutionRange(systemLocalNow: string): CampaignExecutionRange {
  const to = systemLocalNow.slice(0, 10);
  return { from: addDaysToSystemDate(`${to}T00:00`, -29), to };
}

export function useCertificationRunsQuery(configuredCount = 0, filterRunId?: string | null, initialPageSize = DEFAULT_PAGE_SIZE) {
  const canReadExecutiveDashboard = useCanReadExecutiveDashboard();
  const systemTimeZone = useSystemTimeZone();
  const displayTimeZone = useDisplayTimeZone();
  const queryClient = useQueryClient();

  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(initialPageSize);
  const [sort, setSort] = useState<ColumnSort | null>({
    field: 'startedAt',
    direction: 'desc',
  });
  const [search, setSearch] = useState('');
  const [statusFilter, setStatusFilter] = useState<CertificationExecutionStatusFilter>('all');
  const [verificationFilter, setVerificationFilter] = useState('');
  const [deviationsFilter, setDeviationsFilter] = useState('');
  const [incidentsFilter, setIncidentsFilter] = useState('');
  const [rangeMode, setRangeMode] = useState<DateRangeMode>('30d');

  const [range, setRange] = useState<CampaignExecutionRange>(() =>
    systemTimeZone.data
      ? defaultExecutionRange(utcToSystemDateTimeInput(systemTimeZone.data.utcNow, displayTimeZone))
      : { from: '', to: '' }
  );

  useEffect(() => {
    if (!systemTimeZone.data) return;
    if (!range.from || !range.to) {
      setRange(
        defaultExecutionRange(utcToSystemDateTimeInput(systemTimeZone.data.utcNow, displayTimeZone))
      );
    }
  }, [systemTimeZone.data, displayTimeZone, range.from, range.to]);

  const getPresetRange = useCallback(
    (mode: DateRangeMode): { from: string; to: string } => {
      if (!systemTimeZone.data) return { from: '', to: '' };
      const today = utcToSystemDateTimeInput(systemTimeZone.data.utcNow, displayTimeZone).slice(0, 10);
      if (mode === 'today') return { from: today, to: today };
      if (mode === '7d') return { from: addDaysToSystemDate(`${today}T00:00`, -6), to: today };
      if (mode === '30d') return { from: addDaysToSystemDate(`${today}T00:00`, -29), to: today };
      return { from: today, to: today };
    },
    [systemTimeZone.data, displayTimeZone]
  );

  const changeSort = useCallback((field: string) => {
    setSort((current) => nextColumnSort(current, field));
    setPage(1);
  }, []);

  const handleSearchChange = useCallback((value: string) => {
    setSearch(value);
    setPage(1);
  }, []);

  const handleStatusFilterChange = useCallback((val: string) => {
    if (isCertificationExecutionStatusFilter(val)) {
      setStatusFilter(val);
      setPage(1);
    }
  }, []);

  const handleVerificationFilterChange = useCallback((val: string) => {
    setVerificationFilter(val);
    setPage(1);
  }, []);

  const handleDeviationsFilterChange = useCallback((val: string) => {
    setDeviationsFilter(val);
    setPage(1);
  }, []);

  const handleIncidentsFilterChange = useCallback((val: string) => {
    setIncidentsFilter(val);
    setPage(1);
  }, []);

  const clearFilters = useCallback(() => {
    setSearch('');
    setStatusFilter('all');
    setVerificationFilter('');
    setDeviationsFilter('');
    setIncidentsFilter('');
    setPage(1);
  }, []);

  const handleRangeChange = useCallback(
    (newRange: { mode: DateRangeMode; from: string; to: string } | CampaignExecutionRange) => {
      if ('mode' in newRange && newRange.mode) {
        setRangeMode(newRange.mode);
      }
      setRange({ from: newRange.from, to: newRange.to });
      setPage(1);
    },
    []
  );

  const queryKey = useMemo(
    () => [
      ...DOMAIN_QUERIES.certificationCampaignRuns.keys.table,
      range,
      page,
      pageSize,
      displayTimeZone,
      sort,
      search,
      statusFilter,
      verificationFilter,
      deviationsFilter,
      incidentsFilter,
    ],
    [range, page, pageSize, displayTimeZone, sort, search, statusFilter, verificationFilter, deviationsFilter, incidentsFilter]
  );

  const query = useQuery<CertificationCampaignExecutionPageDto, Error>({
    queryKey,
    queryFn: async ({ signal }) => {
      const response = await certificationExecutionsApi.fetchExecutions(
        range,
        page,
        pageSize,
        displayTimeZone,
        sort,
        search,
        statusFilter,
        signal,
        {
          verification: verificationFilter || undefined,
          hasDeviations: deviationsFilter || undefined,
          hasIncidents: incidentsFilter || undefined,
        }
      );
      const cached = queryClient.getQueryData<CertificationCampaignExecutionPageDto>(queryKey);
      const progressByRunId = new Map(cached?.items.map(run => [String(run.id), run.progress]));
      return { ...response, items: response.items.map(run => {
        const previous = progressByRunId.get(String(run.id));
        // Sin progreso, HTTP confirma que ya no hay trabajo vinculado.
        return run.progress && previous && String(run.progress.queueItemId) === String(previous.queueItemId)
          ? { ...run, progress: selectNewestCertificationProgress(run.progress, previous) } : run;
      }) };
    },
    enabled: Boolean(systemTimeZone.data && range.from && range.to),
    ...DOMAIN_QUERIES.certificationCampaignRuns.table,
    meta: governedOperationPagedQueryMeta<
      CertificationCampaignRunSummaryDto,
      CertificationCampaignExecutionPageDto
    >('CertificationCampaignRun'),
    // SignalR acelera el avance; HTTP recupera avisos perdidos sólo mientras
    // existe trabajo activo, incluso fuera de la página visible o durante el cierre.
    refetchInterval: currentQuery => currentQuery.state.data
      && (currentQuery.state.data.runningCount > 0
        || currentQuery.state.data.items.some(certificationRunHasActiveJob))
      ? CERTIFICATION_PROGRESS_FALLBACK_INTERVAL_MS : governedOperationFallbackInterval(currentQuery.state.data?.items.flatMap(visibleEntityOperations)),
    refetchIntervalInBackground: false,
  });

  const normalizedFilterRunId = filterRunId?.trim() ?? '';
  const filteredRunQuery = useQuery<CertificationCampaignRunProgressDto, Error>({
    queryKey: DOMAIN_QUERIES.certificationCampaignRuns.keys.progress(
      normalizedFilterRunId || ('none' as EntityId)
    ),
    queryFn: ({ signal }) =>
      certificationExecutionsApi.fetchRunProgress(normalizedFilterRunId as EntityId, signal),
    enabled: Boolean(normalizedFilterRunId),
    ...DOMAIN_QUERIES.certificationCampaignRuns.item,
    refetchInterval: currentQuery => {
      const live = currentQuery.state.data;
      return live && certificationRunHasActiveJob({ status: live.run.status, progress: live.progress ?? live.run.progress })
        ? CERTIFICATION_PROGRESS_FALLBACK_INTERVAL_MS : false;
    },
    refetchIntervalInBackground: false,
  });

  const dashboardRangeQuery = useMemo(() => {
    return buildDashboardRangeQuery(
      rangeMode,
      range.from,
      range.to,
      displayTimeZone
    );
  }, [rangeMode, range.from, range.to, displayTimeZone]);

  const dashboardQueryKey = useMemo(
    () => DOMAIN_QUERIES.dashboard.keys.workbench(
      rangeMode,
      range.from,
      range.to,
      displayTimeZone
    ),
    [rangeMode, range.from, range.to, displayTimeZone]
  );

  const workbenchQuery = useQuery({
    queryKey: dashboardQueryKey,
    queryFn: ({ signal }) => fetchWorkbenchDashboard(dashboardRangeQuery, signal),
    enabled: canReadExecutiveDashboard && Boolean(range.from && range.to),
    staleTime: 30_000,
  });

  const onPageChange = useCallback((nextPage: number, nextSize?: number) => {
    setPage(nextPage);
    if (nextSize && nextSize > 0) {
      setPageSize(nextSize);
    }
  }, []);

  const kpis: CampaignExecutionKPIs = useMemo(() => {
    const data = query.data;
    return {
      configured: configuredCount,
      executed: data?.totalCount ?? 0,
      verified: data?.verifiedCount ?? 0,
      running: data?.runningCount ?? 0,
      accessDeviations: data?.periodDeviationCount ?? 0,
      criticalAccessDeviations: data?.periodHighRiskDeviationCount ?? 0,
      campaignsWithoutCurrentResult: data?.campaignsWithoutCurrentResultCount ?? 0,
    };
  }, [configuredCount, query.data]);

  const queryKeysToRefresh = canReadExecutiveDashboard
    ? [DOMAIN_QUERIES.certificationCampaignRuns.keys.table, dashboardQueryKey]
    : [DOMAIN_QUERIES.certificationCampaignRuns.keys.table];
  const { refresh, refreshing } = useTableQueryRefresh({ queryKeys: queryKeysToRefresh });

  const revalidate = useCallback(() => {
    return Promise.all([
      queryClient.invalidateQueries({
        queryKey: DOMAIN_QUERIES.certificationCampaignRuns.keys.table,
      }),
      ...(canReadExecutiveDashboard ? [queryClient.invalidateQueries({ queryKey: dashboardQueryKey })] : []),
    ]);
  }, [canReadExecutiveDashboard, dashboardQueryKey, queryClient]);

  return {
    runs: query.data?.items ?? [],
    filteredRun: filteredRunQuery.data
      ? { ...filteredRunQuery.data.run, progress: filteredRunQuery.data.progress ?? filteredRunQuery.data.run.progress }
      : null,
    filteredRunLoading: filteredRunQuery.isLoading,
    totalCount: query.data?.totalCount ?? 0,
    totalPages: query.data?.totalPages ?? 0,
    page,
    pageSize,
    onPageChange,
    sort,
    changeSort,
    search,
    setSearch: handleSearchChange,
    statusFilter,
    setStatusFilter: handleStatusFilterChange,
    verificationFilter,
    setVerificationFilter: handleVerificationFilterChange,
    deviationsFilter,
    setDeviationsFilter: handleDeviationsFilterChange,
    incidentsFilter,
    setIncidentsFilter: handleIncidentsFilterChange,
    clearFilters,
    rangeMode,
    setRangeMode,
    range,
    setRange: handleRangeChange,
    getPresetRange,
    kpis,
    dashboardKpis: canReadExecutiveDashboard ? workbenchQuery.data?.kpis ?? null : null,
    kpisLoading: workbenchQuery.isLoading,
    displayTimeZone,
    loading: query.isPending || refreshing,
    refreshing,
    isFetching: query.isFetching,
    isError: query.isError,
    error: query.error,
    refresh,
    revalidate,
  };
}
