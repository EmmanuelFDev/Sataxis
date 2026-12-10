import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { combineOperationReasonPolicies } from '@/shared/governed-operations/confirmOperationReason';

export type ScheduledJobReasonOperation = 'Create' | 'UpdateAttributes' | 'Activate' | 'Deactivate' | 'Delete' | 'RunManually';

export function useScheduledJobReasonPolicies() {
  const create = useActionExecutionPolicy({ entityType: 'ScheduledJob', operationType: 'Create' });
  const attributes = useActionExecutionPolicy({ entityType: 'ScheduledJob', operationType: 'UpdateAttributes' });
  const activate = useActionExecutionPolicy({ entityType: 'ScheduledJob', operationType: 'Activate' });
  const deactivate = useActionExecutionPolicy({ entityType: 'ScheduledJob', operationType: 'Deactivate' });
  const remove = useActionExecutionPolicy({ entityType: 'ScheduledJob', operationType: 'Delete' });
  const run = useActionExecutionPolicy({ entityType: 'ScheduledJob', operationType: 'RunManually' });
  const policies = { Create: create, UpdateAttributes: attributes, Activate: activate,
    Deactivate: deactivate, Delete: remove, RunManually: run };
  return (operations: ScheduledJobReasonOperation[]) =>
    combineOperationReasonPolicies(operations.map(operation => policies[operation]));
}
