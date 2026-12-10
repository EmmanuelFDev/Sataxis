import type { PositionDetail, PositionFormValues } from './types/positionTypes';

export function hasPositionModelChanged(detail: PositionDetail, form: PositionFormValues): boolean {
  return hasPositionAccessModelChanged(detail, form)
    || detail.code.trim() !== form.code.trim()
    || detail.name.trim() !== form.name.trim()
    || detail.description.trim() !== form.description.trim()
    || detail.criticality.trim() !== form.criticality.trim()
    || (detail.responsiblePersonId ?? null) !== (form.responsiblePersonId ?? null);
}

export function hasPositionAccessModelChanged(
  detail: PositionDetail,
  form: Pick<PositionFormValues, 'status' | 'laborRoleIds'>,
): boolean {
  if (detail.status.trim().toLowerCase() !== form.status.trim().toLowerCase()) return true;
  const currentIds = new Set(detail.laborRoles.map((role) => role.id));
  return currentIds.size !== form.laborRoleIds.length
    || form.laborRoleIds.some((id) => !currentIds.has(id));
}
