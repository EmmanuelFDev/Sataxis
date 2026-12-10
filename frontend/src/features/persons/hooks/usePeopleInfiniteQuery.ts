import {
  listPeople,
  searchPeopleWithDynamicFilters,
  type PersonDynamicFilter,
  type PersonSelectorRecord,
} from "@/features/persons/api/peopleRepository";
import { DOMAIN_QUERIES, SELECTOR_REFRESH_OPTIONS } from "@/shared/constants/queryKeys";
import type { ItemSelectorItem, ListSelectorItem } from "@/shared/ui/ItemListSelector";
import { useQuery } from "@tanstack/react-query";
import { useCallback, useMemo, useState } from "react";

import { useSelectorAppendQuery } from "@/shared/hooks/useSelectorAppendQuery";
import { entityNavigationTarget } from "@/shared/navigation/entityListNavigation";
import { collectSelectorPages } from '@/shared/api/collectSelectorPages';

export function personToSelectorItem(person: PersonSelectorRecord): ListSelectorItem {
  return {
    id: person.id,
    name: person.visibleName || "Sin nombre visible",
    secondaryText: person.email || undefined,
    category: person.employmentStatus || "Personal",
    navigationTargets: [entityNavigationTarget('person', person.id)],
  };
}

export async function fetchAllPeopleSelectorItems(
  search: string = "",
  filters: readonly PersonDynamicFilter[] = [], signal?: AbortSignal
): Promise<ItemSelectorItem[]> {
  return collectSelectorPages((page, size) => filters.length > 0
    ? searchPeopleWithDynamicFilters(page, size, search, filters, signal)
    : listPeople(page, size, search, undefined, undefined, undefined, undefined, undefined, signal), personToSelectorItem, signal);
}

/**
 * Hook canónico para consulta de opciones de personas con Infinite Scroll híbrido.
 * Soporta tanto dropdowns unitarios (PersonSelect) como selectores múltiples/duales (PersonDualListSelector).
 */
export function usePeopleInfiniteQuery(
  pageSize: number = 10,
  search: string = "",
  enabled: boolean = true,
  filters: readonly PersonDynamicFilter[] = [],
) {
  const filterKey = JSON.stringify(filters);
  const appendQuery = useSelectorAppendQuery<PersonSelectorRecord, ItemSelectorItem>({
    queryKeyPrefix: [...DOMAIN_QUERIES.persons.keys.list, "filters", filterKey],
    fetchPage: (page, size, query, signal) => filters.length > 0
      ? searchPeopleWithDynamicFilters(page, size, query || "", filters, signal)
      : listPeople(page, size, query || "", undefined, undefined, undefined, undefined, undefined, signal),
    mapToSelectorItem: personToSelectorItem,
    pageSize,
    search,
    enabled,
    staleTime: DOMAIN_QUERIES.persons.list.staleTime,
    gcTime: DOMAIN_QUERIES.persons.list.gcTime,
  });

  return {
    data: appendQuery.data,
    people: appendQuery.data,
    items: appendQuery.items,
    rawQuery: appendQuery.rawQuery,
    total: appendQuery.total,
    isLoading: appendQuery.isLoading,
    isError: appendQuery.isError,
    error: appendQuery.error,
    isFetchingNextPage: appendQuery.isFetchingNextPage,
    hasNextPage: appendQuery.hasNextPage,
    fetchNextPage: appendQuery.fetchNextPage,
    refetch: appendQuery.refetch,
  };
}

/**
 * Hook centralizado en el dominio persons para consulta paginada tradicional de personas con catálogo completo bajo demanda.
 */
export function usePeoplePagedQuery(
  initialPageSize: number = 6,
  loadAll: boolean = false,
  enabled: boolean = true,
  filters: readonly PersonDynamicFilter[] = [],
) {
  const [page, setPage] = useState(1);
  const [searchTerm, setSearchTermState] = useState("");
  const [pageSize, setPageSize] = useState(initialPageSize);
  const filterKey = JSON.stringify(filters);

  const handleSetSearchTerm = useCallback((term: string) => {
    setSearchTermState(term);
    setPage(1);
  }, []);

  const peopleQuery = useQuery({
    ...SELECTOR_REFRESH_OPTIONS,
    queryKey: [...DOMAIN_QUERIES.persons.keys.list, "paged", page, pageSize, searchTerm, "filters", filterKey],
    queryFn: async ({ signal }) => {
      const res = filters.length > 0
        ? await searchPeopleWithDynamicFilters(page, pageSize, searchTerm, filters, signal)
        : await listPeople(page, pageSize, searchTerm, "All", undefined, undefined, undefined, undefined, signal);
      return res;
    },
    enabled,
    staleTime: DOMAIN_QUERIES.persons.list.staleTime,
    gcTime: DOMAIN_QUERIES.persons.list.gcTime,
  });

  const allPeopleQuery = useQuery<ItemSelectorItem[]>({
    ...SELECTOR_REFRESH_OPTIONS,
    queryKey: [...DOMAIN_QUERIES.persons.keys.domain, "all", "filters", filterKey],
    queryFn: ({ signal }) => fetchAllPeopleSelectorItems("", filters, signal),
    enabled: loadAll && enabled,
    staleTime: DOMAIN_QUERIES.persons.select.staleTime,
  });



  const items = useMemo(() => {
    return (peopleQuery.data?.items ?? []).map(personToSelectorItem);
  }, [peopleQuery.data?.items]);

  const allItems = useMemo(() => {
    return allPeopleQuery.data ?? [];
  }, [allPeopleQuery.data]);

  const totalResults = peopleQuery.data?.total ?? 0;
  const totalPages = Math.max(1, Math.ceil(totalResults / pageSize));

  return {
    items,
    allItems,
    page,
    pageSize,
    totalPages,
    totalResults,
    searchTerm,
    isLoading: peopleQuery.isLoading,
    isError: peopleQuery.isError,
    error: peopleQuery.error,
    setSearchTerm: handleSetSearchTerm,
    setPage,
    setPageSize,
    refetch: peopleQuery.refetch,
  };
}
