import { useCallback, useMemo, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { useDebouncedValue } from '@/hooks/useDebouncedValue';
import { useResourcePermission } from '@/features/auth/AuthContext';
import { api } from '@/services/api';
import { DOMAIN_QUERIES, SELECTOR_REFRESH_OPTIONS } from '@/shared/constants/queryKeys';
import { useSelectorAppendQuery } from '@/shared/hooks/useSelectorAppendQuery';
import {
  searchTechnicalAccessScopes,
  type TechnicalAccessScopeLookupItem,
  type TechnicalAccessScopeLookupKind,
} from '../technicalAccessRepository';

export interface TechnicalAccessScopeSelectCatalogOption {
  value: string;
  label: string;
  description?: string;
}

export function useTechnicalAccessScopeSelectCatalog(
  kind: TechnicalAccessScopeLookupKind,
  selectedId: string,
  enabled: boolean = true,
) {
  const canReadCatalog = useResourcePermission(kind === 'applications' ? 'BusinessApplication.Read' : 'Connector.Read');
  const canQuery = enabled && canReadCatalog;
  const pageSize = 20;
  const [search, setSearch] = useState('');
  const debouncedSearch = useDebouncedValue(search, 300);
  const domain = kind === 'applications' ? DOMAIN_QUERIES.businessApplications : DOMAIN_QUERIES.connectors;
  const fetchPage = useCallback((page: number, size: number, query: string) => searchTechnicalAccessScopes({
    kind,
    page,
    pageSize: size,
    search: query,
  }), [kind]);
  const mapOption = useCallback((item: TechnicalAccessScopeLookupItem): TechnicalAccessScopeSelectCatalogOption => ({
    value: item.id,
    label: item.name,
    description: item.code,
  }), []);
  const query = useSelectorAppendQuery({
    queryKeyPrefix: [...domain.keys.select, 'technical-access-scope-select', kind, 'infinite'],
    fetchPage,
    mapToSelectorItem: mapOption,
    pageSize,
    search: debouncedSearch,
    enabled: canQuery,
    staleTime: domain.select.staleTime,
    gcTime: domain.select.gcTime,
  });
  const selectedQuery = useQuery({
    ...SELECTOR_REFRESH_OPTIONS,
    ...domain.item,
    queryKey: domain.keys.item(selectedId),
    queryFn: async ({ signal }) => {
      const item = await api.get<TechnicalAccessScopeLookupItem>(kind, selectedId, signal);
      if (typeof item.id !== 'string' || item.id.toLowerCase() !== selectedId.toLowerCase())
        throw new Error('La consulta del elemento seleccionado no devolvió su identificador público canónico.');
      return item;
    },
    enabled: canQuery && Boolean(selectedId),
  });
  const selectedItem = selectedQuery.data ?? query.data.find(item => item.id === selectedId) ?? null;
  const options = useMemo(() => {
    const selectedOption = selectedItem ? mapOption(selectedItem) : null;
    const values = new Set<string>();
    return [selectedOption, ...query.items]
      .filter((option): option is TechnicalAccessScopeSelectCatalogOption => Boolean(option))
      .filter(option => {
        if (values.has(option.value)) return false;
        values.add(option.value);
        return true;
      });
  }, [mapOption, query.items, selectedItem]);

  return {
    data: canQuery ? query.data : [],
    options: canQuery ? options : [],
    search,
    setSearch,
    isDebouncing: search !== debouncedSearch,
    isLoading: canQuery && (query.isLoading || selectedQuery.isLoading),
    error: canQuery ? query.error ?? selectedQuery.error : null,
    total: canQuery ? query.total : 0,
    hasNextPage: canQuery && query.hasNextPage,
    isFetchingNextPage: query.isFetchingNextPage,
    fetchNextPage: query.fetchNextPage,
    refetch: query.refetch,
  };
}
