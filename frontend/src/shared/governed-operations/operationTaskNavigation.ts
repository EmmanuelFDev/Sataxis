import { accessModelChangeTaskNavigation, accessRemediationTaskNavigation } from '@/features/access-change-tasks/domain/accessChangeTasksNavigation';
import { workerOperationNavigation } from '@/features/worker-operations/domain/workerOperationsNavigation';
import type { GovernedOperationSummary } from './governedOperationSchema';

export function operationTaskNavigation(operation: GovernedOperationSummary) {
  return operation.taskKind === 'AccessRemediationTask' ? accessRemediationTaskNavigation(operation.taskId)
    : operation.taskKind === 'WorkerTask' ? workerOperationNavigation(operation.taskId)
      : accessModelChangeTaskNavigation(operation.taskId);
}
