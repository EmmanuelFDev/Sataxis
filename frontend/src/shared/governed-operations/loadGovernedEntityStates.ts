import { z } from 'zod';
import { api } from '@/services/api';
import { governedEntityStateSchema } from './governedEntityState';
import type { GovernedResourceType } from './governedResourceState.types';

/** Lectura por conjuntos de IDs públicos; no descarga catálogos ni modifica los registros efectivos. */
export async function loadGovernedEntityStates(entityType: GovernedResourceType, ids: readonly string[], signal?: AbortSignal) {
  const requested = [...new Set(ids)].filter(Boolean);
  if (!requested.length) return [];
  const states = [];
  for (let index = 0; index < requested.length; index += 1000) {
    const response = await api.raw<unknown>(`/api/governedoperations/${entityType}/states`, {
      method: 'POST', body: JSON.stringify({ ids: requested.slice(index, index + 1000) }), signal, query: true,
    });
    states.push(...z.array(governedEntityStateSchema).parse(response));
  }
  return states;
}
