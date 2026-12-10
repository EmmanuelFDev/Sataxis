import { withAgilePopulationDependencies } from '@/features/agile-governance/shared/domain/agilePopulationQueryMeta';
import { useInfiniteQuery, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import type { PersonAgileRoleAssignmentItem } from '@/features/persons/agile/domain/personAgileAssignment.types';
import { useAssignmentValidityBoundary } from '@/features/persons/shared/useAssignmentValidityBoundary';
import { agileAssignmentBoundaries } from '@/features/agile-governance/assignments/domain/agileAssignmentDisplayStatus';
import { governedOperationFallbackInterval } from '@/shared/governed-operations/governedOperationFallback';
import { governedOperationPagedRefreshQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { useGovernedTerminalTransition } from '@/shared/governed-operations/useGovernedTerminalTransition';
import { queryErrorNotification } from '@/shared/query/queryErrorNotification';
import { invalidateOrganizationCatalogs } from '@/shared/utils/invalidateOrganizationCatalogs';
import { useDebouncedValue } from '@/hooks/useDebouncedValue';
import type { TemporalRelationBucket } from '@/shared/domain/temporalRelationBucket';
import type { AgileAssignedPeopleTablePage, AgileAssignedPeopleTableParameters } from '../domain/agileAssignedPeopleTable.types';

export function useAgileAssignedPeopleLiveQuery(
  queryKey: readonly unknown[],
  queryFn: (request: AgileAssignedPeopleTableParameters, signal?: AbortSignal) => Promise<AgileAssignedPeopleTablePage>,
  enabled: boolean,
  search = '',
) {
  const queryClient = useQueryClient();
  const term = useDebouncedValue(search, 300);
  const [bucket, setBucket] = useState<TemporalRelationBucket>('current');
  const pageSize = 100;
  const query = useInfiniteQuery<AgileAssignedPeopleTablePage>({
    queryKey: [...queryKey, 'infinite', term, bucket, pageSize],
    initialPageParam: 1,
    queryFn: ({ signal, pageParam }) => queryFn({
      search: term,
      bucket,
      page: Number(pageParam),
      pageSize,
    }, signal),
    getNextPageParam: lastPage => lastPage.page * lastPage.pageSize < lastPage.total
      ? lastPage.page + 1
      : undefined,
    enabled,
    meta: {
      ...withAgilePopulationDependencies('PersonAgileRoleAssignment', governedOperationPagedRefreshQueryMeta<
        PersonAgileRoleAssignmentItem,
        AgileAssignedPeopleTablePage
      >('PersonAgileRoleAssignment')),
      ...queryErrorNotification('No se pudieron cargar las asignaciones.'),
    },
    refetchOnMount: true,
    refetchOnWindowFocus: false,
    refetchInterval: current => governedOperationFallbackInterval(
      current.state.data?.pages.flatMap(page => page.items)
        .flatMap(item => item.governedOperations ?? []),
    ),
    refetchIntervalInBackground: false,
  });
  const pages = query.data?.pages ?? [];
  const items = pages.flatMap(page => page.items);
  const firstPage = pages[0];
  const refreshRelated = () => Promise.all([
    queryClient.invalidateQueries({ queryKey }),
    invalidateOrganizationCatalogs(queryClient, ['persons', 'agile', 'technicalRoles', 'technicalPermissions']),
  ]);
  useGovernedTerminalTransition(
    items.flatMap(item => item.governedOperations ?? []),
    () => invalidateOrganizationCatalogs(queryClient, ['persons', 'agile', 'technicalRoles', 'technicalPermissions']),
  );
  useAssignmentValidityBoundary([
    ...pages.map(page => page.nextValidityBoundary),
    ...items.flatMap(agileAssignmentBoundaries),
  ], () => {
    void refreshRelated();
  }, enabled);

  return {
    items,
    total: firstPage?.total ?? 0,
    counts: firstPage?.counts,
    pageSize,
    bucket,
    changeBucket: setBucket,
    hasNextPage: query.hasNextPage,
    isFetchingNextPage: query.isFetchingNextPage,
    fetchNextPage: async () => { await query.fetchNextPage(); },
    isLoading: query.isLoading,
    refreshing: query.isFetching,
    isError: query.isError,
    isSuccess: query.isSuccess,
    error: query.error,
    refetch: query.refetch,
    refresh: () => { void query.refetch(); },
  };
}
