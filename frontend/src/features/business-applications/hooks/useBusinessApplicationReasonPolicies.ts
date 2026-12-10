import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { combineOperationReasonPolicies } from '@/shared/governed-operations/confirmOperationReason';

export type BusinessApplicationReasonOperation = 'Create' | 'UpdateAttributes' | 'UpdateConnectors'
  | 'UpdateExternalIdentifier' | 'Activate' | 'Deactivate' | 'Delete';

export function useBusinessApplicationReasonPolicies() {
  const create = useActionExecutionPolicy({ entityType: 'BusinessApplication', operationType: 'Create' });
  const attributes = useActionExecutionPolicy({ entityType: 'BusinessApplication', operationType: 'UpdateAttributes' });
  const connectors = useActionExecutionPolicy({ entityType: 'BusinessApplication', operationType: 'UpdateConnectors' });
  const externalIdentifier = useActionExecutionPolicy({ entityType: 'BusinessApplication', operationType: 'UpdateExternalIdentifier' });
  const activate = useActionExecutionPolicy({ entityType: 'BusinessApplication', operationType: 'Activate' });
  const deactivate = useActionExecutionPolicy({ entityType: 'BusinessApplication', operationType: 'Deactivate' });
  const remove = useActionExecutionPolicy({ entityType: 'BusinessApplication', operationType: 'Delete' });
  const policies = { Create: create, UpdateAttributes: attributes, UpdateConnectors: connectors,
    UpdateExternalIdentifier: externalIdentifier, Activate: activate, Deactivate: deactivate, Delete: remove };
  return (operations: BusinessApplicationReasonOperation[]) =>
    combineOperationReasonPolicies(operations.map(operation => policies[operation]));
}
