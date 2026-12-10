import type { EntityId } from '@/shared/entityId';

interface SelectorPage<T> {
  items: readonly T[];
  total: number;
  page: number;
  pageSize: number;
}

// Sólo para la acción explícita «Seleccionar todos». Guarda opciones, no DTO de edición.
// Detecta cambios de cantidad/duplicados; HTTP separados no constituyen un Snapshot.
export async function collectSelectorPages<T, TOption extends { id: EntityId }>(
  fetchPage: (page: number, pageSize: number, signal?: AbortSignal) => Promise<SelectorPage<T>>,
  toOption: (item: T) => TOption,
  signal?: AbortSignal,
): Promise<TOption[]> {
  const options = new Map<string, TOption>();
  let expected: number | undefined;
  for (let page = 1; ; page += 1) {
    signal?.throwIfAborted();
    const result = await fetchPage(page, 200, signal);
    if (result.page !== page || result.pageSize < 1 || !Number.isSafeInteger(result.total) || result.total < 0)
      throw new Error('No se pudo completar la selección. Actualice e intente nuevamente.');
    if (expected !== undefined && expected !== result.total)
      throw new Error('El catálogo cambió durante la selección. Actualice e intente nuevamente.');
    expected = result.total;
    for (const row of result.items) {
      const option = toOption(row);
      const key = String(option.id);
      if (options.has(key)) throw new Error('El catálogo cambió durante la selección. Actualice e intente nuevamente.');
      options.set(key, option);
    }
    if (page * result.pageSize >= result.total) break;
    if (result.items.length === 0) throw new Error('No se pudo completar la selección. Actualice e intente nuevamente.');
  }
  if (options.size !== expected)
    throw new Error('El catálogo cambió durante la selección. Actualice e intente nuevamente.');
  return [...options.values()];
}
