import { useCanDownloadReport } from '@/features/reports-catalog/hooks/useReportAccess';
import { visibleEntityOperations } from '@/shared/governed-operations/governedEntityState';
import { governedOperationPagedQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { governedOperationFallbackInterval, governedOperationRefetchOnMount } from '@/shared/governed-operations/governedOperationFallback';
import { useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { saveReportRun, listReportRuns } from "../api/reportsHistoryRepository";
import { extensionFor, safeFileName } from "../domain/reportRunPresentation";
import { DOMAIN_QUERIES } from '../../../shared/constants/queryKeys';
import { nextColumnSort, type ColumnSort } from '../../../shared/ui/DataTable/SortableHeader';
import type { ReportRun, ReportRunListResponse } from "../domain/reportRunTypes";
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import { useTableQueryRefresh } from '@/shared/hooks/useTableQueryRefresh';
import { DEFAULT_PAGE_SIZE } from '@/shared/pagination';
import { tableQueryLoading } from '@/shared/query/tableQueryLoading';
import type { TableFilterDateRangeValue } from '@/shared/ui/TableFilters';

const emptyDateRange = (): TableFilterDateRangeValue => ({ from: '', to: '' });

export function useReportsHistory(initialPageSize = DEFAULT_PAGE_SIZE) {
  const [search, updateSearch] = useState("");
  const [formatFilter, updateFormat] = useState("");
  const [statusFilter, updateStatus] = useState("");
  const [entityFilter, updateEntity] = useState("");
  const [requestedPeriod, updateRequestedPeriod] = useState<TableFilterDateRangeValue>(emptyDateRange);
  const [completedPeriod, updateCompletedPeriod] = useState<TableFilterDateRangeValue>(emptyDateRange);
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(initialPageSize);
  const [sort, setSort] = useState<ColumnSort | null>({ field: 'report', direction: 'asc' });
  const canDownload = useCanDownloadReport();
  const [downloadingId, setDownloadingId] = useState<string | null>(null);
  const { notifyPromise } = useToastNotification();
  const runsQuery = useQuery<ReportRunListResponse>({
    ...DOMAIN_QUERIES.reportRuns.table,
    meta: governedOperationPagedQueryMeta<ReportRun, ReportRunListResponse>('ReportRun'),
    refetchOnMount: query => governedOperationRefetchOnMount(query.state.data?.items.flatMap(visibleEntityOperations)),
    refetchInterval: query => governedOperationFallbackInterval(query.state.data?.items.flatMap(visibleEntityOperations)),
    refetchIntervalInBackground: false,
    queryKey: [
      ...DOMAIN_QUERIES.reportRuns.keys.table,
      page, pageSize, search, formatFilter, statusFilter, entityFilter,
      requestedPeriod.from, requestedPeriod.to, completedPeriod.from, completedPeriod.to, sort,
    ],
    queryFn: ({ signal }) => listReportRuns({
      page,
      pageSize,
      search,
      format: formatFilter,
      status: statusFilter,
      entityType: entityFilter,
      requestedFrom: requestedPeriod.from,
      requestedTo: requestedPeriod.to,
      completedFrom: completedPeriod.from,
      completedTo: completedPeriod.to,
      sort,
    }, signal),
  });
  const { refresh, refreshing } = useTableQueryRefresh({
    queryKeys: [DOMAIN_QUERIES.reportRuns.keys.table],
  });
  const items = refreshing ? [] : runsQuery.data?.items ?? [];

  function setSearch(value: string) { updateSearch(value); setPage(1); }
  function setFormatFilter(value: string) { updateFormat(value); setPage(1); }
  function setStatusFilter(value: string) { updateStatus(value); setPage(1); }
  function setEntityFilter(value: string) { updateEntity(value); setPage(1); }
  function setRequestedPeriod(value: TableFilterDateRangeValue) { updateRequestedPeriod(value); setPage(1); }
  function setCompletedPeriod(value: TableFilterDateRangeValue) { updateCompletedPeriod(value); setPage(1); }
  function changeSort(field: string) { setSort(current => nextColumnSort(current, field)); setPage(1); }
  function changePage(nextPage: number, nextSize: number) { setPage(nextPage); setPageSize(nextSize); }
  function clearFilters() {
    updateSearch('');
    updateFormat('');
    updateStatus('');
    updateEntity('');
    updateRequestedPeriod(emptyDateRange());
    updateCompletedPeriod(emptyDateRange());
    setPage(1);
  }

  async function download(row: ReportRun) {
    if (!canDownload || downloadingId) return;
    setDownloadingId(row.id);
    try {
      await notifyPromise((async () => {
        await saveReportRun(row.id, `sataxis-${safeFileName(row.reportName)}-${row.runNumber}.${extensionFor(row.format, row.contentType)}`);
      })(), {
        loading: 'Descargando el archivo histórico…',
        success: 'Descarga del archivo histórico iniciada.',
        errorMessage: 'No se pudo descargar el archivo histórico',
      });
    } finally {
      setDownloadingId(null);
    }
  }
  return {
    download,
    runsQuery,
    formatFilter,
    entityFilter,
    entityOptions: runsQuery.data?.entityOptions ?? [],
    requestedPeriod,
    completedPeriod,
    items,
    search,
    setFormatFilter,
    setSearch,
    setStatusFilter,
    setEntityFilter,
    setRequestedPeriod,
    setCompletedPeriod,
    statusFilter,
    total: runsQuery.data?.total ?? 0,
    page: runsQuery.data?.page ?? page,
    pageSize,
    sort,
    changeSort,
    changePage,
    clearFilters,
    downloadingId,
    refresh,
    refreshing,
    loading: tableQueryLoading(runsQuery, refreshing),
  };
}
