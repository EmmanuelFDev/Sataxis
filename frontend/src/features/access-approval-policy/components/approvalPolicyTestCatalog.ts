import { fireEvent, screen } from '@testing-library/react';
import type { ActionExecutionPolicy, OperationReasonMode } from '../domain/accessApprovalPolicyTypes';

/** Contrato del catálogo efectivo, separado de la CM que el formulario está definiendo. */
export function withPolicyAdministrationPolicies(actions: readonly ActionExecutionPolicy[], mode: OperationReasonMode = 'Optional'): ActionExecutionPolicy[] {
  const administration: ActionExecutionPolicy[] = ['Create', 'UpdateAttributes', 'Activate', 'Deactivate', 'Delete'].map(operationType => ({
    entityType: 'ActionGovernancePolicy', operationType, mode: 'Immediate', requiredApprovalCount: 0,
    status: 'Default', policyId: null, allowedModes: ['Immediate', 'Governed'], operationReasonMode: mode,
  }));
  return [...actions, ...administration.filter(item => !actions.some(existing => existing.entityType === item.entityType && existing.operationType === item.operationType))];
}

export function selectPolicyOperation(label: string) {
  const operations = screen.getByRole('combobox', { name: 'Operaciones' });
  fireEvent.click(operations);
  fireEvent.click(screen.getByRole('button', { name: `Seleccionar ${label}` }));
  fireEvent.keyDown(operations, { key: 'Escape' });
}
