import { expect, it } from 'vitest';
import { buildTechnicalRolePatch } from './technicalRoleUpdate';

it('compara por tipo y conserva un duplicado para la validación del Rol Técnico', () => {
  const grant = { operationType: 'Grant', configurationSource: 'Inherited', status: 'Active' };
  const verify = { ...grant, operationType: 'Verify' };
  const before = { materializationMode: 'PlatformEntitlement', businessApplicationId: 'app', connectorId: 'connector',
    operations: [grant, verify] };
  expect(buildTechnicalRolePatch(before, { ...before, operations: [verify, grant] }, 'version', null)).toBeNull();
  const patch = buildTechnicalRolePatch(before, { ...before, operations: [grant, verify, grant] }, 'version', null);
  expect(patch?.changes.operations?.filter(operation => operation.operationType === 'Grant')).toHaveLength(2);
});
