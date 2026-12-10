import type { PersonAgileRoleAssignmentItem } from '../agile/domain/personAgileAssignment.types';

export function personAgileAssignmentCreatedMessage(
  created: Pick<PersonAgileRoleAssignmentItem, 'executionQueueItemStatus' | 'requiredApprovalCount' | 'governedOperations'>,
): string {
  const operation = created.governedOperations?.[0];
  switch (operation?.workerDispatch?.status) {
    case 'PendingApproval':
      return 'Se solicitó la aprobación para crear la asignación. La asignación y sus accesos todavía no están efectivos.';
    case 'WaitingManual':
      return 'La asignación fue aprobada y espera el envío manual al Worker. La asignación y sus accesos todavía no están efectivos.';
    case 'Queued':
      return 'La asignación fue enviada al Worker para aplicarla.';
    case 'Blocked':
      return 'La asignación fue aprobada, pero el despacho al Worker quedó bloqueado.';
    case 'DispatchFailed':
      return 'La asignación fue registrada, pero no pudo enviarse al Worker.';
  }
  const requiredApprovalCount = Math.max(0, Number(created.requiredApprovalCount ?? 0));
  if (requiredApprovalCount > 0) {
    const approvalLabel = requiredApprovalCount === 1
      ? '1 aprobación'
      : `${requiredApprovalCount} aprobaciones`;
    return `La asignación requiere ${approvalLabel} antes de poder ejecutarse.`;
  }
  if (created.executionQueueItemStatus === 'Queued') {
    return 'La asignación no requiere aprobación y fue enviada al Worker para aplicar y verificar los accesos.';
  }
  if (created.executionQueueItemStatus === 'Scheduled') {
    return 'La asignación no requiere aprobación y quedó programada para su ejecución.';
  }
  return 'La asignación no requiere aprobación y quedó pendiente de aplicar ahora o programar.';
}
