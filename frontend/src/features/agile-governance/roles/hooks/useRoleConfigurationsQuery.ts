import { withAgilePopulationDependencies } from '@/features/agile-governance/shared/domain/agilePopulationQueryMeta';
import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { useDebouncedValue } from '@/hooks/useDebouncedValue';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import {
  governedOperationFallbackInterval,
  governedOperationRefetchOnMount,
} from '@/shared/governed-operations/governedOperationFallback';
import { governedOperationPagedQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import type { AgileRoleConfigurationSummary } from '../../role-configurations/domain/agileRoleConfiguration.types';
import { listAgileRoleConfigurations } from '../../role-configurations/api/agileRoleConfigurationsRepository';
import { tableQueryLoading } from '@/shared/query/tableQueryLoading';

/** Consulta exclusivamente las configuraciones contextuales de una ficha de Rol Agile. */
export function useRoleConfigurationsQuery(agileRoleId: EntityId, initialPageSize = 10) {
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(initialPageSize);
  const [search, setSearchValue] = useState('');
  const debouncedSearch = useDebouncedValue(search, 300);

  const query = useQuery({
    queryKey: [
      ...DOMAIN_QUERIES.agileRoleConfigurations.keys.list,
      'by-agile-role',
      agileRoleId,
      page,
      pageSize,
      debouncedSearch,
    ],
    queryFn: ({ signal }) => listAgileRoleConfigurations({
      agileRoleId,
      page,
      pageSize,
      search: debouncedSearch,
    }, signal),
    staleTime: DOMAIN_QUERIES.agileRoleConfigurations.list.staleTime,
    gcTime: DOMAIN_QUERIES.agileRoleConfigurations.list.gcTime,
    placeholderData: previous => previous,
    meta: withAgilePopulationDependencies('AgileStructureRoleConfiguration', governedOperationPagedQueryMeta<AgileRoleConfigurationSummary>('AgileStructureRoleConfiguration')),
    refetchOnMount: current => governedOperationRefetchOnMount(
      current.state.data?.items.flatMap(item => item.pendingOperations ?? item.governedOperations ?? []),
    ),
    refetchInterval: current => governedOperationFallbackInterval(
      current.state.data?.items.flatMap(item => item.pendingOperations ?? item.governedOperations ?? []),
    ),
    refetchIntervalInBackground: false,
  });

  return {
    items: query.data?.items ?? [],
    total: query.data?.total ?? 0,
    page,
    pageSize,
    search,
    loading: tableQueryLoading(query),
    isLoading: query.isLoading,
    isFetching: query.isFetching,
    isError: query.isError,
    setSearch: (value: string) => {
      setSearchValue(value);
      setPage(1);
    },
    onPageChange: (nextPage: number, nextPageSize = pageSize) => {
      setPage(nextPage);
      setPageSize(nextPageSize);
    },
  };
}
