import { sataxisChoose } from '@/features/dialogs/SataxisDialogs';
import type { PersonLifecycleImpact, PersonLinkedUserAction } from '../../api/peopleRepository';

export const linkedUserPermissionMessage = 'El cambio también afecta al Usuario del Sistema vinculado. Necesitás permiso para realizar esa acción sobre el usuario.';

export async function choosePersonLinkedUserAction(
  user: NonNullable<PersonLifecycleImpact['user']>, canDeactivate: boolean, canDelete: boolean,
) {
  const options: { value: PersonLinkedUserAction; label: string }[] = [];
  if (!user.isActive || canDeactivate) options.push({ value: 'Deactivate', label: 'Conservar usuario desactivado' });
  if (user.isActive && canDeactivate) options.push({ value: 'Deactivate', label: 'Desactivar Usuario' });
  if (canDelete) options.push({ value: 'Delete', label: 'Eliminar Usuario' });
  if (!options.length) return null;
  return sataxisChoose<PersonLinkedUserAction>(`Seleccione qué acción realizar con el Usuario del Sistema ${user.username} al aplicarse la solicitud.`,
    'Usuario del Sistema vinculado', options);
}

export function personLifecycleWarning(impact: PersonLifecycleImpact, action?: PersonLinkedUserAction) {
  const userWarning = impact.user && (impact.user.isActive || action === 'Delete')
    ? `Al aplicarse la solicitud, se ${action === 'Delete' ? 'eliminará' : 'desactivará'} el Usuario del Sistema ${impact.user.username}.`
    : null;
  const blocked = impact.blocked.length > 0
    ? `Solicitudes que podrían quedar sin un aprobador indispensable (${impact.blocked.length})\n${impact.blocked.map(item => `• ${item.title}`).join('\n')}`
    : null;
  return [userWarning, impact.assignments, blocked].filter(Boolean).join('\n\n');
}
