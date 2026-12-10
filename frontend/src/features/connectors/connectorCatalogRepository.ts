import { api } from '@/services/api';

/** Reúne el catálogo completo para ordenar antes de la paginación visible. */
export async function readAllConnectorCatalogPages<T>(load: (page: number, pageSize: number, signal?: AbortSignal) => Promise<{ items: T[]; total: number }>, signal?: AbortSignal): Promise<T[]> {
  const rows: T[] = [];
  for (let page = 1; ; page++) {
    signal?.throwIfAborted();
    const result = await load(page, 500, signal);
    if (!Array.isArray(result.items) || !Number.isSafeInteger(result.total) || result.total < 0)
      throw new Error('No se pudo confirmar la cantidad total de registros del catálogo.');
    rows.push(...result.items);
    if (rows.length >= result.total) return rows;
    if (!result.items.length) throw new Error('El catálogo cambió durante la carga. Actualizá el listado para volver a consultar todas las filas.');
  }
}

export function loadOperationalConnectorCatalog<T>(resource: 'connectors' | 'technicalconnections', signal?: AbortSignal) {
  return readAllConnectorCatalogPages<T>((page, pageSize) => api.raw(`/api/${resource}/operationallist?page=${page}&pageSize=${pageSize}`, { signal: signal }), signal);
}

export function loadOperationalConnectorRecords<T>(resource: 'connectors' | 'technicalconnections', ids: readonly string[]): Promise<readonly T[]> {
  return Promise.all(ids.map(id => api.get<T>(resource, id)));
}
