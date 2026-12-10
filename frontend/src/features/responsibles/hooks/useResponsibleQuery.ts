import { DOMAIN_QUERIES, SELECTOR_REFRESH_OPTIONS } from "@/shared/constants/queryKeys";
import { queryErrorNotification } from '@/shared/query/queryErrorNotification';
import { useInvalidateDomain } from "@/shared/hooks/useInvalidateDomain";
import { useTableQueryRefresh } from '@/shared/hooks/useTableQueryRefresh';
import { keepPreviousData, useMutation, useQuery } from "@tanstack/react-query";
import { useCallback, useMemo, useRef, useState } from "react";
import { nextColumnSort, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { orderResponsibleRows } from '../domain/responsibleOrdering';
import { useToastNotification } from "../../../shared/hooks/useToastNotification";
import { normalizeSearchText } from '@/shared/utils/textSearch';
import {
  assignResponsible,
  getResponsibleRow,
  listResponsibleRows,
} from "../api/responsiblesRepository";
import type {
  ResponsibleFilter,
  ResponsibleRow
} from "../domain/types/responsibleTypes";
import type { EntityId } from '@/shared/entityId';
import { DEFAULT_PAGE_SIZE } from '@/shared/pagination';
import { tableQueryLoading } from '@/shared/query/tableQueryLoading';

/** Consulta de detalle independiente de los filtros y de la página del listado. */
export function useResponsibleRowQuery(id?: string | null) {
  const rowQuery = useQuery({
    ...SELECTOR_REFRESH_OPTIONS,
    queryKey: DOMAIN_QUERIES.responsibles.keys.item(id ?? ''),
    queryFn: ({ signal }) => getResponsibleRow(id!, signal),
    enabled: Boolean(id),
    staleTime: 0,
    gcTime: DOMAIN_QUERIES.responsibles.item.gcTime,
    refetchOnMount: 'always',
    meta: queryErrorNotification('No se pudo actualizar el responsable.'),
  });
  const freshRead = useRef({ id, ready: false });
  if (freshRead.current.id !== id) freshRead.current = { id, ready: false };
  if (rowQuery.isFetchedAfterMount && rowQuery.isSuccess && !rowQuery.isRefetchError && !rowQuery.isFetching) freshRead.current.ready = true;

  return {
    row: freshRead.current.ready ? rowQuery.data ?? null : null,
    isLoading: Boolean(id) && !freshRead.current.ready && (rowQuery.isPending || rowQuery.isFetching),
    isError: !freshRead.current.ready && (rowQuery.isError || rowQuery.isRefetchError),
  };
}

/** Hook centralizado para ejecutar la asignación de un responsable */
export function useAssignResponsibleMutation(onSuccess?: () => void) {
  const invalidateDomain = useInvalidateDomain();
  const { notifySuccess, notifyError } = useToastNotification();

  return useMutation({
    mutationFn: ({ row, personId, reason }: { row: ResponsibleRow; personId: EntityId | null; reason?: string }) =>
      assignResponsible(row, personId, reason),
    onSuccess: async (result, { row }) => {
      notifySuccess(result?.pending ? 'Se registró el cambio de responsable para su trámite.' : 'Responsable actualizado.');
      await invalidateDomain('responsibles');
      if (row.scope === 'Posición laboral') await invalidateDomain('positions');
      onSuccess?.();
    },
    onError: (err) => notifyError(err, "No se pudo actualizar el responsable."),
  });
}

export function useResponsibleQuery(initialPageSize = DEFAULT_PAGE_SIZE) {
  const [search, setSearch] = useState("");
  const [filter, setFilter] = useState<ResponsibleFilter>("assigned");
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(initialPageSize);
  const [sort, setSort] = useState<ColumnSort | null>({ field: 'objectName', direction: 'asc' });
  const changeSort = useCallback((field: string) => {
    setSort(current => nextColumnSort(current, field));
    setPage(1);
  }, []);

  const rowsQuery = useQuery({
    ...SELECTOR_REFRESH_OPTIONS,
    queryKey: DOMAIN_QUERIES.responsibles.keys.table,
    queryFn: ({ signal }) => listResponsibleRows(signal),
    placeholderData: keepPreviousData,
    staleTime: DOMAIN_QUERIES.responsibles.table.staleTime,
    gcTime: DOMAIN_QUERIES.responsibles.table.gcTime,
    meta: queryErrorNotification('No se pudo actualizar la lista de responsables.'),
  });
  const { refresh, refreshing } = useTableQueryRefresh({
    queryKeys: [DOMAIN_QUERIES.responsibles.keys.table],
    onBeforeRefresh: () => setPage(1),
  });
  const rows = refreshing ? [] : rowsQuery.data ?? [];
  const assigned = rows.filter((row) => row.hasOwner).length;
  const missing = rows.length - assigned;

  const visibleRows = useMemo(() => rows.filter((row) => {
    const filterMatch = filter === "all"
      || (filter === "assigned" ? row.hasOwner : !row.hasOwner);
    if (!filterMatch) return false;
    const query = normalizeSearchText(search);
    if (!query) return true;
    const searchableText = [
      row.scope,
      row.objectName,
      row.objectCode,
      row.technicalPlatformName,
      row.responsibility,
      row.personName,
      row.personEmail,
      row.criticality,
      row.status,
    ].join(" ");
    return normalizeSearchText(searchableText).includes(query);
  }), [rows, filter, search]);

  const orderedRows = useMemo(() => orderResponsibleRows(visibleRows, sort), [visibleRows, sort]);
  const pagedRows = useMemo(() => {
    const firstRow = (page - 1) * pageSize;
    return orderedRows.slice(firstRow, firstRow + pageSize);
  }, [page, pageSize, orderedRows]);

  const pagination = useMemo(() => ({
    page,
    pageSize,
    total: visibleRows.length,
    totalPages: Math.max(1, Math.ceil(visibleRows.length / pageSize)),
    onPageChange(nextPage: number, nextPageSize: number) {
      setPageSize(nextPageSize);
      setPage(nextPageSize === pageSize ? nextPage : 1);
    },
  }), [page, pageSize, visibleRows.length]);

  function handleSetSearch(value: string) {
    setSearch(value);
    setPage(1);
  }

  function changeFilter(value: ResponsibleFilter) {
    setFilter(value);
    setPage(1);
  }

  return {
    sort,
    changeSort,
    assigned,
    filter,
    loading: tableQueryLoading(rowsQuery, refreshing),
    refreshing,
    isFetching: rowsQuery.isFetching,
    missing,
    pagedRows,
    pagination,
    refresh,
    rowsError: rowsQuery.error,
    search,
    setFilter: changeFilter,
    setSearch: handleSetSearch,
  };
}
