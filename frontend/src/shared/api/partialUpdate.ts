import isEqual from 'lodash.isequal';

export type PatchChanges<T> = T extends readonly unknown[] ? T
  : T extends Date ? T
    : T extends object ? { [K in keyof T]?: PatchChanges<T[K]> } : T;

export type PatchRequest<TPut extends object> = {
  rowVersion: string;
  operationReason?: string | null;
  changes: PatchChanges<TPut>;
};

// Límite genérico JSON: no interpreta propiedades ni relaciones de un dominio.
function isJsonObject(value: unknown): value is Record<string, unknown> {
  return value !== null && typeof value === 'object' && Object.getPrototypeOf(value) === Object.prototype;
}

function rejectUndefined(value: unknown): void {
  if (value === undefined) throw new Error('Un campo editable no puede tener un valor indefinido.');
  if (Array.isArray(value)) {
    for (let index = 0; index < value.length; index += 1) rejectUndefined(value[index]);
  } else if (isJsonObject(value)) {
    for (const member of Object.values(value)) rejectUndefined(member);
  }
}

function changedMembers<TPut extends object>(before: TPut, after: TPut, root = false): PatchChanges<TPut> {
  const changes: Partial<TPut> = {};
  for (const field of Object.keys(after) as (keyof TPut)[]) {
    if (root && (field === 'rowVersion' || field === 'operationReason')) continue;
    const value = after[field];
    rejectUndefined(value);
    if (isEqual(before[field], value)) continue;
    // Los objetos se envían como cambios parciales; las listas conservan su reemplazo completo.
    if (isJsonObject(before[field]) && isJsonObject(value)) {
      const nested = changedMembers(before[field], value);
      if (Object.keys(nested).length) changes[field] = nested as TPut[typeof field];
    } else changes[field] = structuredClone(value);
  }
  return changes as PatchChanges<TPut>;
}

/** Comparar sólo el contrato editable, nunca una respuesta completa de la API. */
export function buildPartialUpdate<TPut extends object>(
  before: TPut,
  after: TPut,
  rowVersion: string | undefined,
  operationReason?: string | null,
): PatchRequest<TPut> | null {
  if (!rowVersion) throw new Error('Falta la versión original. Recargue los datos antes de guardar.');
  const changes = changedMembers(before, after, true);
  return Object.keys(changes).length ? { rowVersion, changes, ...(operationReason !== undefined ? { operationReason } : {}) } : null;
}
