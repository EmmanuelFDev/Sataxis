// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { ApprovalObligationSelect, approvalDecisionTarget } from './ApprovalObligationSelect';
import type { ApprovalFlow, ApprovalStep } from './approvalFlow';

const first: ApprovalStep = { level: 1, approver: 'Administradores SATAxis', approverType: 'Group', status: 'Pending',
  decidedBy: null, comment: null, decidedAt: null, obligationId: 'grupo', cycleId: 'ciclo', rowVersion: 'version' };
const second: ApprovalStep = { ...first, obligationId: 'responsable', approver: 'Responsable de la Unidad', approverType: 'Responsible' };
const originalScrollIntoView = Object.getOwnPropertyDescriptor(HTMLElement.prototype, 'scrollIntoView');
function flow(steps: ApprovalStep[] = [first], eligibleObligationIds = steps.map(step => step.obligationId!)): ApprovalFlow {
  return { workflowId: 'flujo', operationLabel: 'Trasladar Unidad/Posición', policyName: 'Traslados', status: 'Pending',
    requiredApprovalCount: 1, approvalCount: 0, currentLevel: 1, canApprove: true, canReject: true, steps, eligibleObligationIds };
}
beforeEach(() => {
  Object.defineProperty(HTMLElement.prototype, 'scrollIntoView', { configurable: true, value: vi.fn() });
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
});
afterEach(() => {
  cleanup(); vi.unstubAllGlobals();
  if (originalScrollIntoView) Object.defineProperty(HTMLElement.prototype, 'scrollIntoView', originalScrollIntoView);
  else Reflect.deleteProperty(HTMLElement.prototype, 'scrollIntoView');
});

it.each(['User', 'Group', 'Responsible'])('resuelve la única designación %s sin combo ni cambios del borrador', approverType => {
  const current = flow([{ ...first, approverType }, second], [first.obligationId!]);
  const change = vi.fn();
  render(<ApprovalObligationSelect flow={current} value="" onChange={change} />);
  expect(screen.queryByRole('combobox')).toBeNull();
  expect(change).not.toHaveBeenCalled();
  expect(approvalDecisionTarget(current, '')).toEqual({ obligationId: 'grupo', cycleId: 'ciclo', rowVersion: 'version' });
});

it('varias opciones requieren selección explícita y conservan los identificadores de la elegida', async () => {
  const current = flow([first, second]);
  const change = vi.fn();
  render(<ApprovalObligationSelect flow={current} value="" onChange={change} />);
  expect(approvalDecisionTarget(current, '')).toBeUndefined();
  expect(approvalDecisionTarget(current, 'otra')).toBeUndefined();
  fireEvent.keyDown(screen.getByRole('combobox'), { key: 'ArrowDown' });
  fireEvent.click(await screen.findByRole('option', { name: second.approver }));
  await waitFor(() => expect(change).toHaveBeenCalledWith('responsable'));
  expect(approvalDecisionTarget(current, 'responsable')).toEqual({ obligationId: 'responsable', cycleId: 'ciclo', rowVersion: 'version' });
});

it('sin designaciones elegibles no muestra selector ni resuelve un destino anterior', () => {
  const current = flow([first], []);
  render(<ApprovalObligationSelect flow={current} value="grupo" onChange={vi.fn()} />);
  expect(screen.queryByRole('combobox')).toBeNull();
  expect(approvalDecisionTarget(current, 'grupo')).toBeUndefined();
  expect(approvalDecisionTarget(null, '')).toBeUndefined();
});

it.each(['obligationId', 'cycleId', 'rowVersion'] as const)('no permite decidir sin %s', field => {
  const current = flow([{ ...first, [field]: null }], ['grupo']);
  expect(approvalDecisionTarget(current, '')).toBeUndefined();
});

it('al refrescar usa la opción y versión actuales sin heredar selección de otro flujo', () => {
  const change = vi.fn();
  const view = render(<ApprovalObligationSelect flow={flow()} value="" onChange={change} />);
  const expanded = flow([first, second]);
  view.rerender(<ApprovalObligationSelect flow={expanded} value="" onChange={change} />);
  expect(screen.getByRole('combobox')).toBeTruthy();
  expect(approvalDecisionTarget(expanded, '')).toBeUndefined();
  const refreshed = flow([{ ...second, cycleId: 'ciclo-nuevo', rowVersion: 'version-nueva' }]);
  view.rerender(<ApprovalObligationSelect flow={refreshed} value="grupo" onChange={change} />);
  expect(screen.queryByRole('combobox')).toBeNull();
  expect(change).not.toHaveBeenCalled();
  expect(approvalDecisionTarget(refreshed, 'grupo')).toEqual({ obligationId: 'responsable', cycleId: 'ciclo-nuevo', rowVersion: 'version-nueva' });
});
