import type { EntityId } from '@/shared/entityId';
import type { AccessChangeTask } from './accessChangeTask.types';
import { canRetryLocalBatch } from './accessChangeTask.capabilities';

export interface RetryApplicationOutcome {
  id: EntityId;
  summary: string;
  result: 'Aplicada' | 'Fallida' | 'No iniciada' | 'Por confirmar';
  detail?: string;
}

interface RetryOperations {
  validate: (items: { id: EntityId; rowVersion: string }[]) => Promise<{ count: number }>;
  retry: (id: EntityId, rowVersion: string) => Promise<AccessChangeTask>;
  read: (id: EntityId) => Promise<AccessChangeTask>;
  active: () => boolean;
}

export async function retryLocalApplications(tasks: AccessChangeTask[], operations: RetryOperations) {
  if (!tasks.length || tasks.length > 200 || new Set(tasks.map(t => String(t.id))).size !== tasks.length) {
    throw new Error('Seleccioná entre 1 y 200 fichas distintas.');
  }
  const items = tasks.map(task => {
    if (!canRetryLocalBatch(task) || !task.applicationRowVersion) {
      throw new Error('La selección incluye fichas que no admiten reintento local.');
    }
    return { id: task.id, rowVersion: task.applicationRowVersion };
  });
  const validation = await operations.validate(items);
  if (validation.count !== items.length) throw new Error('No se pudo validar la selección completa.');
  const outcomes = tasks.map<RetryApplicationOutcome>(({ id, summary }) => ({ id, summary, result: 'No iniciada' }));
  for (const [index, item] of items.entries()) {
    if (!operations.active()) break;
    const outcome = outcomes[index];
    let current: AccessChangeTask | undefined;
    try {
      current = await operations.retry(item.id, item.rowVersion);
    } catch (error) {
      outcome.detail = error instanceof Error ? error.message : 'No se recibió la respuesta.';
      try { current = await operations.read(item.id); }
      catch { /* Queda pendiente la confirmación. Nunca repetir una escritura a ciegas. */ }
    }
    if (current?.executor === 'Api' && String(current.id) === String(item.id)) {
      if (current.applicationStatus === 'Applied') {
        outcome.result = 'Aplicada';
        outcome.detail = undefined;
        continue;
      }
      if (current.applicationStatus === 'Failed' && current.applicationRowVersion
        && current.applicationRowVersion !== item.rowVersion) {
        outcome.result = 'Fallida';
        outcome.detail = 'Consultá el detalle de la ficha antes de volver a intentar.';
        continue;
      }
    }
    outcome.result = 'Por confirmar';
    outcome.detail = 'Actualizá la ficha y verificá el resultado antes de volver a intentar.';
    break;
  }
  return outcomes;
}
