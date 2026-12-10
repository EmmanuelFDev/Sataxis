// @vitest-environment jsdom
import { act, cleanup, renderHook } from '@testing-library/react';
import type { PropsWithChildren } from 'react';
import { MemoryRouter, useLocation } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import {
  GovernedOperationToastProvider,
  useGovernedOperationToast,
} from './GovernedOperationToastProvider';
import { showOperationToast } from '@/shared/hooks/useToastNotification';

vi.mock('@/shared/hooks/useToastNotification', () => ({
  dismissNotification: vi.fn(),
  notifyError: vi.fn(),
  showOperationToast: vi.fn(),
}));
vi.mock('@/features/auth/AuthContext', () => ({ useAuth: () => ({ currentSysUser: null }) }));
vi.mock('./ExecutionQueueRealtimeProvider', () => {
  const subscribe = () => () => undefined;
  return {
    useExecutionQueueRealtime: () => subscribe,
    useGovernedOperationsRealtimeConnected: () => true,
  };
});

afterEach(() => {
  cleanup();
  vi.clearAllMocks();
});

function Wrapper({ children }: PropsWithChildren) {
  return <MemoryRouter><GovernedOperationToastProvider>{children}</GovernedOperationToastProvider></MemoryRouter>;
}

it('cierra el seguimiento de un alta fallida por API y abre su ficha', async () => {
  const taskId = '11111111-1111-4111-8111-111111111111';
  const receipt = {
    id: '22222222-2222-4222-8222-222222222222',
    governedTask: { id: taskId, executor: 'Api', applicationStatus: 'Failed', snapshot: { status: 'Failed' } },
  };
  const { result } = renderHook(() => ({ toast: useGovernedOperationToast(), location: useLocation() }), { wrapper: Wrapper });

  await result.current.toast.runTrackedOperation(Promise.resolve(receipt), {
    kind: 'businessProcess',
    action: 'create',
    itemLabel: 'Proceso ficticio',
  });

  expect(showOperationToast).toHaveBeenCalledTimes(2);
  const [loading, outcome] = vi.mocked(showOperationToast).mock.calls.map(([toast]) => toast);
  expect(loading.tone).toBe('loading');
  expect(outcome).toMatchObject({ id: loading.id, tone: 'error', subtitle: 'Proceso ficticio' });
  expect(Number.isFinite(outcome.duration)).toBe(true);
  act(() => outcome.action?.onClick());
  expect(result.current.location).toMatchObject({
    pathname: '/access-change-tasks',
    state: { tab: 'model', modelTaskId: taskId },
  });
});
