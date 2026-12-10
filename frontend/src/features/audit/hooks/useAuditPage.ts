import { useEffect, useMemo, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { useQuery } from '@tanstack/react-query';
import { api } from '../../../services/api';
import { useDisplayTimeZone } from '../../../services/displayTimeZone';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { queryErrorNotification } from '@/shared/query/queryErrorNotification';
import { useModalManager } from '@/shared/ui/SplitLayout/useModalManager';
import { nextColumnSort, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { DEFAULT_PAGE_SIZE } from '@/shared/pagination';
import { tableQueryLoading } from '@/shared/query/tableQueryLoading';
import { useTableQueryRefresh } from '@/shared/hooks/useTableQueryRefresh';
import {
  categories,
  createAuditFilters,
  resolveCategory,
  safeDateTimeToIso,
  toAuditLog,
  type AuditFiltersState,
  type AuditLog,
  type AuditLogDto,
} from '../auditModel';
import { copyAuditSupportDetail } from '../copyAuditSupportDetail';

interface AuditLogPageDto {
  items: AuditLogDto[];
  total: number;
  page: number;
  pageSize: number;
}

export type AuditReportContext = Readonly<Record<
  'search' | 'categoria' | 'resultado' | 'modulo' | 'severidad' | 'correlacion_tecnica'
  | 'dateFrom' | 'dateTo' | 'sortBy' | 'sortDir',
  string
>>;

const reportSortFields: Record<string, string> = {
  timestamp: 'fecha',
  action: 'accion',
  username: 'usuario',
  category: 'categoria',
  targetEntityType: 'entidad',
  result: 'resultado',
};

export function useAuditPage(initialPageSize = DEFAULT_PAGE_SIZE, includeTechnical = false) {
  const displayTimeZone = useDisplayTimeZone();
  const [searchParams, setSearchParams] = useSearchParams();
  const routeCategory = resolveCategory(searchParams.get('category'));
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(initialPageSize);
  const [sort, setSort] = useState<ColumnSort | null>({ field: 'timestamp', direction: 'desc' });
  const [search, setSearch] = useState('');
  const [filters, setFilters] = useState<AuditFiltersState>(() => createAuditFilters(routeCategory));
  const detailManager = useModalManager<AuditLog>();
  const { closeModal } = detailManager;

  useEffect(() => {
    setFilters(current => current.category === routeCategory ? current : { ...current, category: routeCategory });
    setPage(1);
    void closeModal(true);
  }, [routeCategory, closeModal]);

  const query = useMemo(() => {
    const params = new URLSearchParams({ page: String(page), pageSize: String(pageSize) });
    if (includeTechnical) params.set('includeTechnical', 'true');
    if (filters.category !== 'all') params.set('category', filters.category);
    if (search.trim()) params.set('search', search.trim());
    if (filters.result) params.set('result', filters.result);
    if (filters.module) params.set('module', filters.module);
    if (filters.severity) params.set('severity', filters.severity);
    if (filters.correlationId.trim()) params.set('correlationId', filters.correlationId.trim());
    const fromValue = filters.from && !filters.from.includes('T') ? `${filters.from}T00:00` : filters.from;
    const toValue = filters.to && !filters.to.includes('T') ? `${filters.to}T23:59` : filters.to;
    const fromIso = safeDateTimeToIso(fromValue, displayTimeZone);
    const toIso = safeDateTimeToIso(toValue, displayTimeZone);
    if (fromIso) params.set('from', fromIso);
    if (toIso) params.set('to', toIso);
    if (sort) {
      params.set('sortBy', sort.field);
      params.set('sortDir', sort.direction);
    }
    return params.toString();
  }, [displayTimeZone, filters, includeTechnical, page, pageSize, search, sort]);

  const auditQuery = useQuery({
    queryKey: [...DOMAIN_QUERIES.auditLogs.keys.table, query],
    queryFn: ({ signal }) => api.raw<AuditLogPageDto>(`/api/auditlogs?${query}`, { signal: signal }),
    ...DOMAIN_QUERIES.auditLogs.table,
    meta: queryErrorNotification('No se pudo cargar la auditoría', 'audit-load-error'),
  });
  const { refresh, refreshing } = useTableQueryRefresh({
    queryKeys: [DOMAIN_QUERIES.auditLogs.keys.table],
  });

  const rows = useMemo(
    () => refreshing ? [] : (auditQuery.data?.items ?? []).map(toAuditLog),
    [auditQuery.data?.items, refreshing],
  );
  const total = refreshing ? 0 : auditQuery.data?.total ?? 0;
  const activeCategory = categories.find(item => item.value === filters.category) ?? categories[0];
  const reportContext = useMemo<AuditReportContext>(() => {
    const fromValue = filters.from && !filters.from.includes('T') ? `${filters.from}T00:00` : filters.from;
    const toValue = filters.to && !filters.to.includes('T') ? `${filters.to}T23:59` : filters.to;
    return {
      search: search.trim(),
      categoria: filters.category === 'all' ? '' : filters.category,
      resultado: filters.result,
      modulo: filters.module,
      severidad: filters.severity,
      correlacion_tecnica: filters.correlationId.trim(),
      dateFrom: safeDateTimeToIso(fromValue, displayTimeZone),
      dateTo: safeDateTimeToIso(toValue, displayTimeZone),
      sortBy: sort ? (reportSortFields[sort.field] ?? 'fecha') : 'fecha',
      sortDir: sort?.direction ?? 'desc',
    };
  }, [displayTimeZone, filters, search, sort]);

  useEffect(() => {
    if (!auditQuery.data) return;
    const lastPage = Math.max(1, Math.ceil(auditQuery.data.total / pageSize));
    setPage(current => Math.min(current, lastPage));
  }, [auditQuery.data, pageSize]);

  function resetList() {
    setPage(1);
    void closeModal(true);
  }

  function changeSearch(value: string) {
    setSearch(value);
    resetList();
  }

  function changeResult(value: string) {
    setFilters(current => ({ ...current, result: value }));
    resetList();
  }

  function applyFilters(next: AuditFiltersState) {
    setFilters(next);
    resetList();
    const nextSearchParams = new URLSearchParams(searchParams);
    if (next.category === 'all') nextSearchParams.delete('category');
    else nextSearchParams.set('category', next.category);
    setSearchParams(nextSearchParams, { replace: true });
  }

  function clearFilters() {
    setSearch('');
    setSort({ field: 'timestamp', direction: 'desc' });
    applyFilters(createAuditFilters());
  }

  function changeSort(field: string) {
    setSort(current => nextColumnSort(current, field));
    resetList();
  }

  function onPageChange(nextPage: number, nextPageSize: number) {
    if (nextPageSize !== pageSize) {
      setPageSize(nextPageSize);
      setPage(1);
    } else {
      setPage(nextPage);
    }
    void closeModal(true);
  }

  function setCurrentPage(nextPage: number) {
    setPage(nextPage);
    void closeModal(true);
  }

  function changeFrom(value: string) {
    applyFilters({ ...filters, from: value });
  }

  async function copySupportDetail(row: AuditLog) {
    await copyAuditSupportDetail(row, displayTimeZone);
  }

  const advancedFilterCount = [
    filters.category !== 'all' ? filters.category : '',
    filters.module,
    filters.severity,
    filters.correlationId.trim(),
    filters.from,
    filters.to,
  ].filter(Boolean).length;
  const hasActiveFilters = Boolean(search.trim() || filters.result || advancedFilterCount);

  return {
    page,
    pageSize,
    sort,
    search,
    filters,
    selected: detailManager.selectedItem,
    detailManager,
    rows,
    total,
    activeCategory,
    reportContext,
    advancedFilterCount,
    hasActiveFilters,
    loading: tableQueryLoading(auditQuery, refreshing),
    refreshing,
    error: auditQuery.error,
    changeSort,
    changeSearch,
    changeResult,
    applyFilters,
    clearFilters,
    onPageChange,
    setPage: setCurrentPage,
    changeFrom,
    refresh,
    selectRow: (row: AuditLog) => { void detailManager.openView(row); },
    closeDetail: () => { void closeModal(true); },
    copySupportDetail,
  };
}
