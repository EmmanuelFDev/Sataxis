import type { ModelReasonOperation } from '@/shared/governed-operations/useModelReasonPolicies';
import type { AgileStatus } from './agileCommon.types';

/** Misma partición que ModelChangeOperations.ForLifecycleUpdate del backend. */
export function agileModelSaveOperations(
  previousStatus: AgileStatus,
  nextStatus: AgileStatus,
  changedProperties: readonly string[],
): ModelReasonOperation[] {
  const statusChanged = previousStatus !== nextStatus;
  const result: ModelReasonOperation[] = [];
  if (changedProperties.some(property => property !== 'status')) result.push('UpdateAttributes');
  if (statusChanged) result.push(nextStatus === 'Activo' ? 'Activate' : 'Deactivate');
  return result;
}

export function isAgileStructureValidityField(field: string): boolean {
  return field === 'validFrom' || field === 'validTo';
}
