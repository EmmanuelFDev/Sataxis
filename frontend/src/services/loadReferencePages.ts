import type { PagedResult } from './api';

export async function loadReferencePages<T extends { id?: unknown }>(
  loadPage: (page: number, pageSize: number, signal?: AbortSignal) => Promise<PagedResult<T>>,
  signal?: AbortSignal,
): Promise<T[]> {
  const rows: T[] = [];
  const seen = new Set<string>();
  let pageSize = 1000;
  let expectedTotal: number | undefined;
  for (let page = 1; ; page++) {
    signal?.throwIfAborted();
    const result = await loadPage(page, pageSize, signal);
    expectedTotal ??= result.total;
    if (result.total !== expectedTotal || result.page !== page || result.pageSize < 1) {
      throw new Error('El listado de referencias cambió durante la carga. Actualizá para volver a consultarlo.');
    }
    pageSize = result.pageSize;
    for (const row of result.items) {
      const id = String(row.id ?? '');
      if (!id || seen.has(id)) throw new Error('No se pudo obtener un listado completo de referencias. Actualizá para volver a consultarlo.');
      seen.add(id);
      rows.push(row);
    }
    if (rows.length === expectedTotal) return rows;
    if (rows.length > expectedTotal || result.items.length === 0) {
      throw new Error('La consulta devolvió referencias incompletas. Actualizá para volver a consultarlas.');
    }
  }
}
