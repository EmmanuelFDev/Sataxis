import type { EntityId } from '@/shared/entityId';

export type PersonAccessSynchronizationScope = 'LinkedApplications' | 'ConnectorApplications';

export interface PersonAccessSynchronizationRequest {
  reason: string;
  applicationScope: PersonAccessSynchronizationScope;
  accountIds: EntityId[] | null;
}

/** Proyección usada del contrato GET /api/persons/{id}/accounts. */
export interface PersonAccessSynchronizationAccount {
  id: EntityId;
  username: string;
  technicalPlatform: string | null;
}
