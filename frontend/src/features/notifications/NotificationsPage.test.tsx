// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import { NotificationCenterProvider } from './NotificationCenterProvider';
import { NotificationsPage } from './NotificationsPage';
import { notificationsApi } from './notificationsApi';

vi.mock('@/features/auth/AuthContext', () => ({ useAuth: () => ({ currentSysUser: { id: 'operador' } }) }));

afterEach(() => { cleanup(); vi.restoreAllMocks(); vi.unstubAllGlobals(); });

it('combina el tipo Ingreso de motivo con Requiere acción en la consulta del historial', async () => {
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
  vi.stubGlobal('matchMedia', (media: string) => ({
    matches: false, media, addEventListener() {}, removeEventListener() {},
  }));
  vi.spyOn(notificationsApi, 'summary').mockResolvedValue({
    totalCount: 0, inboxCount: 0, archivedCount: 0, unreadCount: 0, actionRequiredCount: 0,
    recent: [], serverTime: '2026-11-11T12:00:00Z',
  });
  const list = vi.spyOn(notificationsApi, 'list').mockResolvedValue({
    items: [], total: 0, page: 1, pageSize: 20, nextCursor: null,
  });
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<MemoryRouter initialEntries={['/notifications']}><QueryClientProvider client={client}>
    <NotificationCenterProvider><NotificationsPage /></NotificationCenterProvider>
  </QueryClientProvider></MemoryRouter>);

  async function selectFilter(filter: string, option: string) {
    const trigger = screen.getByRole('button', { name: /^Filtros avanzados/ });
    fireEvent.pointerDown(trigger, { button: 0, ctrlKey: false, pointerType: 'mouse' });
    const submenu = await screen.findByRole('menuitem', { name: filter });
    fireEvent.keyDown(submenu, { key: 'ArrowRight' });
    fireEvent.click(await screen.findByRole('menuitemradio', { name: option }));
  }

  await selectFilter('Tipo', 'Ingreso de motivo');
  await selectFilter('Acción', 'Requiere acción');
  await waitFor(() => expect(list).toHaveBeenLastCalledWith(expect.objectContaining({
    kind: 'AccessReasonPending', requiresAction: true, archived: false, page: 1,
  }), false, expect.any(AbortSignal)));
});
