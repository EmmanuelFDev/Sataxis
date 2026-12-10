// @vitest-environment jsdom
import type { PropsWithChildren } from 'react';
import { act, cleanup, renderHook } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { afterEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { emptyAccessGovernancePolicyDraft } from '../domain/accessGovernancePolicyModel';
import { useAccessGovernancePolicyDelete } from './useAccessGovernancePolicyDelete';
import { useAccessGovernancePolicyStatusMutation } from './useAccessGovernancePolicyStatusMutation';

vi.mock('@/shared/hooks/useToastNotification', () => ({
  useToastNotification: () => ({ notifyPromise: async (promise: Promise<unknown>) => {
    try { return await promise; } catch { return false; }
  } }),
}));
vi.mock('@/shared/governed-operations/GovernedOperationToastProvider', () => ({
  useGovernedOperationToast: () => ({
    runTrackedOperation: async <T,>(promise: Promise<T>) => {
      try { return await promise; } catch { return false; }
    },
  }),
}));

afterEach(() => { cleanup(); vi.restoreAllMocks(); });

it.each(['eliminar', 'desactivar'] as const)('refresca políticas, tareas y notificaciones aunque falle la respuesta de %s', async operation => {
  vi.spyOn(api, 'raw').mockRejectedValue(new Error('La petición falló después del commit'));
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: Infinity } } });
  const keys = [DOMAIN_QUERIES.accessGovernancePolicies.keys.domain,
    DOMAIN_QUERIES.accessRemediationTasks.keys.domain, DOMAIN_QUERIES.notifications.keys.domain];
  for (const key of keys) client.setQueryData(key, ['Dato anterior']);
  const wrapper = ({ children }: PropsWithChildren) => <QueryClientProvider client={client}>{children}</QueryClientProvider>;
  const { result } = renderHook(() => ({ remove: useAccessGovernancePolicyDelete(), status: useAccessGovernancePolicyStatusMutation() }), { wrapper });
  const row = { ...emptyAccessGovernancePolicyDraft, id: '11111111-1111-4111-8111-111111111111', status: 'Active' as const };
  await act(async () => {
    const saved = operation === 'eliminar' ? await result.current.remove.removePolicy(row, 'Retirar regla')
      : await result.current.status.changeStatus(row, false, 'Revisar regla');
    expect(saved).toBe(false);
  });
  for (const key of keys) expect(client.getQueryState(key)?.isInvalidated).toBe(true);
  client.clear();
});
