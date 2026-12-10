import { DOMAIN_QUERIES, SELECTOR_REFRESH_OPTIONS } from "@/shared/constants/queryKeys";
import { useSelectorAppendQuery } from "@/shared/hooks/useSelectorAppendQuery";
import type { ListSelectorItem } from "@/shared/ui/ItemListSelector";
import type { EntityId } from "@/shared/entityId";
import { useQuery } from "@tanstack/react-query";
import { useCallback, useMemo, useState } from "react";
import type { OrganizationUnit } from "../api/organizationUnitContracts";
import {
  listChildOrgUnits,
  listOrgUnits,
  listOrgUnitsByType,
  type OrganizationUnitListRecord,
} from "../api/organizationUnitsRepository";
import { entityNavigationTarget } from "@/shared/navigation/entityListNavigation";
import {
  governedOperationArrayQueryMeta,
  governedOperationPagedQueryMeta,
} from '@/shared/governed-operations/governedOperationQuery';
import type { SelectorPagedResult } from '@/shared/hooks/useSelectorAppendQuery';
import type { PagedResult } from '@/services/api';
import { collectSelectorPages } from '@/shared/api/collectSelectorPages';

type OrganizationUnitSelectorRecord = OrganizationUnit | OrganizationUnitListRecord;

export interface OrganizationUnitTypeListFilter {
  id: EntityId;
  name: string;
}

export function orgUnitToSelectorItem(unit: OrganizationUnitSelectorRecord): ListSelectorItem {
  return {
    id: String(unit.id),
    name: unit.name,
    secondaryText: `${unit.code || 'ORG'} · ${unit.typeName || 'Unidad Organizativa'}`,
    category: unit.typeName || "Unidad",
    navigationTargets: [entityNavigationTarget('organizationUnit', unit.id)],
  };
}

function relatedOrgUnitToSelectorItem(unit: OrganizationUnitSelectorRecord): ListSelectorItem {
  return {
    id: String(unit.id),
    name: unit.name,
    secondaryText: unit.code || 'ORG',
    category: 'Unidad organizativa',
    navigationTargets: [entityNavigationTarget('organizationUnit', unit.id)],
  };
}

export async function fetchAllOrgUnitsSelectorItems(search: string = "", type?: OrganizationUnitTypeListFilter, parentId?: EntityId, signal?: AbortSignal): Promise<ListSelectorItem[]> {
  return collectSelectorPages((page, size) => parentId ? listChildOrgUnits(parentId,page,size,search, signal)
    : type ? listOrgUnitsByType(type.id,type.name,page,size,search, signal) : listOrgUnits(page,size,search, signal), orgUnitToSelectorItem, signal);
}

export function useOrgUnitsInfiniteQuery(
  pageSize: number = 10,
  search: string = "",
  enabled: boolean = true,
  organizationUnitTypeFilter?: OrganizationUnitTypeListFilter,
  parentOrganizationUnitId?: EntityId,
) {
  const queryKeyPrefix = parentOrganizationUnitId
    ? [
        ...DOMAIN_QUERIES.organizationUnits.keys.list,
        "by-parent",
        String(parentOrganizationUnitId),
      ]
    : organizationUnitTypeFilter
    ? [
        ...DOMAIN_QUERIES.organizationUnits.keys.list,
        "by-unit-type",
        String(organizationUnitTypeFilter.id),
      ]
    : DOMAIN_QUERIES.organizationUnits.keys.list;
  const appendQuery = useSelectorAppendQuery<OrganizationUnitSelectorRecord, ListSelectorItem>({
    queryKeyPrefix,
    meta: governedOperationPagedQueryMeta<
      OrganizationUnitSelectorRecord,
      SelectorPagedResult<OrganizationUnitSelectorRecord>
    >('OrganizationUnit'),
    fetchPage: (page: number, size: number, query: string, signal) => parentOrganizationUnitId
      ? listChildOrgUnits(parentOrganizationUnitId, page, size, query || "", signal)
      : organizationUnitTypeFilter
        ? listOrgUnitsByType(
          organizationUnitTypeFilter.id,
          organizationUnitTypeFilter.name,
          page,
          size,
          query || "", signal
        )
        : listOrgUnits(page, size, query || "", signal),
    mapToSelectorItem: organizationUnitTypeFilter || parentOrganizationUnitId
      ? relatedOrgUnitToSelectorItem
      : orgUnitToSelectorItem,
    pageSize,
    search,
    enabled,
    staleTime: DOMAIN_QUERIES.organizationUnits.list.staleTime,
    gcTime: DOMAIN_QUERIES.organizationUnits.list.gcTime,
  });

  return {
    data: appendQuery.data,
    units: appendQuery.data,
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
 * Hook canónico para paginación tradicional de unidades organizativas.
 */
export function useOrgUnitsPagedQuery(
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
    meta: governedOperationPagedQueryMeta<OrganizationUnit, PagedResult<OrganizationUnit>>('OrganizationUnit'),
    queryKey: [...DOMAIN_QUERIES.organizationUnits.keys.list, "paged", page, pageSize, searchTerm],
    queryFn: ({ signal }) => listOrgUnits(page, pageSize, searchTerm, signal),
    enabled,
    staleTime: DOMAIN_QUERIES.organizationUnits.list.staleTime,
    gcTime: DOMAIN_QUERIES.organizationUnits.list.gcTime,
  });

  const allOrgUnitsQuery = useQuery<ListSelectorItem[]>({
    ...SELECTOR_REFRESH_OPTIONS,
    meta: governedOperationArrayQueryMeta<ListSelectorItem>('OrganizationUnit'),
    queryKey: [...DOMAIN_QUERIES.organizationUnits.keys.domain, "all"],
    queryFn: ({ signal }) => fetchAllOrgUnitsSelectorItems("", undefined, undefined, signal),
    enabled: loadAll && enabled,
    staleTime: DOMAIN_QUERIES.organizationUnits.select.staleTime,
  });


  const items = useMemo(() => {
    return (pagedQuery.data?.items ?? []).map(orgUnitToSelectorItem);
  }, [pagedQuery.data?.items]);

  const allItems = useMemo(() => {
    return allOrgUnitsQuery.data ?? [];
  }, [allOrgUnitsQuery.data]);

  return {
    items,
    allItems,
    totalResults: pagedQuery.data?.total ?? 0,
    page: pagedQuery.data?.page ?? page,
    pageSize: pagedQuery.data?.pageSize ?? pageSize,
    totalPages: Math.max(1, Math.ceil((pagedQuery.data?.total ?? 0) / (pagedQuery.data?.pageSize ?? pageSize))),
    searchTerm,
    isLoading: pagedQuery.isLoading || (loadAll && allOrgUnitsQuery.isLoading),
    isError: pagedQuery.isError || allOrgUnitsQuery.isError,
    error: pagedQuery.error || allOrgUnitsQuery.error,
    setSearchTerm: handleSetSearchTerm,
    setPage,
    setPageSize,
    refetch: pagedQuery.refetch,
  };
}

/** Compatibilidad legacy */
export const useOrgUnitsSelectorQuery = useOrgUnitsPagedQuery;
