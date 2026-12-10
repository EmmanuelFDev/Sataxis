import { describe, expect, it } from 'vitest';
import type { TechnicalAccessItem } from '@/features/catalog/technicalAccessTypes';
import { emptyAccessGovernancePolicyDraft } from './accessGovernancePolicyModel';
import { selectAccessGovernanceTarget, updateAccessGovernanceScope } from './accessGovernancePolicyScope';

const catalogs = {
  applicationMap: new Map([
    ['app-ad', { id: 'app-ad', name: 'AD Empresarial', technicalPlatformIds: ['ad'] }],
    ['app-sql', { id: 'app-sql', name: 'Gestión Comercial', technicalPlatformIds: ['sql'] }],
  ]),
  connectorMap: new Map([
    ['connector-ad', { id: 'connector-ad', name: 'AD', type: 'ActiveDirectory', technicalPlatformId: 'ad' }],
    ['connector-sql', { id: 'connector-sql', name: 'SQL', type: 'SqlServer', technicalPlatformId: 'sql' }],
  ]),
};

const permission: TechnicalAccessItem = {
  id: 'perm', code: 'PERM', name: 'Permiso', description: '', status: 'Active', kind: 'Permission',
  criticality: 'Alto', action: 'AdGroupMembership', technicalPlatformId: 'ad',
  businessApplicationId: 'app-ad', connectorId: 'connector-ad',
};

const permissionDraft = {
  ...emptyAccessGovernancePolicyDraft,
  technicalPermissionId: permission.id,
  businessApplicationId: 'app-ad',
  connectorId: 'connector-ad',
  connectorType: 'ActiveDirectory',
  technicalAction: 'AdGroupMembership',
};

describe('Alcance de la política de gobierno de acceso', () => {
  it('conserva la aplicación, el conector y el permiso al seleccionar su plataforma', () => {
    const next = updateAccessGovernanceScope(permissionDraft, { technicalPlatformId: 'ad' }, catalogs, permission);
    expect(next).toEqual({ ...permissionDraft, technicalPlatformId: 'ad' });
    expect(updateAccessGovernanceScope(next, { technicalPlatformId: '' }, catalogs, permission)).toEqual(permissionDraft);
  });

  it('quita las selecciones incompatibles al elegir otra plataforma', () => {
    expect(updateAccessGovernanceScope(permissionDraft, { technicalPlatformId: 'sql' }, catalogs, permission))
      .toMatchObject({ technicalPlatformId: 'sql', businessApplicationId: '', connectorType: '',
        connectorId: '', technicalPermissionId: '' });
  });

  it('conserva el conector y el permiso al quitar el filtro de aplicación', () => {
    expect(updateAccessGovernanceScope(permissionDraft, { businessApplicationId: '' }, catalogs, permission))
      .toEqual({ ...permissionDraft, businessApplicationId: '' });
  });

  it('conserva el permiso con su acción y criticidad, y lo quita cuando dejan de coincidir', () => {
    expect(updateAccessGovernanceScope(permissionDraft, { technicalAction: 'adgroupmembership' }, catalogs, permission).technicalPermissionId)
      .toBe(permission.id);
    expect(updateAccessGovernanceScope(permissionDraft, { technicalAction: 'SqlEntitlement' }, catalogs, permission).technicalPermissionId)
      .toBe('');
    expect(updateAccessGovernanceScope(permissionDraft, { minimumCriticality: 'High' }, catalogs, permission).technicalPermissionId)
      .toBe(permission.id);
    expect(updateAccessGovernanceScope(permissionDraft, { minimumCriticality: 'Critical' }, catalogs, permission).technicalPermissionId)
      .toBe('');
  });

  it('completa los filtros al seleccionar un permiso y lo conserva si se borra el selector de rol vacío', () => {
    const next = selectAccessGovernanceTarget({ ...emptyAccessGovernancePolicyDraft, technicalRoleId: 'role' },
      'Permission', permission.id, catalogs.connectorMap, permission);
    expect(next).toMatchObject({ technicalRoleId: '', technicalPermissionId: permission.id, technicalPlatformId: 'ad',
      businessApplicationId: 'app-ad', connectorType: 'ActiveDirectory', connectorId: 'connector-ad' });
    expect(selectAccessGovernanceTarget(next, 'Role', '', catalogs.connectorMap)).toEqual(next);
  });

  it('quita un rol lógico al seleccionar un filtro físico y lo conserva al elegir una criticidad compatible', () => {
    const role: TechnicalAccessItem = {
      id: 'role', code: 'ROL', name: 'Rol lógico', description: '', status: 'Active', kind: 'Role',
      criticality: 'High', materializationMode: 'LogicalContainer',
    };
    const draft = selectAccessGovernanceTarget(emptyAccessGovernancePolicyDraft, 'Role', role.id, catalogs.connectorMap, role);
    expect(updateAccessGovernanceScope(draft, { minimumCriticality: 'Medium' }, catalogs, role).technicalRoleId).toBe(role.id);
    expect(updateAccessGovernanceScope(draft, { technicalPlatformId: 'ad' }, catalogs, role).technicalRoleId).toBe('');
  });
});
