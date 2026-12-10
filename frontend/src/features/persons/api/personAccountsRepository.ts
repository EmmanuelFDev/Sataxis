import { api } from '@/services/api';
import type { EntityId } from '@/shared/entityId';
import type { AnyRecord } from '@/utils/display';

export function getPersonAccounts(personId: EntityId, signal?: AbortSignal) {
  return api.raw<AnyRecord[]>(`/api/persons/${personId}/accounts`, { signal: signal });
}
