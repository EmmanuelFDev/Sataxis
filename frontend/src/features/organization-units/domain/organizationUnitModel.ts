import type { OrganizationUnit, SaveOrganizationUnitRequest } from '../api/organizationUnitContracts';
import { saveOrganizationUnitRequestSchema } from '../api/organizationUnitSchemas';
import type { OrganizationUnitFormState } from './organizationUnitFormSchema';
import { NO_COMPANY_LABEL } from '../../../shared/constants/companyLabels';

export const EMPTY_ORGANIZATION_UNIT_FORM: OrganizationUnitFormState = {
  code: '',
  name: '',
  organizationUnitTypeId: null,
  parentOrganizationUnitId: null,
  companyId: null,
  responsiblePersonId: null,
  status: 'Active',
  description: '',
  operationReason: '',
};

export function organizationUnitDraftFrom(unit?: OrganizationUnit | null): OrganizationUnitFormState {
  return {
    code: unit?.code ?? '',
    name: unit?.name ?? '',
    organizationUnitTypeId: unit?.organizationUnitTypeId ?? null,
    parentOrganizationUnitId: unit?.parentOrganizationUnitId ?? null,
    companyId: unit?.companyId ?? null,
    responsiblePersonId: unit?.responsiblePersonId ?? null,
    status: unit?.status ?? 'Active',
    description: unit?.description ?? '',
    operationReason: '',
  };
}

export function organizationUnitPayload(draft: OrganizationUnitFormState): SaveOrganizationUnitRequest {
  if (!draft.organizationUnitTypeId) {
    throw new Error('El tipo de unidad es obligatorio.');
  }
  return saveOrganizationUnitRequestSchema.parse({
    code: draft.code.trim(),
    name: draft.name.trim(),
    organizationUnitTypeId: draft.organizationUnitTypeId,
    parentOrganizationUnitId: draft.parentOrganizationUnitId,
    companyId: draft.companyId,
    responsiblePersonId: draft.responsiblePersonId,
    status: draft.status,
    description: draft.description.trim(),
    operationReason: draft.operationReason?.trim() || null,
  });
}

export function organizationUnitPayloadFrom(
  unit: OrganizationUnit,
  changes: Partial<SaveOrganizationUnitRequest> = {},
): SaveOrganizationUnitRequest {
  return {
    code: unit.code,
    name: unit.name,
    organizationUnitTypeId: unit.organizationUnitTypeId,
    parentOrganizationUnitId: unit.parentOrganizationUnitId,
    responsiblePersonId: unit.responsiblePersonId,
    status: unit.status,
    description: unit.description,
    companyId: unit.companyId,
    ...changes,
  };
}

export function organizationUnitLabel(unit?: OrganizationUnit | null) {
  return unit ? `${unit.name} · ${unit.code}` : 'Sin unidad superior';
}

export function companyLabel(company?: { name: string; code: string } | null) {
  return company ? `${company.name} · ${company.code}` : NO_COMPANY_LABEL;
}

export function personLabel(person?: { label: string } | null) {
  return person?.label || 'Sin responsable';
}

export function organizationUnitTypeLabel(typeName?: string | null) {
  return typeName?.trim() || 'Sin tipo';
}

export function descendantIdsOf(
  itemId: string | undefined,
  units: readonly OrganizationUnit[],
): ReadonlySet<string> {
  if (!itemId) return new Set();
  const childrenByParent = new Map<string, string[]>();
  units.forEach((unit) => {
    if (!unit.parentOrganizationUnitId) return;
    const children = childrenByParent.get(unit.parentOrganizationUnitId) ?? [];
    children.push(unit.id);
    childrenByParent.set(unit.parentOrganizationUnitId, children);
  });

  const descendants = new Set<string>();
  const pending = [...(childrenByParent.get(itemId) ?? [])];
  while (pending.length > 0) {
    const id = pending.pop();
    if (!id || descendants.has(id)) continue;
    descendants.add(id);
    pending.push(...(childrenByParent.get(id) ?? []));
  }
  return descendants;
}
