import { expect, it } from 'vitest';
import { Check, X } from 'lucide-react';
import { accessRemediationActionItems } from './accessRemediationActionItems';
import { mapAccessRemediationTask } from '../../domain/accessRemediationTask.mapper';
import type { AccessRemediationOperationalRowDto } from '../../api/accessRemediationTasks.dto';

const no = { allowed: false, visible: false, blockReason: 'Sin permiso' };
const yes = { allowed: true, visible: true, blockReason: '' };
const base: AccessRemediationOperationalRowDto = {
  id: 'acceso', status: 'Created', isAutomatic: false, requiredApprovalCount: 0, approvalCount: 0,
  actionCapabilities: { canApprove: no, canReject: no, canAssign: no, canQueue: no, canObserve: no,
    canRecoverSap: no, canCompleteManual: no, canRegisterException: no, canVerify: no, canRecalculate: no,
    canReopen: no, canBulkSelect: no },
};

it('usa los mismos iconos de decisión que la píldora de Tareas pendientes', () => {
  const task = mapAccessRemediationTask({ ...base, status: 'PendingApproval', canDecideApproval: true,
    requiredApprovalCount: 1,
    actionCapabilities: { ...base.actionCapabilities!, canApprove: yes, canReject: yes } });
  const actions = accessRemediationActionItems(task);
  expect(actions.find(action => action.action === 'approve')).toMatchObject({ Icon: Check, className: undefined });
  expect(actions.find(action => action.action === 'reject')).toMatchObject({ Icon: X, className: undefined });
});

it('ofrece registrar Motivo sólo si el backend habilita esa tarea pendiente', () => {
  expect(accessRemediationActionItems(mapAccessRemediationTask(base)).map(action => action.action)).not.toContain('provide-reason');
  const task = mapAccessRemediationTask({ ...base, canSupplyOperationReason: true, rowVersion: 'AAAAAAAAAAE=' });
  expect(accessRemediationActionItems(task).map(action => action.action)).toContain('provide-reason');
});

it('conserva el registro manual sin aprobaciones y lo retira si existe procesamiento activo', () => {
  const dto = { ...base, actionCapabilities: { ...base.actionCapabilities!, canCompleteManual: yes } };
  const actions = accessRemediationActionItems(mapAccessRemediationTask(dto));
  expect(actions.map(action => action.label)).toEqual(['Registrar ejecución manual']);
  expect(accessRemediationActionItems(mapAccessRemediationTask({ ...dto, executionQueueStatus: 'Running' }))).toEqual([]);
});

it('conserva ambas verificaciones, sin ofrecerlas después de un fallo verificado', () => {
  const dto = { ...base, status: 'VerificationPending', actionCapabilities: { ...base.actionCapabilities!, canVerify: yes } };
  expect(accessRemediationActionItems(mapAccessRemediationTask(dto)).map(action => action.action)).toEqual(['verify-success', 'verify-failure']);
  expect(accessRemediationActionItems(mapAccessRemediationTask({ ...dto, status: 'Failed' }))).toEqual([]);
});

it('mantiene visible el despacho bloqueado y conserva su motivo sin permitir ejecución', () => {
  const task = mapAccessRemediationTask({ ...base, status: 'Approved', isAutomatic: true,
    actionCapabilities: { ...base.actionCapabilities!, canQueue: { allowed: false, visible: true, blockReason: 'El destino está deshabilitado' } },
    workerDispatch: { canRetry: true } });
  const action = accessRemediationActionItems(task).find(item => item.action === 'queue')!;
  expect(action.label).toBe('Reintentar despacho');
  expect(action.disabled).toBe(true);
  expect(action.tooltip).toBe('El destino está deshabilitado');
});

it.each([null, { canRetry: true }, { canRetry: false }])(
  'presenta Reintentar para una ejecución fallida sin depender de metadata de despacho %j', workerDispatch => {
    const task = mapAccessRemediationTask({ ...base, status: 'Failed', executionQueueStatus: 'Failed', isAutomatic: true,
      actionCapabilities: { ...base.actionCapabilities!, canQueue: yes }, workerDispatch });
    const action = accessRemediationActionItems(task).find(item => item.action === 'queue')!;
    expect(action.label).toBe('Reintentar');
    expect(action.disabled).toBe(false);
    expect(action.tooltip).toBe('Reintentar operación');
  },
);

it('conserva visible y bloqueado el reintento que el servidor no permite', () => {
  const task = mapAccessRemediationTask({ ...base, status: 'Failed', executionQueueStatus: 'Failed', isAutomatic: true,
    actionCapabilities: { ...base.actionCapabilities!, canQueue: { allowed: false, visible: true, blockReason: 'Debe resolver el efecto externo.' } } });
  const action = accessRemediationActionItems(task).find(item => item.action === 'queue')!;
  expect(action.label).toBe('Reintentar');
  expect(action.disabled).toBe(true);
  expect(action.tooltip).toBe('Debe resolver el efecto externo.');
});

it('el primer envío conserva su etiqueta y no ofrece reintento sin permiso', () => {
  const task = mapAccessRemediationTask({ ...base, status: 'Approved', isAutomatic: true,
    actionCapabilities: { ...base.actionCapabilities!, canQueue: yes } });
  expect(accessRemediationActionItems(task).find(item => item.action === 'queue')?.label).toBe('Enviar al Worker');
  expect(accessRemediationActionItems(mapAccessRemediationTask({ ...base, status: 'Failed', isAutomatic: true }))
    .some(item => item.action === 'queue')).toBe(false);
});

it('la resolución manual requiere observar y no se ofrece durante una consulta activa', () => {
  const dto = { ...base, status: 'Failed', isDryRunOnly: false, canObserve: true, canResolveManualFailure: true,
    actionCapabilities: { ...base.actionCapabilities!, canObserve: yes } };
  expect(accessRemediationActionItems(mapAccessRemediationTask(dto)).map(action => action.action)).toEqual(['observe', 'resolve-manual']);
  expect(accessRemediationActionItems(mapAccessRemediationTask({ ...dto, observation: { status: 'Running' } }))).toEqual([]);
});
