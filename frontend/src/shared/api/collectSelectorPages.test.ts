import { describe, expect, it, vi } from 'vitest';
import { collectSelectorPages } from './collectSelectorPages';

describe('selección completa por páginas', () => {
  it('supera mil opciones y respeta el tamaño real que admite el servidor', async () => {
    const fetchPage = vi.fn(async (page: number) => ({
      items: Array.from({ length: Math.min(50, 1207 - (page - 1) * 50) }, (_, i) => ({ id: String((page - 1) * 50 + i), label: 'Opción', detail: 'No conservar' })),
      page, pageSize: 50, total: 1207,
    }));
    const options = await collectSelectorPages(fetchPage, row => ({ id: row.id, name: row.label }));
    expect(options).toHaveLength(1207);
    expect(fetchPage).toHaveBeenLastCalledWith(25, 200, undefined);
    expect(options[0]).toEqual({ id: '0', name: 'Opción' });
  });

  it('rechaza duplicados aunque la cantidad total no cambie', async () => {
    await expect(collectSelectorPages(async page => ({ items: [{ id: 'repetido' }], page, pageSize: 1, total: 2 }), row => row))
      .rejects.toThrow('El catálogo cambió');
  });

  it('rechaza respuestas truncadas y páginas repetidas', async () => {
    await expect(collectSelectorPages(async page => ({ items: [], page, pageSize: 200, total: 300 }), row => row))
      .rejects.toThrow('No se pudo completar');
    await expect(collectSelectorPages(async () => ({ items: [{ id: 'primero' }], page: 1, pageSize: 1, total: 2 }), row => row))
      .rejects.toThrow('No se pudo completar');
  });

  it('detiene la lectura completa al cancelar y no pide otra página', async () => {
    const controller = new AbortController();
    const fetchPage = vi.fn(async (page: number, _pageSize: number, signal?: AbortSignal) => {
      expect(signal).toBe(controller.signal);
      controller.abort();
      return { items: [{ id: 'primero' }], page, pageSize: 1, total: 3 };
    });
    await expect(collectSelectorPages(fetchPage, row => row, controller.signal))
      .rejects.toMatchObject({ name: 'AbortError' });
    expect(fetchPage).toHaveBeenCalledTimes(1);
  });
});
