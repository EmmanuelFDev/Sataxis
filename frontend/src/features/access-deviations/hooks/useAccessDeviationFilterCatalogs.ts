import { useCallback, useMemo, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { useDebouncedValue } from '@/hooks/useDebouncedValue';
import { useBusinessApplicationSelectCatalog } from '@/features/business-applications/hooks/useBusinessApplicationSelectCatalog';
import { certificationProcessApi } from '@/features/certification-process/services/certificationProcessApi';
import type { CampaignRow } from '@/features/certification-process/certificationProcessModel';
import { getPerson, listPeople } from '@/features/persons/api/peopleRepository';
import type { Person } from '@/features/persons/domain/types/personTypes';
import { resolvePersonVisibleName } from '@/features/persons/domain/personName';
import { DOMAIN_QUERIES, SELECTOR_REFRESH_OPTIONS } from '@/shared/constants/queryKeys';
import { useSelectorAppendQuery } from '@/shared/hooks/useSelectorAppendQuery';
import type { TableFilterOption } from '@/shared/ui/TableFilters';

function mergeSelectedOption(
  selected: TableFilterOption | null,
  options: readonly TableFilterOption[],
): TableFilterOption[] {
  const values = new Set<string>();
  return [selected, ...options]
    .filter((option): option is TableFilterOption => Boolean(option))
    .filter(option => {
      if (values.has(option.value)) return false;
      values.add(option.value);
      return true;
    });
}

function personOption(person: Pick<Person, 'id' | 'email' | 'visibleName' | 'fullName' | 'firstName' | 'lastName'>): TableFilterOption {
  return {
    value: String(person.id),
    label: resolvePersonVisibleName(person),
    description: person.email || undefined,
  };
}

export function useAccessDeviationPersonFilterCatalog(selectedId: string, enabled: boolean) {
  const [search, setSearch] = useState('');
  const debouncedSearch = useDebouncedValue(search, 300);
  const query = useSelectorAppendQuery<Person, TableFilterOption>({
    queryKeyPrefix: [...DOMAIN_QUERIES.persons.keys.select, 'access-deviation-filter'],
    fetchPage: (page, pageSize, value, signal) => listPeople(page, pageSize, value, undefined, undefined, undefined, undefined, undefined, signal),
    mapToSelectorItem: personOption,
    pageSize: 20,
    search: debouncedSearch,
    enabled,
    staleTime: DOMAIN_QUERIES.persons.select.staleTime,
    gcTime: DOMAIN_QUERIES.persons.select.gcTime,
  });
  const selectedQuery = useQuery({
    ...SELECTOR_REFRESH_OPTIONS,
    ...DOMAIN_QUERIES.persons.item,
    queryKey: DOMAIN_QUERIES.persons.keys.item(selectedId),
    queryFn: ({ signal }) => getPerson(selectedId, signal),
    enabled: Boolean(selectedId),
  });
  const selected = selectedQuery.data
    ? personOption(selectedQuery.data)
    : query.items.find(option => option.value === selectedId) ?? null;

  return {
    options: mergeSelectedOption(selected, query.items),
    search,
    setSearch,
    isLoading: query.isLoading || selectedQuery.isLoading,
    hasNextPage: query.hasNextPage,
    isFetchingNextPage: query.isFetchingNextPage,
    fetchNextPage: query.fetchNextPage,
  };
}

function campaignOption(campaign: CampaignRow): TableFilterOption {
  return { value: String(campaign.id), label: campaign.name, description: campaign.code };
}

export function useAccessDeviationCampaignFilterCatalog(selectedId: string, enabled: boolean) {
  const [search, setSearch] = useState('');
  const debouncedSearch = useDebouncedValue(search, 300);
  const fetchPage = useCallback(async (page: number, pageSize: number, value: string) => {
    const response = await certificationProcessApi.fetchCampaignTable({
      page,
      pageSize,
      search: value,
      status: 'all',
      sortBy: 'name',
      sortDir: 'asc',
      contextIds: [],
      launchingIds: [],
    });
    return response;
  }, []);
  const query = useSelectorAppendQuery<CampaignRow, TableFilterOption>({
    queryKeyPrefix: [...DOMAIN_QUERIES.certificationCampaigns.keys.domain, 'select', 'access-deviation-filter'],
    fetchPage,
    mapToSelectorItem: campaignOption,
    pageSize: 20,
    search: debouncedSearch,
    enabled,
    staleTime: DOMAIN_QUERIES.certificationCampaigns.list.staleTime,
    gcTime: DOMAIN_QUERIES.certificationCampaigns.list.gcTime,
  });
  const selectedQuery = useQuery({
    ...SELECTOR_REFRESH_OPTIONS,
    queryKey: [...DOMAIN_QUERIES.certificationCampaigns.keys.domain, 'select', selectedId],
    queryFn: async ({ signal }) => {
      const response = await certificationProcessApi.fetchCampaignTable({
        page: 1,
        pageSize: 1,
        search: '',
        status: 'all',
        sortBy: 'name',
        sortDir: 'asc',
        contextIds: [selectedId],
        launchingIds: [],
      }, signal);
      return [...response.contextItems, ...response.items].find(item => String(item.id) === selectedId) ?? null;
    },
    enabled: Boolean(selectedId),
  });
  const selected = selectedQuery.data
    ? campaignOption(selectedQuery.data)
    : query.items.find(option => option.value === selectedId) ?? null;
  const options = useMemo(() => mergeSelectedOption(selected, query.items), [query.items, selected]);

  return {
    options,
    search,
    setSearch,
    isLoading: query.isLoading || selectedQuery.isLoading,
    hasNextPage: query.hasNextPage,
    isFetchingNextPage: query.isFetchingNextPage,
    fetchNextPage: query.fetchNextPage,
  };
}

export function useAccessDeviationApplicationFilterCatalog(selectedId: string, enabled: boolean) {
  return useBusinessApplicationSelectCatalog(selectedId, enabled);
}
