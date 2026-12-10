import type { EntityId } from '@/shared/entityId';

export type AccessChangeTaskTab = 'model' | 'access';

export const ACCESS_CHANGE_TASK_TAB_LABELS = {
  model: 'Cambios y operaciones generales',
  access: 'Operaciones de acceso',
} as const satisfies Record<AccessChangeTaskTab, string>;

export interface AccessChangeTaskRouteState {
  tab?: AccessChangeTaskTab;
  id?: EntityId | null;
  itemId?: EntityId | null;
  taskId?: EntityId | null;
  modelTaskId?: EntityId | null;
  viewId?: EntityId | null;
  editId?: EntityId | null;
  focusId?: EntityId | null;
  mode?: 'view' | 'edit';
}

export interface AccessRemediationTaskNavigation {
  to: '/access-change-tasks';
  replace: false;
  state: { tab: 'access'; taskId: string; mode: 'view' };
}

export interface AccessModelChangeTaskNavigation {
  to: '/access-change-tasks';
  replace: false;
  state: { tab: 'model'; modelTaskId: string; mode: 'view' };
}

// Este enlace se abre en otra pestaña para conservar el formulario original.
// Sólo se acepta un identificador público y se usa la consulta habitual de la ficha.
export function readConflictTask(search: string): AccessChangeTaskRouteState | null {
  const params = new URLSearchParams(search);
  const id = params.get('blockingTask');
  const tab = params.get('kind');
  if (!id || !/^[\da-f]{8}-(?:[\da-f]{4}-){3}[\da-f]{12}$/i.test(id)) return null;
  if (tab === 'model') return accessModelChangeTaskNavigation(id).state;
  if (tab === 'access') return accessRemediationTaskNavigation(id).state;
  return null;
}

export function accessChangeTasksTabNavigation(tab: AccessChangeTaskTab) {
  return {
    to: '/access-change-tasks',
    state: { tab } satisfies AccessChangeTaskRouteState,
  } as const;
}

export function accessRemediationTaskNavigation(taskId: EntityId): AccessRemediationTaskNavigation {
  return {
    to: '/access-change-tasks',
    replace: false,
    state: { tab: 'access', taskId: String(taskId), mode: 'view' },
  };
}

export function accessModelChangeTaskNavigation(taskId: EntityId): AccessModelChangeTaskNavigation {
  return {
    to: '/access-change-tasks',
    // Otra tarea en el mismo pathname debe conservar la anterior en el historial.
    replace: false,
    state: { tab: 'model', modelTaskId: String(taskId), mode: 'view' },
  };
}
