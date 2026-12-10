import { useCallback, useEffect, useMemo, useRef, useState, type FormEvent } from "react";

export interface PagedQueryParams<TFilter> {
  page: number;
  pageSize: number;
  search: string;
  filter: TFilter;
}

export interface PagedQueryResult<TItem> {
  items: TItem[];
  total: number;
}

export interface UsePagedQueryOptions<TItem, TFilter> {
  enabled?: boolean;
  initialPage?: number;
  initialPageSize?: number;
  initialSearch?: string;
  initialFilter: TFilter;
  fetcher: (params: PagedQueryParams<TFilter>, signal?: AbortSignal) => Promise<PagedQueryResult<TItem>>;
  errorMessage?: string;
  deps?: unknown[];
}

export interface TablePagination {
  page: number;
  pageSize: number;
  total: number;
  totalPages: number;
  onPageChange: (nextPage: number, nextPageSize: number) => void;
}

export function usePagedQuery<TItem, TFilter = Record<string, unknown>>({
  enabled = true,
  initialPage = 1,
  initialPageSize = 10,
  initialSearch = "",
  initialFilter,
  fetcher,
  errorMessage = "No se pudieron cargar los datos.",
  deps = [],
}: UsePagedQueryOptions<TItem, TFilter>) {
  const [page, setPage] = useState(initialPage);
  const [pageSize, setPageSize] = useState(initialPageSize);
  const [search, setSearch] = useState(initialSearch);
  const [submittedSearch, setSubmittedSearch] = useState(initialSearch);
  const [filter, setFilterState] = useState<TFilter>(initialFilter);

  const [items, setItems] = useState<TItem[]>([]);
  const [total, setTotal] = useState(0);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState("");
  const [refreshKey, setRefreshKey] = useState(0);

  const requestIdRef = useRef(0);
  const fetcherRef = useRef(fetcher);

  useEffect(() => {
    fetcherRef.current = fetcher;
  });

  const loadData = useCallback(async (signal?: AbortSignal) => {
    if (!enabled) return;

    const requestId = requestIdRef.current + 1;
    requestIdRef.current = requestId;
    setLoading(true);
    setError("");

    try {
      const result = await fetcherRef.current({
        page,
        pageSize,
        search: submittedSearch,
        filter,
      }, signal);

      if (signal?.aborted || requestId !== requestIdRef.current) return;
      setItems(result.items);
      setTotal(result.total);
    } catch (err) {
      if (signal?.aborted || requestId !== requestIdRef.current) return;
      setError(err instanceof Error ? err.message : errorMessage);
    } finally {
      if (!signal?.aborted && requestId === requestIdRef.current) {
        setLoading(false);
      }
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [enabled, page, pageSize, submittedSearch, filter, errorMessage, refreshKey, ...deps]);

  useEffect(() => {
    const controller = new AbortController();
    void loadData(controller.signal);
    return () => { controller.abort(); requestIdRef.current += 1; };
  }, [loadData]);

  const setFilter = useCallback((newFilter: TFilter | ((prev: TFilter) => TFilter)) => {
    setPage(1);
    setFilterState(newFilter);
  }, []);

  const onSearch = useCallback((value: string) => {
    setSearch(value);
    setSubmittedSearch(value);
    setPage(1);
  }, []);

  const submitSearch = useCallback((event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    setPage(1);
    setSubmittedSearch(search);
    if (page === 1 && submittedSearch === search) {
      setRefreshKey((k) => k + 1);
    }
  }, [page, search, submittedSearch]);

  const refresh = useCallback(async () => {
    requestIdRef.current += 1;
    setError("");
    setLoading(true);
    setRefreshKey((k) => k + 1);
  }, []);

  const pagination = useMemo<TablePagination>(() => {
    const totalPages = Math.max(1, Math.ceil(total / pageSize));
    return {
      page,
      pageSize,
      total,
      totalPages,
      onPageChange(nextPage: number, nextPageSize: number) {
        setPageSize(nextPageSize);
        setPage(nextPageSize === pageSize ? nextPage : 1);
      },
    };
  }, [page, pageSize, total]);

  return {
    items,
    total,
    loading,
    error,
    page,
    pageSize,
    search,
    submittedSearch,
    filter,
    pagination,
    setSearch,
    setFilter,
    onSearch,
    submitSearch,
    refresh,
  };
}
