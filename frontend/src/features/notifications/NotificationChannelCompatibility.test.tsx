// @vitest-environment jsdom
import { act, cleanup, render, renderHook, screen, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider, useQuery } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import type { ReactNode } from 'react';
import { afterEach, expect, it, vi } from 'vitest';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { NotificationCenterProvider } from './NotificationCenterProvider';
import { useRefreshNotifications, useRefreshNotificationSummary } from './useNotifications';

vi.mock('@/features/auth/AuthContext', () => ({ useAuth: () => ({ currentSysUser: null, loginEventId: null }) }));
vi.mock('./NotificationCenterDrawer', () => ({ NotificationCenterDrawer: () => null }));
afterEach(() => { cleanup(); vi.unstubAllGlobals(); });

it('el centro de notificaciones permite montar la pantalla sin BroadcastChannel', () => {
  vi.stubGlobal('BroadcastChannel', undefined);
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const view = render(<MemoryRouter><QueryClientProvider client={client}>
    <NotificationCenterProvider><span>Pantalla disponible</span></NotificationCenterProvider>
  </QueryClientProvider></MemoryRouter>);
  expect(screen.getByText('Pantalla disponible')).toBeTruthy();
  view.unmount(); client.clear();
});

it.each(['notificaciones', 'resumen'] as const)('el refresco local de %s funciona sin BroadcastChannel', async kind => {
  vi.stubGlobal('BroadcastChannel', undefined);
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  let reads = 0;
  const wrapper = ({ children }: { children: ReactNode }) => <QueryClientProvider client={client}>{children}</QueryClientProvider>;
  const view = renderHook(() => {
    const query = useQuery({ queryKey: [...DOMAIN_QUERIES.notifications.keys.summary, 'prueba'], queryFn: async () => ++reads });
    const refreshAll = useRefreshNotifications();
    const refreshSummary = useRefreshNotificationSummary();
    return { data: query.data, refresh: kind === 'notificaciones' ? refreshAll : refreshSummary };
  }, { wrapper });
  try {
    await waitFor(() => expect(view.result.current.data).toBe(1));
    act(() => { expect(() => view.result.current.refresh()).not.toThrow(); });
    await waitFor(() => expect(view.result.current.data).toBe(2));
  } finally { view.unmount(); client.clear(); }
});
