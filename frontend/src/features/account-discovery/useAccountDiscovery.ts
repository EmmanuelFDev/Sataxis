import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { getAccountDiscoveryCoverage, getAccountDiscoveryRunTable, getAccountDiscoveryObservations, getAccountDiscoveryRun, getAccountDiscoveryPreviewJob } from './accountDiscoveryRepository';
import type { AccountDiscoveryRunTableRequest } from './accountDiscoveryTypes';

export function useAccountDiscoveryPreviewJob(id: string | undefined, requestedAt: number) {
  return useQuery({ queryKey: [...DOMAIN_QUERIES.accountDiscoveryExecutions.keys.item(id ?? ''), 'preview'],
    queryFn: ({ signal }) => getAccountDiscoveryPreviewJob(id!, signal), enabled: Boolean(id), ...DOMAIN_QUERIES.accountDiscoveryExecutions.item,
    refetchInterval: query => id && Date.now() - requestedAt < 10 * 60_000 && !query.state.error
      && !['Completed', 'Failed', 'Cancelled'].includes(query.state.data?.status ?? '') ? 2_000 : false });
}

export function useAccountDiscoveryRun(runId: string, enabled: boolean) {
  return useQuery({ queryKey: DOMAIN_QUERIES.accountDiscoveryExecutions.keys.item(runId),
    queryFn: ({ signal }) => getAccountDiscoveryRun(runId, signal), enabled: enabled && Boolean(runId), ...DOMAIN_QUERIES.accountDiscoveryExecutions.item });
}
export function useAccountDiscoveryObservations(executionId: string, page: number, pageSize: number) {
  return useQuery({ queryKey: [...DOMAIN_QUERIES.accountDiscoveryObservations.keys.table, executionId, page, pageSize],
    queryFn: ({ signal }) => getAccountDiscoveryObservations(executionId, page, pageSize, signal), ...DOMAIN_QUERIES.accountDiscoveryObservations.table });
}

export function useAccountDiscoveryRunTable(runId: string, request: AccountDiscoveryRunTableRequest) {
  return useQuery({ ...DOMAIN_QUERIES.accountDiscoveryExecutions.table,
    queryKey: [...DOMAIN_QUERIES.accountDiscoveryExecutions.keys.item(runId), 'table', request],
    queryFn: ({ signal }) => getAccountDiscoveryRunTable(runId, request, signal), enabled: Boolean(runId),
    placeholderData: keepPreviousData, gcTime: 0 });
}
export function useAccountDiscoveryCoverage(executionId: string, page: number, pageSize: number, sortBy: string, sortDir: 'asc' | 'desc', enabled: boolean) {
  return useQuery({ ...DOMAIN_QUERIES.accountDiscoveryExecutions.item,
    queryKey: [...DOMAIN_QUERIES.accountDiscoveryExecutions.keys.item(executionId), 'coverage', page, pageSize, sortBy, sortDir],
    queryFn: ({ signal }) => getAccountDiscoveryCoverage(executionId, page, pageSize, sortBy, sortDir, signal),
    enabled: enabled && Boolean(executionId), placeholderData: keepPreviousData, gcTime: 0 });
}
