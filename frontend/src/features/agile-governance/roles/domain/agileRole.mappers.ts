import { buildPartialUpdate, type PatchRequest } from '@/shared/api/partialUpdate';
import { validityFromDates, validityToDates } from '../../structures/shared/domain/agileStructureFormSupport';
import type { AgileRoleDetail, AgileRoleFormValues, CreateAgileRoleRequest } from './agileRole.types';

export interface AgileRoleUpdateContract {
  name: string;
  description: string;
  status: 'Activo' | 'Inactivo';
  validFrom: string | null;
  validTo: string | null;
}

export const EMPTY_AGILE_ROLE_FORM: AgileRoleFormValues = {
  code: '',
  name: '',
  description: '',
  status: 'Activo',
  validity: { mode: 'Permanente', validFrom: '', validTo: '' },
  reason: '',
};

export function agileRoleFormFromDetail(detail: AgileRoleDetail): AgileRoleFormValues {
  return {
    code: detail.code,
    name: detail.name,
    description: detail.description,
    status: detail.status,
    validity: validityFromDates(detail.validFrom, detail.validTo),
    reason: '',
  };
}

export function agileRoleCreateRequest(values: AgileRoleFormValues): CreateAgileRoleRequest {
  return {
    code: values.code.trim(),
    name: values.name.trim(),
    description: values.description.trim(),
    status: values.status,
    ...validityToDates(values.validity),
    reason: values.reason.trim(),
  };
}

export function agileRoleUpdateRequest(
  original: AgileRoleDetail,
  values: AgileRoleFormValues,
): PatchRequest<AgileRoleUpdateContract> | null {
  const before: AgileRoleUpdateContract = {
    name: original.name.trim(),
    description: original.description.trim(),
    status: original.status,
    validFrom: original.validFrom,
    validTo: original.validTo,
  };
  const after: AgileRoleUpdateContract = {
    name: values.name.trim(),
    description: values.description.trim(),
    status: values.status,
    ...validityToDates(values.validity),
  };
  return buildPartialUpdate(before, after, original.rowVersion, values.reason.trim());
}
