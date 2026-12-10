import type { EntityId } from '@/shared/entityId';

export interface ResolveModalNavigationOptions {
  state?: unknown;
  /** @deprecated Los IDs de entidad en query string son deliberadamente inertes. */
  searchParams?: URLSearchParams;
}

export interface ModalNavigationResolution {
  id: EntityId | null;
  mode: 'view' | 'edit' | null;
}

/**
 * Función pura para resolver la intención de navegación y apertura de modal.
 *
 * Resuelve exclusivamente aliases heredados de `location.state`.
 * Los IDs presentes en query string son deliberadamente inertes.
 *
 * @deprecated Las features nuevas deben declarar sus claves de dominio y usar
 * resolveEntityNavigation. Este resolver conserva exclusivamente compatibilidad
 * con enlaces heredados que todavía usan aliases genéricos.
 */
export function resolveModalNavigation({
  state,
}: ResolveModalNavigationOptions): ModalNavigationResolution {
  const stateObj = (state && typeof state === 'object' ? state : {}) as Record<string, unknown>;

  const stateEditId = stateObj.editId ? String(stateObj.editId) : null;
  if (stateEditId) return { id: stateEditId, mode: 'edit' };

  const stateViewId = stateObj.viewId ? String(stateObj.viewId) : null;
  if (stateViewId) return { id: stateViewId, mode: 'view' };

  const stateFocusId = stateObj.focusId ? String(stateObj.focusId) : null;
  if (stateFocusId) return { id: stateFocusId, mode: 'view' };

  const statePersonId = stateObj.personId ? String(stateObj.personId) : null;
  if (statePersonId) return { id: statePersonId, mode: 'view' };

  const stateRunId = stateObj.runId ? String(stateObj.runId) : null;
  if (stateRunId) return { id: stateRunId, mode: 'view' };

  const stateTaskId = stateObj.taskId ? String(stateObj.taskId) : null;
  if (stateTaskId) return { id: stateTaskId, mode: stateObj.mode === 'edit' ? 'edit' : 'view' };

  const stateItemId = stateObj.itemId ? String(stateObj.itemId) : null;
  if (stateItemId) return { id: stateItemId, mode: stateObj.mode === 'edit' ? 'edit' : 'view' };

  const stateDirectId = stateObj.id ? String(stateObj.id) : null;
  if (stateDirectId) return { id: stateDirectId, mode: stateObj.mode === 'edit' ? 'edit' : 'view' };

  return { id: null, mode: null };
}

export default resolveModalNavigation;
