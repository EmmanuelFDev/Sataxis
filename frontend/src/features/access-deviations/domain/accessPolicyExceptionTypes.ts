import type { EntityId } from '@/shared/entityId';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';

export interface AccessPolicyException {
  id: EntityId;
  justification: string;
  expiresAt: string;
  status: string;
  isExpired: boolean;
  isEffective: boolean;
  revocationPending: boolean;
  revocationTaskId?: EntityId | null;
  changePending: boolean;
  changeTaskId?: EntityId | null;
  changeOperationType?: string | null;
  reconciliationTaskId?: EntityId | null;
  expirationReconciliationTaskId?: EntityId | null;
  canRevoke: boolean;
  revokeBlockReason: string;
  governedOperations?: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
}
