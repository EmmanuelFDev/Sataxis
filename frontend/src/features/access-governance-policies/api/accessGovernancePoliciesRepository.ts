import { api } from '@/services/api';
import { z } from 'zod';
import { buildPartialUpdate } from '@/shared/api/partialUpdate';
import type { ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import type { EntityId } from '@/shared/entityId';
import type { PolicyModelTaskReceipt } from '@/shared/governed-operations/governancePolicyModel';
import {
  accessGovernancePolicyDraftFrom,
  accessGovernancePolicyPayloadFrom,
  type AccessGovernancePolicy,
  type AccessGovernancePolicyDraft,
  type AccessGovernancePolicyStatus,
} from '../domain/accessGovernancePolicyModel';

export interface ListAccessGovernancePoliciesRequest {
  page: number;
  pageSize: number;
  search: string;
  status: 'all' | AccessGovernancePolicyStatus;
  criticality: 'all' | 'Any' | Exclude<AccessGovernancePolicyDraft['minimumCriticality'], ''>;
  appliesToGrant: 'all' | 'true' | 'false';
  appliesToRevoke: 'all' | 'true' | 'false';
  sort: ColumnSort | null;
}

export interface ListAccessGovernancePolicyTechnicalActionsRequest {
  technicalPlatformId?: string | null;
  businessApplicationId?: string | null;
  connectorType?: string | null;
  connectorId?: string | null;
  minimumCriticality?: string | null;
}

interface DynamicAccessGovernanceSearchResponse {
  records?: AccessGovernancePolicy[];
  items?: AccessGovernancePolicy[];
  paginationInfo?: { recordCount?: number; totalCount?: number };
  totalCount?: number;
  total?: number;
}

const ACCESS_GOVERNANCE_SORT_FIELDS: Record<string, string> = {
  code: 'Code',
  name: 'Name',
  requiredApprovalCount: 'RequiredApprovalCount',
  appliesToGrant: 'AppliesToGrant',
  appliesToRevoke: 'AppliesToRevoke',
  createdAt: 'CreatedAt',
  updatedAt: 'UpdatedAt',
  minimumCriticality: 'MinimumCriticality',
  status: 'Status',
};

export async function listAccessGovernancePolicies(request: ListAccessGovernancePoliciesRequest, signal?: AbortSignal) {
  const search = request.search.trim();
  const filters = [
    ...(request.status === 'all'
      ? []
      : [{ field: 'Status', operator: 'EQUAL', value: request.status }]),
    ...(request.criticality === 'all'
      ? []
      : [{ field: 'MinimumCriticality', operator: 'EQUAL', value: request.criticality === 'Any' ? '' : request.criticality }]),
    ...(request.appliesToGrant === 'all'
      ? []
      : [{ field: 'AppliesToGrant', operator: 'EQUAL', value: request.appliesToGrant === 'true' }]),
    ...(request.appliesToRevoke === 'all'
      ? []
      : [{ field: 'AppliesToRevoke', operator: 'EQUAL', value: request.appliesToRevoke === 'true' }]),
  ];
  const groups = search ? [{
    operator: 'OR',
    filters: [
      { field: 'Code', operator: 'CONTAINS', value: search },
      { field: 'Name', operator: 'CONTAINS', value: search },
      { field: 'ConnectorType', operator: 'CONTAINS', value: search },
      { field: 'TechnicalAction', operator: 'CONTAINS', value: search },
    ],
    groups: [],
  }] : [];
  const filter = filters.length || groups.length
    ? { operator: 'AND', filters, groups }
    : undefined;
  const response = await api.post<DynamicAccessGovernanceSearchResponse>('/api/accessgovernancepolicies/search', {
    ...(filter ? { filter } : {}),
    pagination: { page: request.page, size: request.pageSize },
    order: [{
      field: ACCESS_GOVERNANCE_SORT_FIELDS[request.sort?.field ?? 'name'] ?? 'Name',
      direction: (request.sort?.direction ?? 'asc').toUpperCase(),
    }],
    fields: ['*'],
    getPaginationInfo: true,
  }, { signal: signal, query: true });
  const items = response.records ?? response.items ?? [];
  const total = response.paginationInfo?.recordCount
    ?? response.paginationInfo?.totalCount
    ?? response.totalCount
    ?? response.total
    ?? items.length;
  return { items, total, page: request.page, pageSize: request.pageSize };
}

export function getAccessGovernancePolicy(id: EntityId, signal?: AbortSignal) {
  return api.get<AccessGovernancePolicy>('accessgovernancepolicies', id, signal);
}

export function loadAccessGovernancePolicyRecords(
  ids: readonly string[],
): Promise<readonly AccessGovernancePolicy[]> {
  return Promise.all(ids.map(item => getAccessGovernancePolicy(item)));
}

export async function listAccessGovernancePolicyTechnicalActions(
  request: ListAccessGovernancePolicyTechnicalActionsRequest, signal?: AbortSignal
) {
  const params = new URLSearchParams();
  if (request.technicalPlatformId) params.set('technicalPlatformId', request.technicalPlatformId);
  if (request.businessApplicationId) params.set('businessApplicationId', request.businessApplicationId);
  if (request.connectorType?.trim()) params.set('connectorType', request.connectorType.trim());
  if (request.connectorId) params.set('connectorId', request.connectorId);
  if (request.minimumCriticality) params.set('minimumCriticality', request.minimumCriticality);
  const query = params.toString();
  const response = await api.raw<unknown>(
    `/api/accessgovernancepolicies/catalog/technicalactions${query ? `?${query}` : ''}`, { signal: signal }
  );
  return z.array(z.string()).parse(response);
}

export function createAccessGovernancePolicy(draft: AccessGovernancePolicyDraft) {
  return api.create<AccessGovernancePolicy>(
    'accessgovernancepolicies',
    { ...accessGovernancePolicyPayloadFrom(draft), operationReason: draft.operationReason?.trim() || null },
  );
}

export function updateAccessGovernancePolicy(
  original: AccessGovernancePolicy,
  draft: AccessGovernancePolicyDraft,
) {
  if (original.creationPending) {
    return api.raw<AccessGovernancePolicy>(`/api/accessgovernancepolicies/${original.id}`, {
      method: 'PUT', body: JSON.stringify({ ...accessGovernancePolicyPayloadFrom(draft), rowVersion: original.rowVersion,
        status: 'Inactive', confirmGlobalScope: false, operationReason: draft.operationReason?.trim() || null }),
    }).then(policy => ({ policy, changed: true as const }));
  }
  const { status: _beforeStatus, ...before } = accessGovernancePolicyPayloadFrom(
    accessGovernancePolicyDraftFrom(original),
  );
  const { status: _afterStatus, ...after } = accessGovernancePolicyPayloadFrom(draft);
  const patch = buildPartialUpdate(before, after, original.rowVersion, draft.operationReason?.trim() || null);
  if (!patch) return Promise.resolve({ policy: original, changed: false as const });

  return api.raw<AccessGovernancePolicy>(`/api/accessgovernancepolicies/${original.id}`, {
    method: 'PATCH',
    body: JSON.stringify(patch),
  }).then(policy => ({ policy, changed: true as const }));
}

export function setAccessGovernancePolicyStatus(
  policy: AccessGovernancePolicy,
  status: AccessGovernancePolicyStatus,
  confirmGlobalScope: boolean,
  operationReason: string | null = null,
) {
  return api.raw<AccessGovernancePolicy>(`/api/accessgovernancepolicies/${policy.id}`, {
    method: 'PATCH',
    body: JSON.stringify({
      rowVersion: policy.rowVersion,
      operationReason,
      changes: {
        status,
        ...(status === 'Active' ? { confirmGlobalScope } : {}),
      },
    }),
  });
}

export function deleteAccessGovernancePolicy(id: string, operationReason: string | null = null) {
  return api.raw<PolicyModelTaskReceipt | undefined>(`/api/accessgovernancepolicies/${id}`, {
    method: 'DELETE',
    body: JSON.stringify({ operationReason }),
  });
}
