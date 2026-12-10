// @vitest-environment jsdom
import { act, cleanup, renderHook, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider, useQuery } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { afterEach, expect, it, vi } from 'vitest';
import { governedOperationSummarySchema } from '@/shared/governed-operations/governedOperationSchema';
import { useAgileStatusMutation } from './useAgileStatusMutation';

vi.mock('@/features/access-approval-policy/hooks/useActionExecutionPolicy', () => ({
  useActionExecutionPolicy: () => ({ isReady: true, operationReasonMode: 'Hidden' }),
}));
vi.mock('../dialogs/requestAgileActionReason', () => ({ requestAgileActionReason: async () => '' }));
vi.mock('@/shared/hooks/useToastNotification', () => ({
  useToastNotification: () => ({ notifyPromise: async <T,>(promise: Promise<T>) => promise }),
}));
vi.mock('@/shared/governed-operations/GovernedOperationToastProvider', () => ({
  useGovernedOperationToast: () => ({
    runTrackedOperation: async <T,>(promise: Promise<T>) => promise,
  }),
}));

afterEach(cleanup);

it.each(['AgileTribe', 'AgileSquad', 'AgileChapter', 'AgileGuild', 'AgileRole', 'AgileStructureRoleConfiguration'])(
  '%s confirma su estado gobernado aunque SignalR no entregue eventos', async entityType => {
    const id = '11111111-1111-4111-8111-111111111111';
    const operation = governedOperationSummarySchema.parse({
      taskId: '22222222-2222-4222-8222-222222222222', entityId: id, entityType,
      operationType: 'Deactivate', jobType: 'AgileModelApplication', status: 'Queued',
      presentationState: 'Queued', summary: '', requestedAt: '2026-11-18T20:00:00Z',
      availableAt: '2026-11-18T20:00:00Z', isPending: true, isTerminal: false,
      applied: false, effectiveState: 'Pending',
      childSummary: { total: 0, active: 0, failed: 0, completed: 0, cancelled: 0 },
    });
    let current = { id, status: 'Activo' as const, governedOperations: [] as typeof operation[] };
    const read = vi.fn(async () => [current]);
    const queryKey = ['prueba-estado-agile', entityType];
    const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: Infinity } } });
    const changeStatus = vi.fn(async () => {
      current = { ...current, governedOperations: [operation] };
      return current;
    });
    const { result, unmount } = renderHook(() => ({
      rows: useQuery({ queryKey, queryFn: read }),
      mutation: useAgileStatusMutation({ entityType, label: () => 'Entidad de prueba',
        changeStatus, queryKeys: [queryKey] }),
    }), { wrapper: ({ children }: { children: ReactNode }) =>
      <QueryClientProvider client={client}>{children}</QueryClientProvider> });
    await waitFor(() => expect(result.current.rows.isSuccess).toBe(true));
    await act(async () => { expect(await result.current.mutation.handleToggle(current)).toBe(true); });
    await waitFor(() => expect(result.current.rows.data?.[0].governedOperations).toEqual([operation]));
    expect(changeStatus).toHaveBeenCalledOnce();
    unmount();
    client.clear();
  },
);
