import type { GovernedModelTaskResult } from './governedModelChangeFeedback';
import type { EntityId } from '@/shared/entityId';

export interface ManualBusinessActionTaskReceipt extends GovernedModelTaskResult {
  id: EntityId;
  status: string;
}

export interface AccessRemediationRequestResult {
  id: EntityId | null;
  governedTask?: ManualBusinessActionTaskReceipt | null;
  message: string;
}

export interface ScheduledJobManualExecutionResult {
  runId: EntityId;
  jobId: EntityId;
  status: string;
  resultMessage: string;
  detailsJson: string;
  governedTask?: ManualBusinessActionTaskReceipt | null;
}
