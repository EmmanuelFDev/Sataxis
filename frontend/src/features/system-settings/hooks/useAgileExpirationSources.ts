import { useEffect, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { useDebouncedValue } from '@/hooks/useDebouncedValue';
import type { AgileExpirationSourceType } from '../agileExpirationPolicyTypes';
import { listAgileExpirationSources } from '../api/agileExpirationSourcesRepository';

const PAGE_SIZE = 30;

export function useAgileExpirationSources(sourceType: AgileExpirationSourceType) {
  const [search, setSearch] = useState('');
  const debouncedSearch = useDebouncedValue(search, 300);
  const [page, setPage] = useState(1);

  useEffect(() => setPage(1), [debouncedSearch, sourceType]);

  const query = useQuery({
    queryKey: ['systemSettings-agile-expiration-source', sourceType, debouncedSearch, page],
    queryFn: ({ signal }) => listAgileExpirationSources({
      sourceType,
      search: debouncedSearch,
      page,
      pageSize: PAGE_SIZE,
      signal,
    }),
    staleTime: 30_000,
  });

  return {
    search,
    setSearch,
    page,
    pageSize: PAGE_SIZE,
    setPage,
    options: query.data?.items ?? [],
    total: query.data?.total ?? 0,
    isLoading: query.isLoading,
    isFetching: query.isFetching,
    isError: query.isError,
  };
}
