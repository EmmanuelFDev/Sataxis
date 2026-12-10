import { describe, expect, it } from 'vitest';
import { governedOperationSummarySchema } from '@/shared/governed-operations/governedOperationSchema';
import { mapAccessChangeTask } from '@/features/access-change-tasks/domain/accessChangeTask.mapper';
import { workerOperationTitle } from '@/features/worker-operations/domain/workerOperationPresentation';
import { governedOperationStatusLabel, governedOperationStatusTooltip } from './GovernedOperationStatusPill';

const operation = governedOperationSummarySchema.parse({
  taskId: '11111111-1111-4111-8111-111111111111', entityType: 'Person',
  operationType: 'Deactivate', operationLabel: 'Desactivar Persona y actualizar Persona',
  actionLabel: 'Desactivación y edición', jobType: 'AgilePersonLifecycle', status: 'Paused',
  presentationState: 'PendingApproval', summary: 'Desactivación y edición pendiente de aprobación.',
  requestedAt: '2026-11-03T20:00:00Z', availableAt: '2026-11-03T20:00:00Z',
  isPending: true, isTerminal: false, applied: false, effectiveState: 'Pending',
  childSummary: { total: 0, active: 0, failed: 0, completed: 0, cancelled: 0 },
});

describe('Presentación compartida de una tarea con varias operaciones', () => {
  it.each(['PendingApproval', 'WaitingManual', 'Running', 'Retry', 'Failed', 'Scheduled',
    'AppliedWithChildren', 'PendingVerification', 'RequiresAttention', 'OrganizationalAccessScheduled', 'OrganizationalAccessRunning'])
    ('conserva ambas operaciones en el estado %s', state => {
      const label = governedOperationStatusLabel({ ...operation, presentationState: state });
      expect(label).toContain('Desactivación y edición');
    });

  it('mantiene la etiqueta breve y el contexto de la entidad relacionada en su tooltip', () => {
    const related = { ...operation, elementTypeLabel: 'Identidad', elementLabel: 'Identidad Ana Prueba' };
    expect(governedOperationStatusLabel(related)).toBe('Identidad - Desactivación y edición - Pendiente de aprobación');
    expect(governedOperationStatusTooltip(related)).toBe('Identidad Ana Prueba · Desactivación y edición · Pendiente de aprobación');
    expect(governedOperationStatusTooltip(operation)).toBe('Desactivar Persona y actualizar Persona · Pendiente de aprobación');
  });

  it('conserva la presentación de una tarea histórica de una sola operación', () => {
    expect(governedOperationStatusLabel({ ...operation, actionLabel: null, operationLabel: 'Desactivar Persona' }))
      .toBe('Desactivación pendiente de aprobación');
  });

  it('usa ambas operaciones en el modelo que comparten catálogo, detalle y diálogos', () => {
    const task = mapAccessChangeTask({ id: operation.taskId, jobType: operation.jobType,
      operationType: operation.operationType, operationLabel: operation.operationLabel ?? '',
      actionLabel: operation.actionLabel, entityType: operation.entityType, status: operation.status,
      payloadJson: '{}', resultJson: '{}', summary: operation.summary, createdAt: operation.requestedAt,
      availableAt: operation.availableAt, progressPercent: 0, progressCurrent: 0, progressTotal: 0,
      errorMessage: '', correlationId: '' });
    expect(task.operationTranslated).toBe('Desactivación y edición');
    expect(task.displayTitle).toBe('Desactivar Persona y actualizar Persona');
  });

  it('muestra la etiqueta autoritativa en la cola del Worker sin interpretar el payload', () => {
    expect(workerOperationTitle({ jobType: operation.jobType, operationLabel: operation.operationLabel,
      payloadJson: '{}' })).toBe('Desactivar Persona y actualizar Persona');
    expect(workerOperationTitle({ jobType: 'ConnectorRead' })).toBeTruthy();
  });

  it.each([
    ['Grant', 'Otorgar acceso · Ítem de Certificación'],
    ['Revoke', 'Revocar acceso · Ítem de Certificación'],
  ])('conserva el origen del Ítem para %s aunque use la política de Desvíos', (operationType, title) => {
    const payloadJson = JSON.stringify({ governanceEntityType: 'AccessDeviation',
      businessPolicyScopes: [{ entityType: 'AccessDeviation', operationType }] });
    const task = mapAccessChangeTask({ id: operation.taskId, jobType: 'OperationalCatalogLifecycle',
      entityType: 'CertificationItem', operationType, operationLabel: title, status: 'Paused',
      payloadJson, resultJson: '{}', progressPercent: 0, progressCurrent: 0, progressTotal: 0 });
    expect(task.displayEntity).toBe('Ítem de Certificación');
    expect(task.displayTitle).toBe(title);
    expect(task.entityType).toBe('CertificationItem');
    expect(task.payloadJson).toBe(payloadJson);
    expect(workerOperationTitle({ jobType: task.jobType, operationLabel: title, payloadJson })).toBe(title);
  });

  it('usa la etiqueta breve de Seguridad y conserva cada operación en el tooltip', () => {
    const security = governedOperationSummarySchema.parse({ ...operation,
      entityType: 'SysGroup', operationType: 'UpdateSystemRoles', actionLabel: 'Roles y membresías',
      elementTypeLabel: 'Grupo del Sistema', elementLabel: 'Grupo QA',
      presentationState: 'Queued', operationApprovals: [
        { entityType: 'SysGroup', operationType: 'UpdateSystemRoles', operationLabel: 'Modificar Roles del Sistema · Grupo de acceso del Sistema', status: 'NotRequired', requiredApprovalCount: 0, approvalCount: 0 },
        { entityType: 'SysUser', operationType: 'UpdateSystemAssignments', operationLabel: 'Modificar Grupos y Roles directos · Usuario del Sistema', status: 'NotRequired', requiredApprovalCount: 0, approvalCount: 0 },
      ],
    });
    expect(governedOperationStatusLabel(security)).toBe('Grupo del Sistema - Roles y membresías - En cola');
    expect(governedOperationStatusTooltip(security)).toBe('Grupo QA · Roles: sin aprobación requerida · Membresías: sin aprobación requerida · Aplicación conjunta · En cola');
  });
});
