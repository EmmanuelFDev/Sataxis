import type { EntityId } from '@/shared/entityId';
import type { LaborRoleDetail, LaborRoleFormValues } from './laborRoleTypes';

export type LaborRoleModelOperation =
  | 'Create'
  | 'UpdateAttributes'
  | 'ChangeTechnicalComposition'
  | 'Activate'
  | 'Deactivate';

export function sameIdSet(a: readonly EntityId[], b: readonly EntityId[]): boolean {
  if (a.length !== b.length) return false;
  const setA = new Set(a);
  return b.every((id) => setA.has(id));
}

export function hasTechnicalCompositionChanged(
  detail: LaborRoleDetail,
  form: Pick<LaborRoleFormValues, 'technicalRoleIds' | 'technicalPermissionIds'>,
): boolean {
  const initialRoleIds = detail.technicalRoles.map((r) => r.id);
  const initialPermissionIds = detail.technicalPermissions.map((p) => p.id);

  return (
    !sameIdSet(initialRoleIds, form.technicalRoleIds) ||
    !sameIdSet(initialPermissionIds, form.technicalPermissionIds)
  );
}

export function hasLaborRoleAccessModelChanged(
  detail: LaborRoleDetail,
  form: Pick<LaborRoleFormValues, 'technicalRoleIds' | 'technicalPermissionIds' | 'status'>,
): boolean {
  return hasTechnicalCompositionChanged(detail, form)
    || detail.status.trim().toLowerCase() !== form.status.trim().toLowerCase();
}

/** Operación principal para presentación; el guardado evalúa todas las operaciones. */
export function laborRoleModelOperation(
  detail: LaborRoleDetail,
  form: Pick<LaborRoleFormValues, 'technicalRoleIds' | 'technicalPermissionIds' | 'status'>,
): LaborRoleModelOperation {
  if (detail.status.trim().toLowerCase() === 'pending') return 'Create';
  if (detail.status.trim().toLowerCase() !== form.status.trim().toLowerCase()) {
    return ['active', 'activo'].includes(form.status.trim().toLowerCase())
      ? 'Activate'
      : 'Deactivate';
  }
  return hasTechnicalCompositionChanged(detail, form)
    ? 'ChangeTechnicalComposition'
    : 'UpdateAttributes';
}

export function hasAttributesChanged(
  detail: LaborRoleDetail,
  form: Pick<LaborRoleFormValues, 'code' | 'name' | 'description' | 'criticality' | 'status'>,
): boolean {
  return (
    detail.code.trim() !== form.code.trim() ||
    detail.name.trim() !== form.name.trim() ||
    detail.description.trim() !== form.description.trim() ||
    detail.criticality.trim() !== form.criticality.trim() ||
    detail.status.trim().toLowerCase() !== form.status.trim().toLowerCase()
  );
}

export function laborRoleModelOperations(detail: LaborRoleDetail, form: LaborRoleFormValues): LaborRoleModelOperation[] {
  if (detail.status.trim().toLowerCase() === 'pending') return ['Create'];
  const operations: LaborRoleModelOperation[] = [];
  if (hasAttributesChanged(detail, { ...form, status: detail.status })) operations.push('UpdateAttributes');
  if (hasTechnicalCompositionChanged(detail, form)) operations.push('ChangeTechnicalComposition');
  if (detail.status.trim().toLowerCase() !== form.status.trim().toLowerCase())
    operations.push(['active', 'activo'].includes(form.status.trim().toLowerCase()) ? 'Activate' : 'Deactivate');
  return operations;
}

export function canSaveLaborRoleDraft(grants: readonly string[] | undefined, detail: LaborRoleDetail | null | undefined,
  form: LaborRoleFormValues): boolean {
  const operations: LaborRoleModelOperation[] = detail ? laborRoleModelOperations(detail, form) : ['Create'];
  if (operations.includes('Create') && (form.technicalRoleIds.length || form.technicalPermissionIds.length))
    operations.push('ChangeTechnicalComposition');
  return grants?.includes('LaborRole.Read') === true && operations.every(operation => grants.includes(`LaborRole.${operation}`));
}

export function isTechnicalAccessRemovalPending(
  id: EntityId,
  detail?: LaborRoleDetail | null,
): boolean {
  if (!detail) return false;
  return (
    detail.technicalRoleRemovalPendingIds.includes(id) ||
    detail.technicalPermissionRemovalPendingIds.includes(id)
  );
}
