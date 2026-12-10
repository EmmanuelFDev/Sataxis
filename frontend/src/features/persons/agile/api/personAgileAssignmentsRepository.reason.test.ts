import { afterEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import { retryPersonAgileAssignmentRemoval } from './personAgileAssignmentsRepository';

afterEach(() => vi.restoreAllMocks());

it('envía el Motivo humano propio del reintento al Worker', async () => {
  const raw = vi.spyOn(api, 'raw').mockResolvedValue(undefined);
  const taskId = '11111111-1111-4111-8111-111111111111';

  await retryPersonAgileAssignmentRemoval({ taskId, operationReason: 'Se recuperó la conexión de prueba.' });

  expect(raw).toHaveBeenCalledWith(`/api/executionqueue/${taskId}/retry`, {
    method: 'POST', body: JSON.stringify({ operationReason: 'Se recuperó la conexión de prueba.' }),
  });
});
