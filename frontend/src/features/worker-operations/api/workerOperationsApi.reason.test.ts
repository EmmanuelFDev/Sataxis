import { afterEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import { workerOperationsApi } from './workerOperationsApi';

afterEach(() => vi.restoreAllMocks());

it('el reintento individual transporta Motivo vacío sin generar texto técnico', async () => {
  const post = vi.spyOn(api, 'post').mockResolvedValue({});
  await workerOperationsApi.executeItemAction('trabajo', 'retry', '');
  expect(post).toHaveBeenCalledWith('/api/executionqueue/trabajo/retry', { operationReason: '' });
});

it('el control global conserva el Motivo que ingresó la persona', async () => {
  const post = vi.spyOn(api, 'post').mockResolvedValue({});
  await workerOperationsApi.executeControlAction('pause', 'Falla de red');
  expect(post).toHaveBeenCalledWith('/api/executionqueue/control/pause', { comment: 'Falla de red' });
  await workerOperationsApi.executeControlAction('resume', '');
  expect(post).toHaveBeenCalledWith('/api/executionqueue/control/resume', { comment: '' });
});

it('la consulta de trabajos transporta el período completo', async () => {
  const raw = vi.spyOn(api, 'raw').mockResolvedValue({ items: [], total: 0, page: 1, pageSize: 20 });

  await workerOperationsApi.listQueue({
    from: '2026-12-01T03:00:00.000Z',
    to: '2026-12-02T02:59:59.999Z',
  });

  const url = String(raw.mock.calls[0][0]);
  expect(url).toContain('from=2026-12-01T03%3A00%3A00.000Z');
  expect(url).toContain('to=2026-12-02T02%3A59%3A59.999Z');
});
