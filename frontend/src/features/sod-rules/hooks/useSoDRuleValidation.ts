import { useCallback } from 'react';
import type { SoDRuleDraft } from '../domain/sodRuleModel';

export interface SoDRuleFormErrors {
  code?: string;
  name?: string;
  firstSide?: string;
  secondSide?: string;
  sides?: string;
  definitionSource?: string;
  severity?: string;
  validity?: string;
  status?: string;
}

const SEVERITIES = new Set(['Low', 'Medium', 'High', 'Critical']);
const STATUSES = new Set(['Active', 'Inactive']);

export function validateSoDRuleDraft(draft: SoDRuleDraft): SoDRuleFormErrors {
  const errors: SoDRuleFormErrors = {};
  if (!draft.code.trim()) errors.code = 'El código es obligatorio.';
  else if (draft.code.trim().length > 450) errors.code = 'El código admite hasta 450 caracteres.';
  if (!draft.name.trim()) errors.name = 'El nombre es obligatorio.';
  else if (draft.name.trim().length > 200) errors.name = 'El nombre admite hasta 200 caracteres.';
  if (!draft.definitionSource.trim()) errors.definitionSource = 'El origen de definición es obligatorio.';
  if (!SEVERITIES.has(draft.severity)) errors.severity = 'Seleccioná una severidad válida.';
  if (!STATUSES.has(draft.status)) errors.status = 'Seleccioná un estado válido.';

  const firstSelections = Number(Boolean(draft.firstTechnicalRoleId)) + Number(Boolean(draft.firstTechnicalPermissionId));
  const secondSelections = Number(Boolean(draft.secondTechnicalRoleId)) + Number(Boolean(draft.secondTechnicalPermissionId));
  if (firstSelections !== 1) errors.firstSide = 'Seleccioná exactamente un Rol Técnico o un Permiso Técnico.';
  if (secondSelections !== 1) errors.secondSide = 'Seleccioná exactamente un Rol Técnico o un Permiso Técnico.';
  if (
    draft.technicalPlatformId && draft.firstTechnicalAccessPlatformId &&
    draft.firstTechnicalAccessPlatformId !== draft.technicalPlatformId
  ) errors.firstSide = 'El primer acceso debe pertenecer a la Plataforma Técnica seleccionada.';
  if (
    draft.technicalPlatformId && draft.secondTechnicalAccessPlatformId &&
    draft.secondTechnicalAccessPlatformId !== draft.technicalPlatformId
  ) errors.secondSide = 'El segundo acceso debe pertenecer a la Plataforma Técnica seleccionada.';
  if (
    (draft.firstTechnicalRoleId && draft.firstTechnicalRoleId === draft.secondTechnicalRoleId) ||
    (draft.firstTechnicalPermissionId && draft.firstTechnicalPermissionId === draft.secondTechnicalPermissionId)
  ) errors.sides = 'Los dos accesos incompatibles deben ser distintos.';

  if (draft.validityMode === 'Temporal' && !draft.validFrom && !draft.validTo) {
    errors.validity = 'Ingresá al menos una fecha para la vigencia temporal.';
  } else if (draft.validFrom && draft.validTo && draft.validTo < draft.validFrom) {
    errors.validity = 'La fecha hasta no puede ser anterior a la fecha desde.';
  }
  return errors;
}

export function useSoDRuleValidation() {
  const validate = useCallback((draft: SoDRuleDraft) => validateSoDRuleDraft(draft), []);
  return { validate };
}
