import isEqual from 'lodash.isequal';
import { buildPartialUpdate } from '@/shared/api/partialUpdate';
import { validityFromDates, validityToDates } from '../../structures/shared/domain/agileStructureFormSupport';
import type {
  AgileRoleConfigurationDetail,
  AgileRoleConfigurationFormValues,
  AgileRoleConfigurationRecord,
  AgileRoleConfigurationWriteRequest,
  CreateAgileRoleConfigurationRequest,
} from './agileRoleConfiguration.types';

export const EMPTY_AGILE_ROLE_CONFIGURATION_FORM: AgileRoleConfigurationFormValues = {
  structureType: 'Tribe',
  structure: null,
  agileRole: null,
  status: 'Activo',
  validity: { mode: 'Permanente', validFrom: '', validTo: '' },
  technicalRoles: [],
  technicalPermissions: [],
  reason: '',
};

export function agileRoleConfigurationFormFromDetail(
  detail: AgileRoleConfigurationDetail,
): AgileRoleConfigurationFormValues {
  return {
    structureType: detail.structureType,
    structure: { id: detail.structureId, code: '', name: detail.structureName },
    agileRole: { id: detail.agileRoleId, code: detail.agileRoleCode, name: detail.agileRoleName },
    status: detail.status,
    validity: validityFromDates(detail.validFrom, detail.validTo),
    technicalRoles: detail.technicalRoles,
    technicalPermissions: detail.technicalPermissions,
    reason: '',
  };
}

function comparable(values: AgileRoleConfigurationFormValues) {
  return {
    structureType: values.structureType,
    structureId: values.structure?.id ?? null,
    agileRoleId: values.agileRole?.id ?? null,
    status: values.status,
    ...validityToDates(values.validity),
    technicalRoleIds: values.technicalRoles.map(item => item.id).sort(),
    technicalPermissionIds: values.technicalPermissions.map(item => item.id).sort(),
  };
}

function sameInstant(left: string | null, right: string | null) {
  if (left === right) return true;
  if (left === null || right === null || Date.parse(left) !== Date.parse(right)) return false;
  const fraction = (value: string) => (value.match(/\.(\d+)(?:Z|[+-]\d{2}:\d{2})$/)?.[1] ?? '').replace(/0+$/, '');
  return fraction(left) === fraction(right);
}

function completeComposition(baselineIds: readonly string[], visibleIds: readonly string[], editedIds: readonly string[]) {
  return [...baselineIds.filter(id => !visibleIds.includes(id) && !editedIds.includes(id)), ...editedIds].sort();
}

function editableConfiguration(baseline: AgileRoleConfigurationDetail) {
  return {
    validFrom: baseline.validFrom, validTo: baseline.validTo, status: baseline.status,
    technicalRoleIds: [...baseline.technicalRoleIds].sort(), technicalPermissionIds: [...baseline.technicalPermissionIds].sort(),
  };
}

function configurationChange(baseline: AgileRoleConfigurationDetail, values: AgileRoleConfigurationFormValues) {
  const { validFrom, validTo, status, technicalRoleIds, technicalPermissionIds } = comparable(values);
  return {
    validFrom: sameInstant(baseline.validFrom, validFrom) ? baseline.validFrom : validFrom,
    validTo: sameInstant(baseline.validTo, validTo) ? baseline.validTo : validTo,
    status,
    technicalRoleIds: completeComposition(baseline.technicalRoleIds, baseline.technicalRoles.map(item => item.id), technicalRoleIds),
    technicalPermissionIds: completeComposition(baseline.technicalPermissionIds, baseline.technicalPermissions.map(item => item.id), technicalPermissionIds),
  };
}

export type AgileConfigurationOperation = 'AssignStructureRole' | 'UpdateStructureRoleValidity' | 'ChangeTechnicalComposition'
  | 'ActivateStructureRole' | 'DeactivateStructureRole';

export function agileRoleConfigurationOperations(baseline: AgileRoleConfigurationDetail | null,
  values: AgileRoleConfigurationFormValues): AgileConfigurationOperation[] {
  if (!baseline) return values.technicalRoles.length || values.technicalPermissions.length
    ? ['AssignStructureRole', 'ChangeTechnicalComposition'] : ['AssignStructureRole'];
  const original = editableConfiguration(baseline);
  const proposed = configurationChange(baseline, values);
  const operations: AgileConfigurationOperation[] = [];
  if (original.validFrom !== proposed.validFrom || original.validTo !== proposed.validTo) operations.push('UpdateStructureRoleValidity');
  if (!isEqual(original.technicalRoleIds, proposed.technicalRoleIds)
    || !isEqual(original.technicalPermissionIds, proposed.technicalPermissionIds)) operations.push('ChangeTechnicalComposition');
  if (original.status !== proposed.status) operations.push(proposed.status === 'Activo' ? 'ActivateStructureRole' : 'DeactivateStructureRole');
  return operations;
}

function agileRoleConfigurationWriteRequest(
  values: AgileRoleConfigurationFormValues,
): AgileRoleConfigurationWriteRequest {
  const value = comparable(values);
  if (!value.structureId || !value.agileRoleId) {
    throw new Error('Seleccione la estructura y el Rol Agile.');
  }
  return {
    ...value,
    structureId: value.structureId,
    agileRoleId: value.agileRoleId,
    reason: values.reason.trim(),
  };
}

export function agileRoleConfigurationCreateRequest(
  values: AgileRoleConfigurationFormValues,
): CreateAgileRoleConfigurationRequest {
  return agileRoleConfigurationWriteRequest(values);
}

export function agileRoleConfigurationPatch(baseline: AgileRoleConfigurationDetail, values: AgileRoleConfigurationFormValues) {
  return buildPartialUpdate(editableConfiguration(baseline), configurationChange(baseline, values), baseline.rowVersion, values.reason.trim());
}

export function enrichAgileRoleConfiguration(
  summary: AgileRoleConfigurationRecord,
  technicalRoles: AgileRoleConfigurationDetail['technicalRoles'],
  technicalPermissions: AgileRoleConfigurationDetail['technicalPermissions'],
): AgileRoleConfigurationDetail {
  return { ...summary, technicalRoles, technicalPermissions };
}
