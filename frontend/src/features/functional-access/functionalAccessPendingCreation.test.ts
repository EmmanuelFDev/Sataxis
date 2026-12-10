import { describe, expect, it } from 'vitest';
import { emptyFunctionalAccessForm } from './functionalAccessFormValues';
import { translateFunctionalAccess } from './functionalAccessModel';
import type { TechnicalAccessEntityKind } from './functionalAccessTypes';
import { functionalAccessSchema } from './functionalAccessValidation';
import { buildTechnicalPermissionPatch } from './technicalPermissionUpdate';
import { buildTechnicalRolePatch } from './technicalRoleUpdate';
import { technicalAccessChangeOperations } from './hooks/useTechnicalAccessReasonPolicies';
import { hasCustomTechnicalPermissionOperations, hasCustomTechnicalRoleOperations, technicalAccessDraftRequirements } from './technicalAccessDraftPermissions';
import { emptyOperations, emptyRoleOperations } from './functionalAccessModel';

describe.each<TechnicalAccessEntityKind>(['technicalRole', 'technicalPermission'])('Alta reservada de %s', kind => {
  function pendingForm() {
    const form = emptyFunctionalAccessForm();
    const draft = kind === 'technicalRole' ? form.technicalRoleDraft : form.technicalPermissionDraft;
    Object.assign(draft, {
      code: 'QA_PENDING', name: 'Alta reservada', status: 'Pending',
      businessApplicationId: '4160e3ca-4626-52b4-92e6-808b34e78066',
      connectorId: '40501d39-522b-5408-8502-d7a70ab5f7e5',
      action: 'SqlRoleMembership',
    });
    draft.resource.externalReference = 'QA_NO_ASIGNADO';
    return { form, draft };
  }

  it('acepta 180 caracteres de nombre y rechaza 181 sin recortar el borrador', () => {
    const { form, draft } = pendingForm();
    draft.status = 'Active';
    draft.name = 'á'.repeat(180);
    expect(functionalAccessSchema(kind).safeParse(form).success).toBe(true);
    draft.name += 'x';
    const result = functionalAccessSchema(kind).safeParse(form);
    expect(result.success).toBe(false);
    if (!result.success) expect(result.error.issues).toContainEqual(
      expect.objectContaining({ path: ['name'], message: 'El nombre admite hasta 180 caracteres.' }),
    );
    expect(draft.name).toHaveLength(181);
  });

  it('explica la reserva sin convertirla en Inactivo y exige elegir un estado para reenviar', () => {
    const { form } = pendingForm();
    expect(translateFunctionalAccess('Pending')).toBe('Alta sin aplicar');
    const result = functionalAccessSchema(kind).safeParse(form);
    expect(result.success).toBe(false);
    if (!result.success) expect(result.error.issues).toEqual([
      expect.objectContaining({ path: ['status'], message: expect.stringContaining('Activo o Inactivo') }),
    ]);
  });

  it.each(['Active', 'Inactive'])('conserva la reserva y la versión original al solicitar %s', status => {
    const { form, draft } = pendingForm();
    const before = structuredClone(draft);
    draft.status = status;
    expect(functionalAccessSchema(kind).safeParse(form).success).toBe(true);
    const buildPatch = kind === 'technicalRole' ? buildTechnicalRolePatch : buildTechnicalPermissionPatch;
    expect(buildPatch({ ...before }, { ...draft }, 'version-original', 'Reenviar alta')).toEqual({
      changes: { status }, rowVersion: 'version-original', operationReason: 'Reenviar alta',
    });
    expect(before.status).toBe('Pending');
    draft.status = 'Pending';
    expect(buildPatch({ ...before }, { ...draft }, 'version-original', 'Reenviar alta')).toBeNull();
  });
});

it('combina sólo las intenciones técnicas realmente modificadas', () => {
  expect(technicalAccessChangeOperations('technicalRole', {
    name: 'Nuevo nombre', technicalPermissionIds: [], status: 'Inactive',
  }, 'Inactive')).toEqual(['UpdateAttributes', 'ChangeTechnicalComposition', 'Deactivate']);
  expect(technicalAccessChangeOperations('technicalPermission', { status: 'Active' }, 'Active'))
    .toEqual(['Activate']);
});

it('el alta de un Rol Técnico exige también los permisos de composición y configuración explícitas', () => {
  expect(hasCustomTechnicalRoleOperations(emptyRoleOperations())).toBe(false);
  const configured = emptyRoleOperations().map(operation => ({ ...operation, maxRetries: 2 }));
  expect(technicalAccessDraftRequirements('technicalRole', 'Active', {}, true,
    hasCustomTechnicalRoleOperations(configured), true)).toEqual({
    operations: ['Create'],
    requiredPermissions: ['TechnicalRole.Read', 'TechnicalRole.Create', 'TechnicalRole.ConfigureOperations', 'TechnicalRole.ChangeTechnicalComposition'],
  });
});

it('la edición conjunta de operaciones y estado de un Permiso Técnico exige las tres escrituras', () => {
  expect(hasCustomTechnicalPermissionOperations(emptyOperations())).toBe(false);
  const configured = emptyOperations().map(operation => ({ ...operation, status: 'Inactive' }));
  expect(hasCustomTechnicalPermissionOperations(configured)).toBe(true);
  expect(technicalAccessDraftRequirements('technicalPermission', 'Inactive', { operations: configured, status: 'Inactive' }, false, true)).toEqual({
    operations: ['UpdateAttributes', 'Deactivate'],
    requiredPermissions: ['TechnicalPermission.Read', 'TechnicalPermission.UpdateAttributes', 'TechnicalPermission.Deactivate', 'TechnicalPermission.ConfigureOperations'],
  });
});
