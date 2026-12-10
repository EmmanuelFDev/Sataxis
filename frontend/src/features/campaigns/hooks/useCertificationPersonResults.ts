import { useCallback, useEffect, useState } from 'react';
import { api, getApiErrorDisplayMessage } from '@/services/api';
import type { ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { nextColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import type {
  CertificationPersonResultPage,
  CertificationPersonResultStatus,
} from '../domain/campaignTypes';
import { useCertificationPersonDetail } from './useCertificationPersonDetail';

export type CertificationPersonStatusFilter = CertificationPersonResultStatus | '';

export function useCertificationPersonResults(runId: string) {
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(25);
  const [status, setStatusValue] = useState<CertificationPersonStatusFilter>('');
  const [search, setSearchValue] = useState('');
  const [sort, setSort] = useState<ColumnSort | null>({ field: 'person', direction: 'asc' });
  const [refreshVersion, setRefreshVersion] = useState(0);
  const [result, setResult] = useState<CertificationPersonResultPage | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState('');

  const detailController = useCertificationPersonDetail(runId);

  useEffect(() => {
    setPage(1);
    setSort({ field: 'person', direction: 'asc' });
    setResult(null);
  }, [runId]);

  useEffect(() => {
    if (!runId) return;
    const controller = new AbortController();
    const query = new URLSearchParams({
      page: String(page),
      pageSize: String(pageSize),
    });
    if (status) query.set('status', status);
    if (search.trim()) query.set('search', search.trim());
    if (sort) {
      query.set('sortBy', sort.field);
      query.set('sortDir', sort.direction);
    }

    setLoading(true);
    setError('');
    void api.raw<CertificationPersonResultPage>(
      `/api/certificationcampaigns/runs/${encodeURIComponent(runId)}/persons?${query}`,
      { signal: controller.signal },
    )
      .then(setResult)
      .catch(reason => {
        if (!controller.signal.aborted) setError(getApiErrorDisplayMessage(reason));
      })
      .finally(() => {
        if (!controller.signal.aborted) setLoading(false);
      });

    return () => controller.abort();
  }, [page, pageSize, refreshVersion, runId, search, sort, status]);

  const setStatus = useCallback((value: CertificationPersonStatusFilter) => {
    setStatusValue(value);
    setPage(1);
  }, []);

  const setSearch = useCallback((value: string) => {
    setSearchValue(value);
    setPage(1);
  }, []);

  const changeSort = useCallback((field: string) => {
    setSort(current => nextColumnSort(current, field));
    setPage(1);
  }, []);

  const changePage = useCallback((nextPage: number, nextPageSize: number) => {
    setPage(nextPageSize === pageSize ? nextPage : 1);
    setPageSize(nextPageSize);
  }, [pageSize]);

  const refresh = useCallback(() => setRefreshVersion(value => value + 1), []);

  return {
    result,
    rows: result?.items ?? [],
    counts: result?.counts,
    total: result?.totalCount ?? 0,
    page,
    pageSize,
    status,
    search,
    sort,
    loading,
    error,
    ...detailController,
    setStatus,
    setSearch,
    changeSort,
    changePage,
    refresh,
  };
}
