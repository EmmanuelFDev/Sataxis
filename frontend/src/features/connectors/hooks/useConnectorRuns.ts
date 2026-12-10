import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { api } from '../../../services/api';
import { DOMAIN_QUERIES } from '../../../shared/constants/queryKeys';
import { nextColumnSort, type ColumnSort } from '../../../shared/ui/DataTable/SortableHeader';
import type { ConnectorRun } from '../connectorTypes';

type RunsPage = { items: ConnectorRun[]; total: number; page: number; pageSize: number };

export function useConnectorRuns(connectorId: string, initialPageSize = 8) {
  const [navigation, setNavigation] = useState({
    connectorId,
    page: 1,
    pageSize: initialPageSize,
    sort: null as ColumnSort | null,
    search: '',
    status: '',
  });
  const current = navigation.connectorId === connectorId
    ? navigation
    : { ...navigation, connectorId, page: 1, sort: null, search: '', status: '' };
  const { page, pageSize, sort, search, status } = current;
  const query = useQuery({
    ...DOMAIN_QUERIES.connectorRuns.table,
    queryKey: [...DOMAIN_QUERIES.connectorRuns.keys.table, connectorId, page, pageSize, sort, search, status],
    enabled: Boolean(connectorId),
    queryFn: ({ signal }) => {
      const params = new URLSearchParams({ page: String(page), pageSize: String(pageSize) });
      if (search.trim()) params.set('search', search.trim());
      if (status) params.set('status', status);
      if (sort) { params.set('sortBy', sort.field); params.set('sortDir', sort.direction); }
      return api.raw<RunsPage>(`/api/connectors/${connectorId}/runs?${params}`, { signal: signal });
    },
  });
  return {
    query, items: query.data?.items ?? [], total: query.data?.total ?? 0,
    page: query.data?.page ?? page, pageSize, sort, search, status,
    changePage: (nextPage: number, nextSize: number) => setNavigation({ ...current, page: nextPage, pageSize: nextSize }),
    changeSort: (field: string) => setNavigation({ ...current, page: 1, sort: nextColumnSort(sort, field) }),
    changeSearch: (nextSearch: string) => setNavigation({ ...current, page: 1, search: nextSearch }),
    changeStatus: (nextStatus: string) => setNavigation({ ...current, page: 1, status: nextStatus }),
  };
}
