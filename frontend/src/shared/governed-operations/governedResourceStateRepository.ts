import { api } from '@/services/api';
import type { EntityId } from '@/shared/entityId';
import { governedEntityStateSchema } from './governedEntityState';
import type {
  GovernedResourceState,
  GovernedResourceType,
} from './governedResourceState.types';

export async function getGovernedResourceState(
  entityType: GovernedResourceType,
  entityId: EntityId, signal?: AbortSignal
): Promise<GovernedResourceState> {
  const payload = await api.raw<unknown>(
    `/api/governedoperations/${encodeURIComponent(entityType)}/${encodeURIComponent(entityId)}`, { signal: signal }
  );
  return governedEntityStateSchema.parse(payload);
}
