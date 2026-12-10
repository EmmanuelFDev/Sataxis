import type { EntityId } from '@/shared/entityId';
import { useGovernedPersonQuery } from '../../hooks/useGovernedPersonQuery';

export function usePersonQuery(id: EntityId | null | undefined) {
  return useGovernedPersonQuery(id);
}
