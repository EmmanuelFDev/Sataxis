import { DOMAIN_QUERIES, SELECTOR_REFRESH_OPTIONS } from "@/shared/constants/queryKeys";
import { useSelectorAppendQuery } from "@/shared/hooks/useSelectorAppendQuery";
import type { ListSelectorItem } from "@/shared/ui/ItemListSelector";
import { useQuery } from "@tanstack/react-query";
import { useCallback, useMemo, useState } from "react";
import type { OrganizationUnitTypeItem } from "../types/organizationUnitType.types";
import { listOrgUnitTypes } from "../api/organizationUnitTypesRepository";
import { collectSelectorPages } from '@/shared/api/collectSelectorPages';
import { entityNavigationTarget } from "@/shared/navigation/entityListNavigation";
import {
  governedOperationArrayQueryMeta,
  governedOperationPagedQueryMeta,
} from '@/shared/governed-operations/governedOperationQuery';
import type { SelectorPagedResult } from '@/shared/hooks/useSelectorAppendQuery';
import type { PagedResult } from '@/services/api';

export function orgUnitTypeToSelectorItem(unitType: OrganizationUnitTypeItem): ListSelectorItem {
  return {
    id: String(unitType.id),
    name: unitType.name,
    secondaryText: unitType.code ? `${unitType.code} · ${unitType.description || 'Tipo de Unidad'}` : unitType.description || 'Tipo de Unidad',
    category: unitType.status === 'Active' ? 'Activos' : 'Inactivos',
    navigationTargets: [entityNavigationTarget('organizationUnitType', unitType.id)],
  };
}

export async function fetchAllOrgUnitTypesSelectorItems(search: string = "", signal?: AbortSignal): Promise<ListSelectorItem[]> {
  return collectSelectorPages((page, size) => listOrgUnitTypes(page, size, search, signal), orgUnitTypeToSelectorItem, signal);
}

export function useOrgUnitTypesInfiniteQuery(
  pageSize: number = 10,
  search: string = "",
  enabled: boolean = true
) {
  const appendQuery = useSelectorAppendQuery<OrganizationUnitTypeItem, ListSelectorItem>({
    queryKeyPrefix: DOMAIN_QUERIES.organizationUnitTypes.keys.list,
    meta: governedOperationPagedQueryMeta<
      OrganizationUnitTypeItem,
      SelectorPagedResult<OrganizationUnitTypeItem>
    >('OrganizationUnitType'),
    fetchPage: (page: number, size: number, query: string, signal) => listOrgUnitTypes(page, size, query || "", signal),
    mapToSelectorItem: orgUnitTypeToSelectorItem,
    pageSize,
    search,
    enabled,
    staleTime: DOMAIN_QUERIES.organizationUnitTypes.list.staleTime,
    gcTime: DOMAIN_QUERIES.organizationUnitTypes.list.gcTime,
  });

  return {
    data: appendQuery.data,
    unitTypes: appendQuery.data,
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
 * Hook canónico para paginación tradicional de tipos de unidades organizativas.
 */
export function useOrgUnitTypesPagedQuery(
  initialPageSize: number = 6,
  loadAll: boolean = false,
  enabled: boolean = true
) {
  const [page, setPage] = useState(1);
  const [searchTerm, setSearchTermState] = useState("");
  const [pageSize, setPageSize] = useState(initialPageSize);

  const handleSetSearchTerm = useCallback((term: string) => {
    setSearchTermState(term);
    setPage(1);
  }, []);

  const pagedQuery = useQuery({
    ...SELECTOR_REFRESH_OPTIONS,
    meta: governedOperationPagedQueryMeta<
      OrganizationUnitTypeItem,
      PagedResult<OrganizationUnitTypeItem>
    >('OrganizationUnitType'),
    queryKey: [...DOMAIN_QUERIES.organizationUnitTypes.keys.list, "paged", page, pageSize, searchTerm],
    queryFn: ({ signal }) => listOrgUnitTypes(page, pageSize, searchTerm, signal),
    enabled,
    staleTime: DOMAIN_QUERIES.organizationUnitTypes.list.staleTime,
    gcTime: DOMAIN_QUERIES.organizationUnitTypes.list.gcTime,
  });

  const allOrgUnitTypesQuery = useQuery<ListSelectorItem[]>({
    ...SELECTOR_REFRESH_OPTIONS,
    meta: governedOperationArrayQueryMeta<ListSelectorItem>('OrganizationUnitType'),
    queryKey: [...DOMAIN_QUERIES.organizationUnitTypes.keys.domain, "all"],
    queryFn: ({ signal }) => fetchAllOrgUnitTypesSelectorItems("", signal),
    enabled: loadAll && enabled,
    staleTime: DOMAIN_QUERIES.organizationUnitTypes.select.staleTime,
  });



  const items = useMemo(() => {
    return (pagedQuery.data?.items ?? []).map(orgUnitTypeToSelectorItem);
  }, [pagedQuery.data?.items]);

  const allItems = useMemo(() => {
    return allOrgUnitTypesQuery.data ?? [];
  }, [allOrgUnitTypesQuery.data]);

  return {
    items,
    allItems,
    totalResults: pagedQuery.data?.total ?? 0,
    page: pagedQuery.data?.page ?? page,
    pageSize: pagedQuery.data?.pageSize ?? pageSize,
    totalPages: Math.max(1, Math.ceil((pagedQuery.data?.total ?? 0) / (pagedQuery.data?.pageSize ?? pageSize))),
    searchTerm,
    isLoading: pagedQuery.isLoading || (loadAll && allOrgUnitTypesQuery.isLoading),
    isError: pagedQuery.isError || allOrgUnitTypesQuery.isError,
    error: pagedQuery.error || allOrgUnitTypesQuery.error,
    setSearchTerm: handleSetSearchTerm,
    setPage,
    setPageSize,
    refetch: pagedQuery.refetch,
  };
}
