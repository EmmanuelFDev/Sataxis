import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import { workerOperationsApi } from '../api/workerOperationsApi';

const queries = DOMAIN_QUERIES.executionQueue;

export interface UseExecutionQueueFailuresOptions {
  page?: number;
  pageSize?: number;
  includeHistorical?: boolean;
  search?: string;
  refreshKey?: string;
  enabled?: boolean;
}

export function useExecutionQueueFailures(
  id: EntityId,
  {
    page = 1,
    pageSize = 20,
    includeHistorical = false,
    search = '',
    refreshKey = '',
    enabled = true,
  }: UseExecutionQueueFailuresOptions = {},
) {
  return useQuery({
    queryKey: [...queries.keys.failures(id), page, pageSize, includeHistorical, search, refreshKey] as const,
    queryFn: ({ signal }) => workerOperationsApi.getFailures(id, {
      page,
      pageSize,
      includeHistorical,
      search,
    }, signal),
    enabled: Boolean(id) && enabled,
    ...queries.item,
    staleTime: 0,
    placeholderData: keepPreviousData,
  });
}
