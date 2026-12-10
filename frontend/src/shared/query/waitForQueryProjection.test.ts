import { QueryClient } from '@tanstack/react-query';
import { describe, expect, it } from 'vitest';
import { waitForQueryProjection } from './waitForQueryProjection';

describe('waitForQueryProjection', () => {
  it('resuelve cuando una actualización de caché refleja la proyección esperada', async () => {
    const queryClient = new QueryClient();
    const queryKey = ['person', '1', 'assignments'];
    queryClient.setQueryData(queryKey, [{ id: 'existing' }]);

    const projection = waitForQueryProjection<Array<{ id: string }>>({
      queryClient,
      queryKey,
      predicate: rows => rows?.some(row => row.id === 'created') === true,
      timeoutMs: 100,
    });

    queryClient.setQueryData(queryKey, [{ id: 'existing' }, { id: 'created' }]);

    await expect(projection).resolves.toBe(true);
  });

  it('resuelve false si la proyección no llega antes del límite', async () => {
    const queryClient = new QueryClient();
    const queryKey = ['person', '1', 'assignments'];
    queryClient.setQueryData(queryKey, []);

    await expect(waitForQueryProjection<Array<{ id: string }>>({
      queryClient,
      queryKey,
      predicate: rows => Boolean(rows?.length),
      timeoutMs: 5,
    })).resolves.toBe(false);
  });
});
