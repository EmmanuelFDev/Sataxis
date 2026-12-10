import type { PersonOrganizationalMovement } from './personOrganization.types';

export function getPersonOrganizationalMovementTab(
  movement: PersonOrganizationalMovement,
): 'assigned' | 'scheduled' | 'history' {
  if (movement.canCancelReturn) return 'scheduled';
  if (movement.cancelledAt || movement.compensatedAt) return 'history';
  // Las capacidades se calculan en el servidor con la vigencia efectiva del destino.
  if (movement.canCancel) return 'scheduled';
  if (movement.isCurrent || movement.canCompensate) return 'assigned';
  return 'history';
}
