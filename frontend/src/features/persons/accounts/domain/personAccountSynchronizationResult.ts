import type { EntityId } from '@/shared/entityId';

/** Resultado de Synchronize en ApplicationConnectorAccountRecipientAccessWorkspace. */
export interface PersonAccountSynchronizationResult {
  synchronization: {
    accessRemediationTaskId: EntityId | null;
    taskNumber: string;
    executionQueueItemId: EntityId | null;
    queued: boolean;
    message: string;
  };
}
