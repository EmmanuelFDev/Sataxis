import { api } from '@/services/api';
import { buildPartialUpdate } from '@/shared/api/partialUpdate';
import type { BusinessProcessFormState } from '../types/businessProcess.types';
import type { BusinessProcessItem, BusinessProcessStatus } from '../types/businessProcess.types';

export function listBusinessProcesses(
  page = 1,
  pageSize = 50,
  search = '',
  status: 'all' | BusinessProcessStatus = 'all',
  sort?: { field: string; direction: 'asc' | 'desc' } | null, signal?: AbortSignal
) {
  return api.list<BusinessProcessItem>('businessprocesses', page, pageSize, search || undefined, {
    sortBy: sort?.field ?? 'name',
    sortDir: sort?.direction ?? 'asc',
    filters: {
      status: status === 'all' ? undefined : status,
    },
  }, signal);
}

export async function fetchBusinessProcessOptions(search = '', signal?: AbortSignal): Promise<BusinessProcessItem[]> {
  const response = await listBusinessProcesses(1, 1000, search, 'all', undefined, signal);
  return response.items;
}

export function getBusinessProcess(id: string): Promise<BusinessProcessItem> {
  return api.raw<BusinessProcessItem>(`/api/businessprocesses/${id}`);
}

export function loadBusinessProcessRecords(
  ids: readonly string[],
): Promise<readonly BusinessProcessItem[]> {
  return Promise.all(ids.map(getBusinessProcess));
}

function editable(value: Pick<BusinessProcessFormState, 'code' | 'name' | 'description' | 'companyId' | 'status'>) {
  return { code: value.code, name: value.name, description: value.description, companyId: value.companyId ?? null, status: value.status };
}

export async function updateBusinessProcess(original: BusinessProcessItem, values: BusinessProcessFormState) {
  const request = buildPartialUpdate(editable(original), editable(values), original.rowVersion);
  return request ? api.raw<BusinessProcessItem>(`/api/businessprocesses/${original.id}`, {
    method: 'PATCH', body: JSON.stringify({ ...request, operationReason: values.operationReason.trim() || null }),
  }) : original;
}

export async function updateBusinessProcessStatus(original: BusinessProcessItem, status: BusinessProcessStatus, operationReason: string | null) {
  const request = buildPartialUpdate({ status: original.status }, { status }, original.rowVersion);
  return request ? api.raw<BusinessProcessItem>(`/api/businessprocesses/${original.id}`, {
    method: 'PATCH', body: JSON.stringify({ ...request, operationReason }),
  }) : original;
}
