import type { TechnicalPermissionDefinition, TechnicalRoleDefinition } from './functionalAccessDefinitions';
import type { TechnicalAccessEntityKind } from './functionalAccessTypes';
import { technicalAccessChangeOperations, type TechnicalAccessReasonOperation } from './hooks/useTechnicalAccessReasonPolicies';

function hasExplicitOperationSettings(operation: TechnicalPermissionDefinition['operations'][number] | TechnicalRoleDefinition['operations'][number]) {
  return operation.status !== 'Active' || operation.commandTemplate != null || operation.timeoutSeconds != null
    || operation.maxRetries != null || operation.idempotencyMode != null;
}

export function hasCustomTechnicalRoleOperations(operations: TechnicalRoleDefinition['operations']) {
  return operations.some(operation => operation.configurationSource !== 'Inherited' || operation.executionMode != null
    || operation.targetScope != null || hasExplicitOperationSettings(operation));
}

export function hasCustomTechnicalPermissionOperations(operations: TechnicalPermissionDefinition['operations']) {
  return operations.some(operation => operation.executionMode !== 'InheritConnector' || hasExplicitOperationSettings(operation));
}

export function technicalAccessDraftRequirements(kind: TechnicalAccessEntityKind, status: string, changes: object,
  creating: boolean, configureOperations: boolean, createWithComposition = false) {
  const operations: TechnicalAccessReasonOperation[] = creating ? ['Create'] : technicalAccessChangeOperations(kind, changes, status);
  const resource = kind === 'technicalRole' ? 'TechnicalRole' : 'TechnicalPermission';
  const requiredPermissions = [`${resource}.Read`, ...operations.map(operation => `${resource}.${operation}`)];
  if (configureOperations) requiredPermissions.push(`${resource}.ConfigureOperations`);
  if (creating && createWithComposition) requiredPermissions.push(`${resource}.ChangeTechnicalComposition`);
  return { operations, requiredPermissions };
}
