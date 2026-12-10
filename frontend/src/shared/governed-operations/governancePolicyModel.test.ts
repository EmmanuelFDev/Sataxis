import { expect, it } from 'vitest';
import type { ActionExecutionPolicy } from '@/features/access-approval-policy/domain/accessApprovalPolicyTypes';
import { policyAdministrationReasonPolicy, policyModelFeedback } from './governancePolicyModel';

const action = (operationType: string, mode: 'Hidden' | 'Optional' | 'Required', approval = false): ActionExecutionPolicy => ({
  entityType: 'ActionGovernancePolicy', operationType, mode: 'Governed', requiredApprovalCount: approval ? 1 : 0,
  status: 'Active', policyId: 'política-administradora', allowedModes: ['Immediate', 'Governed'],
  operationReasonMode: mode, operationReasonRequiredByApproval: approval,
});

it('usa la CM de la operación administrativa aunque el modo general sea distinto', () => {
  expect(policyAdministrationReasonPolicy([action('Delete', 'Hidden')], 'ActionGovernancePolicy', ['Delete'], 'Required'))
    .toEqual({ mode: 'Hidden', requiredByApproval: false });
  expect(policyAdministrationReasonPolicy([action('Delete', 'Required', true)], 'ActionGovernancePolicy', ['Delete'], 'Hidden'))
    .toEqual({ mode: 'Required', requiredByApproval: true });
});
it('combina sólo las operaciones realmente solicitadas y exige el contrato completo', () => {
  const policies = [action('UpdateAttributes', 'Optional'), action('Activate', 'Required', true), action('Deactivate', 'Hidden')];
  expect(policyAdministrationReasonPolicy(policies, 'ActionGovernancePolicy', ['UpdateAttributes', 'Activate'], 'Optional'))
    .toEqual({ mode: 'Required', requiredByApproval: true });
  expect(policyAdministrationReasonPolicy(policies, 'ActionGovernancePolicy', ['Deactivate'], 'Optional'))
    .toEqual({ mode: 'Hidden', requiredByApproval: false });
  expect(policyAdministrationReasonPolicy(policies, 'ActionGovernancePolicy', ['Delete'], 'Optional')).toBeNull();
  expect(policyAdministrationReasonPolicy(policies, 'ActionGovernancePolicy', ['Activate'], undefined)).toBeNull();
});
it('el mensaje describe la respuesta autoritativa y conserva la confirmación de aplicación inmediata', () => {
  expect(policyModelFeedback({}, 'Política activada.')).toBe('Política activada.');
  expect(policyModelFeedback({ governedTask: { id: 'tarea', snapshot: { status: 'PendingApproval' } } }, 'Política activada.'))
    .toBe('Se solicitó la aprobación para realizar el cambio.');
  expect(policyModelFeedback({ governedTask: { id: 'tarea', workerDispatch: { status: 'Queued' } } }, 'Política eliminada.'))
    .toBe('El cambio fue enviado al Worker.');
});
