import { api } from '@/services/api';
import type { AccountDiscoveryCoveragePage, AccountDiscoveryRunTablePage, AccountDiscoveryRunTableRequest, AccountDiscoveryExecution, AccountDiscoveryPreviewJob, AccountDiscoveryObservation, AccountDiscoveryObservationPage, AccountOwnershipResolution } from './accountDiscoveryTypes';

export const getAccountDiscoveryRun = (runId: string, signal?: AbortSignal) =>
  api.raw<AccountDiscoveryExecution[]>(`/api/accountdiscoveries/runs/${encodeURIComponent(runId)}`, { signal: signal });
export const getAccountDiscoveryRunTable = (runId: string, request: AccountDiscoveryRunTableRequest, signal?: AbortSignal) => {
  const params = new URLSearchParams({ page: String(request.page), pageSize: String(request.pageSize), search: request.search,
    status: request.status, sortBy: request.sortBy, sortDir: request.sortDir });
  if (request.connectorId) params.set('connectorId', request.connectorId);
  if (request.contextId) params.set('contextId', request.contextId);
  return api.raw<AccountDiscoveryRunTablePage>(`/api/accountdiscoveries/runs/${encodeURIComponent(runId)}/table?${params}`, { signal });
};
export const getAccountDiscoveryCoverage = (executionId: string, page: number, pageSize: number, sortBy: string, sortDir: 'asc' | 'desc', signal?: AbortSignal) => {
  const params = new URLSearchParams({ page: String(page), pageSize: String(pageSize), sortBy, sortDir });
  return api.raw<AccountDiscoveryCoveragePage>(`/api/accountdiscoveries/${encodeURIComponent(executionId)}/coverage?${params}`, { signal });
};
export const previewExternalAccountDiscovery = (connectorId: string, personId: string) =>
  api.post<{ executionQueueItemId: string; status: string }>(`/api/accountdiscoveries/connectors/${encodeURIComponent(connectorId)}/preview/${encodeURIComponent(personId)}`, {});
export const getAccountDiscoveryPreviewJob = (id: string, signal?: AbortSignal) => api.raw<AccountDiscoveryPreviewJob>(`/api/accountdiscoveries/previews/${encodeURIComponent(id)}`, { signal: signal });
export const getAccountDiscoveryObservations = (executionId: string, page: number, pageSize: number, signal?: AbortSignal) =>
  api.raw<AccountDiscoveryObservationPage>(`/api/accountdiscoveries/${encodeURIComponent(executionId)}/observations?page=${page}&pageSize=${pageSize}`, { signal });
export const resolveAccountOwnership = (observation: AccountDiscoveryObservation, personId: string, reason: string) =>
  api.post<AccountOwnershipResolution>(`/api/accountdiscoveries/observations/${encodeURIComponent(observation.id)}/resolutions`, {
    personId, reason, rowVersion: observation.rowVersion, previousResolutionId: observation.resolutions[0]?.id ?? null,
  });
