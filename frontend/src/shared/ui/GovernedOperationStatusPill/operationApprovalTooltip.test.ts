import { describe, expect, it } from 'vitest';
import { governedOperationSummarySchema, type GovernedOperationApprovalSummary } from '@/shared/governed-operations/governedOperationSchema';
import { governedOperationStatusTooltip } from './GovernedOperationStatusPill';

const operation = governedOperationSummarySchema.parse({
  taskId: '11111111-1111-4111-8111-111111111111', entityType: 'Person', operationType: 'Deactivate',
  actionLabel: 'Desactivación y edición', jobType: 'AgilePersonLifecycle', status: 'Paused',
  presentationState: 'PendingApproval', summary: '', elementLabel: 'Identidad Ana Prueba',
  requestedAt: '2026-11-03T20:00:00Z', availableAt: '2026-11-03T20:00:00Z',
  isPending: true, isTerminal: false, applied: false, effectiveState: 'Pending',
  childSummary: { total: 0, active: 0, failed: 0, completed: 0, cancelled: 0 },
});
const approval = (type: string, required: number, status = 'Pending', count = 0): GovernedOperationApprovalSummary => ({
  entityType: 'Person', operationType: type, operationLabel: type === 'Deactivate' ? 'Desactivación' : 'Edición',
  status: required === 0 ? 'NotRequired' : status, requiredApprovalCount: required, approvalCount: count,
});
const manual = { group: 'AccessModelChange', mode: 'Manual', status: 'WaitingManual', blockReason: '',
  policy: '', approvalCount: 1, requiredApprovalCount: 1, decidedAt: null, canRetry: false };

describe('Tooltip de aprobaciones de la propuesta conjunta', () => {
  it.each([[1, 0], [0, 1], [1, 1], [0, 0]])('distingue requisitos de desactivación %i y edición %i', (deactivation, attributes) => {
    const text = governedOperationStatusTooltip({ ...operation,
      operationApprovals: [approval('Deactivate', deactivation), approval('UpdateAttributes', attributes)] });
    expect(text).toContain(`Desactivación: ${deactivation ? 'aprobación pendiente (0/1)' : 'sin aprobación requerida'}`);
    expect(text).toContain(`Edición: ${attributes ? 'aprobación pendiente (0/1)' : 'sin aprobación requerida'}`);
    expect(text).toContain('Aplicación conjunta');
    expect(text).not.toContain('envío manual'); // Todavía no existe una decisión de despacho.
    expect(text).not.toContain('Desactivación y edición');
  });

  it('muestra aprobación parcial sin confundir el otro flujo ya aprobado', () => {
    expect(governedOperationStatusTooltip({ ...operation,
      operationApprovals: [approval('Deactivate', 1, 'Approved', 1), approval('UpdateAttributes', 2, 'Pending', 1)] }))
      .toBe('Identidad Ana Prueba · Desactivación: aprobación obtenida · Edición: aprobación pendiente (1/2) · Aplicación conjunta');
  });

  it.each([[1, 0], [0, 1], [1, 1], [0, 0]])('indica el despacho manual conjunto una vez resueltas las aprobaciones (%i/%i)', (deactivation, attributes) => {
    const text = governedOperationStatusTooltip({ ...operation, presentationState: 'WaitingManual', workerDispatch: manual,
      operationApprovals: [approval('Deactivate', deactivation, 'Approved', deactivation), approval('UpdateAttributes', attributes, 'Approved', attributes)] });
    expect(text).toContain('Aplicación conjunta; envío manual pendiente');
    expect(text).not.toContain('aprobación pendiente'); expect(text).not.toContain('Espera envío');
  });

  it.each(['Queued', 'Running'])('muestra el despacho automático en estado %s sin atribuirle espera manual', state => {
    const text = governedOperationStatusTooltip({ ...operation, presentationState: state,
      workerDispatch: { ...manual, mode: 'AutomaticAfterApproval', status: 'Queued' },
      operationApprovals: [approval('Deactivate', 1, 'Approved', 1), approval('UpdateAttributes', 0)] });
    expect(text).toContain(state === 'Queued' ? 'En cola' : 'En ejecución'); expect(text).not.toContain('manual');
  });

  it.each([['Rejected', 'NotRequired'], ['Approved', 'Rejected'], ['NotRequired', 'Rejected']])
    ('un rechazo impide presentar la parte %s/%s como cambio aplicado', (deactivation, attributes) => {
      const text = governedOperationStatusTooltip({ ...operation, presentationState: 'Rejected',
        operationApprovals: [approval('Deactivate', deactivation === 'NotRequired' ? 0 : 1, deactivation, deactivation === 'Approved' ? 1 : 0),
          approval('UpdateAttributes', attributes === 'NotRequired' ? 0 : 1, attributes)] });
      expect(text).toContain('Propuesta rechazada; ningún cambio aplicado'); expect(text).not.toContain('envío manual');
    });

  it('informa un flujo ausente sin convertirlo en aprobación opcional', () => {
    const text = governedOperationStatusTooltip({ ...operation,
      operationApprovals: [approval('Deactivate', 1, 'Unavailable'), approval('UpdateAttributes', 0)] });
    expect(text).toContain('Desactivación: flujo no disponible'); expect(text).toContain('Edición: sin aprobación requerida');
  });
});
