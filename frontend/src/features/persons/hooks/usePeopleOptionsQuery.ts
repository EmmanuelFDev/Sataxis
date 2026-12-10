import { DOMAIN_QUERIES } from "@/shared/constants/queryKeys";
import { useSelectorAppendQuery } from "@/shared/hooks/useSelectorAppendQuery";
import { listPeople } from "../api/peopleRepository";
import type { Person } from "../domain/types/personTypes";

/**
 * Hook dedicado exclusivamente a dropdowns y selectores unitarios (PersonSelect).
 * Utiliza la clave canónica 'select' de DOMAIN_QUERIES.
 */
export function usePeopleOptionsQuery(search: string = "", pageSize: number = 20, enabled: boolean = true) {
  const appendQuery = useSelectorAppendQuery<Person, Person>({
    queryKeyPrefix: DOMAIN_QUERIES.persons.keys.select,
    fetchPage: (page, size, query, signal) => listPeople(page, size, query || "", undefined, undefined, undefined, undefined, undefined, signal),
    mapToSelectorItem: (p) => p,
    pageSize,
    search,
    enabled,
    staleTime: DOMAIN_QUERIES.persons.select.staleTime,
    gcTime: DOMAIN_QUERIES.persons.select.gcTime,
  });

  return {
    data: appendQuery.items,
    people: appendQuery.items,
    isLoading: appendQuery.isLoading,
    isError: appendQuery.isError,
    error: appendQuery.error,
    isFetchingNextPage: appendQuery.isFetchingNextPage,
    hasNextPage: appendQuery.hasNextPage,
    fetchNextPage: appendQuery.fetchNextPage,
    refetch: appendQuery.refetch,
  };
}

export default usePeopleOptionsQuery;
