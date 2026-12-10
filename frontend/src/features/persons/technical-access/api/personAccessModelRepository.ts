import { api } from '@/services/api';
import type { EntityId } from '@/shared/entityId';
import type { PersonAccessSynchronizationAccount, PersonAccessSynchronizationRequest } from '../domain/personAccessSynchronization';

export interface PersonAccessModelResult {
  success: boolean;
  message: string;
  reconciliation?: {
    generatedTasks: number;
    outcome: string;
    message: string;
  } | null;
}

export function getSynchronizationAccounts(personId: EntityId, signal?: AbortSignal): Promise<PersonAccessSynchronizationAccount[]> {
  return api.raw<PersonAccessSynchronizationAccount[]>(`/api/persons/${personId}/accounts`, { signal: signal });
}

export function applyPersonAccessModel(personId: EntityId, request: PersonAccessSynchronizationRequest): Promise<PersonAccessModelResult> {
  return api.post<PersonAccessModelResult>(`/api/persons/${personId}/applyaccessmodel`, {
    execute: true,
    dryRun: false,
    ...request,
  });
}
