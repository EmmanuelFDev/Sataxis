import { expect, it } from 'vitest';
import { governedModelTaskFeedback } from '@/shared/governed-operations/governedModelChangeFeedback';
import { mapAccessChangeTask } from './accessChangeTask.mapper';
import { getModelChangeStatusPresentation, resolveModelChangeLifecycleStatus } from './accessChangeTask.presentation';

const id = '11111111-1111-4111-8111-111111111111';

it('mantiene separadas la propuesta y la evidencia de lo aplicado', () => {
  const task = mapAccessChangeTask({
    id, applicationStatus: 'Applied', executor: 'Api',
    snapshot: { beforeJson: '{"name":"Inicial"}', afterJson: '{"name":"Propuesto"}', effectiveJson: '{"name":"Final"}' },
  });
  expect(task.snapshot?.beforeJson).toContain('Inicial');
  expect(task.snapshot?.afterJson).toContain('Propuesto');
  expect(task.snapshot?.effectiveJson).toContain('Final');
  expect(mapAccessChangeTask({ id, snapshot: { afterJson: '{}' } }).snapshot?.effectiveJson).toBeFalsy();
});

it.each([
  ['Applied', 'Completed', 'Aplicada', 'se aplicó correctamente'],
  ['Accepted', 'PendingExecution', 'Aplicación por confirmar', 'Falta confirmar'],
  ['PendingApproval', 'PendingApproval', 'Pendiente de aprobación', 'solicitó la aprobación'],
  ['Withdrawn', 'Cancelled', 'Retirada', 'retirada'],
  ['Rejected', 'Rejected', 'Rechazada', 'rechazada'],
  ['Failed', 'Failed', 'Error de aplicación', 'no se aplicó'],
  ['PendingReason', 'Other', 'Pendiente de motivo', 'Falta registrar'],
] as const)('presenta la ficha local %s sin datos técnicos de cola', (applicationStatus, lifecycle, label, message) => {
  const task = mapAccessChangeTask({ id, executor: 'Api', applicationStatus, status: applicationStatus });
  expect(task.workerJobId).toBeNull();
  expect(resolveModelChangeLifecycleStatus(task)).toBe(lifecycle);
  expect(getModelChangeStatusPresentation(task).label).toBe(label);
  expect(governedModelTaskFeedback(task)).toContain(message);
  expect(governedModelTaskFeedback(task)).not.toContain('Worker');
});

it('conserva el voto al informar el fallo y distingue los históricos de despacho', () => {
  const result = mapAccessChangeTask({ id, executor: 'Api', applicationStatus: 'Failed', approvalStatus: 'Approved' });
  expect(governedModelTaskFeedback(result)).toContain('Aprobación registrada. El cambio no se aplicó.');
  expect(governedModelTaskFeedback({ workerDispatch: { status: 'WaitingManual' } })).toContain('envío manual al Worker');
  expect(governedModelTaskFeedback({ executor: 'Worker', workerDispatch: { status: 'Queued' } })).toContain('enviado al Worker');
});
