import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { combineOperationReasonPolicies } from '@/shared/governed-operations/confirmOperationReason';
import type { TechnicalAccessEntityKind } from '../functionalAccessTypes';

export type TechnicalAccessReasonOperation = 'Create' | 'UpdateAttributes' | 'ChangeTechnicalComposition'
  | 'Activate' | 'Deactivate' | 'Delete';

export function technicalAccessChangeOperations(kind: TechnicalAccessEntityKind, changes: object, status: string): TechnicalAccessReasonOperation[] {
  const fields = Object.keys(changes);
  const composition = kind === 'technicalRole' && fields.some(field => field === 'technicalPermissionIds' || field === 'roleRelations');
  const attributes = fields.some(field => field !== 'status'
    && (kind !== 'technicalRole' || field !== 'technicalPermissionIds' && field !== 'roleRelations'));
  const operations: TechnicalAccessReasonOperation[] = [];
  if (attributes) operations.push('UpdateAttributes');
  if (composition) operations.push('ChangeTechnicalComposition');
  if (fields.includes('status')) operations.push(status === 'Active' ? 'Activate' : 'Deactivate');
  return operations;
}

export function useTechnicalAccessReasonPolicies() {
  const roleCreate = useActionExecutionPolicy({ entityType: 'TechnicalRole', operationType: 'Create' });
  const roleAttributes = useActionExecutionPolicy({ entityType: 'TechnicalRole', operationType: 'UpdateAttributes' });
  const roleComposition = useActionExecutionPolicy({ entityType: 'TechnicalRole', operationType: 'ChangeTechnicalComposition' });
  const roleActivate = useActionExecutionPolicy({ entityType: 'TechnicalRole', operationType: 'Activate' });
  const roleDeactivate = useActionExecutionPolicy({ entityType: 'TechnicalRole', operationType: 'Deactivate' });
  const roleDelete = useActionExecutionPolicy({ entityType: 'TechnicalRole', operationType: 'Delete' });
  const permissionCreate = useActionExecutionPolicy({ entityType: 'TechnicalPermission', operationType: 'Create' });
  const permissionAttributes = useActionExecutionPolicy({ entityType: 'TechnicalPermission', operationType: 'UpdateAttributes' });
  const permissionActivate = useActionExecutionPolicy({ entityType: 'TechnicalPermission', operationType: 'Activate' });
  const permissionDeactivate = useActionExecutionPolicy({ entityType: 'TechnicalPermission', operationType: 'Deactivate' });
  const permissionDelete = useActionExecutionPolicy({ entityType: 'TechnicalPermission', operationType: 'Delete' });
  const policies = {
    technicalRole: { Create: roleCreate, UpdateAttributes: roleAttributes, ChangeTechnicalComposition: roleComposition,
      Activate: roleActivate, Deactivate: roleDeactivate, Delete: roleDelete },
    technicalPermission: { Create: permissionCreate, UpdateAttributes: permissionAttributes,
      Activate: permissionActivate, Deactivate: permissionDeactivate, Delete: permissionDelete },
  };
  return (kind: TechnicalAccessEntityKind, operations: TechnicalAccessReasonOperation[]) =>
    combineOperationReasonPolicies(operations.map(operation => {
      if (kind === 'technicalPermission' && operation === 'ChangeTechnicalComposition')
        throw new Error('El Permiso Técnico no tiene composición técnica.');
      return kind === 'technicalRole' ? policies.technicalRole[operation]
        : policies.technicalPermission[operation as Exclude<TechnicalAccessReasonOperation, 'ChangeTechnicalComposition'>];
    }));
}
