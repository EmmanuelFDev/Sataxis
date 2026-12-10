// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import { NotificationCenterProvider, useNotificationCenter } from './NotificationCenterProvider';
import { notificationsApi } from './notificationsApi';
import type { UserNotification } from './notificationTypes';

vi.mock('@/features/auth/AuthContext', () => ({ useAuth: () => ({ currentSysUser: { id: 'operador' }, loginEventId: null }) }));
afterEach(() => { cleanup(); vi.restoreAllMocks(); vi.unstubAllGlobals(); });

it('al abrir la bandeja actualiza el contador aunque el resumen anterior siga fresco', async () => {
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
  vi.stubGlobal('matchMedia', (media: string) => ({ matches: false, media, addEventListener() {}, removeEventListener() {} }));
  vi.stubGlobal('BroadcastChannel', undefined);
  const summaryData = { totalCount: 0, inboxCount: 0, archivedCount: 0, unreadCount: 0, actionRequiredCount: 0,
    recent: [], serverTime: '2026-11-22T01:00:00Z' };
  const summary = vi.spyOn(notificationsApi, 'summary').mockResolvedValueOnce(summaryData)
    .mockResolvedValue({ ...summaryData, unreadCount: 1, totalCount: 1, inboxCount: 1 });
  const notice: UserNotification = {
    id: 'new-notice', kind: 'ProcessResult', title: 'Nuevo aviso', summary: 'Resultado registrado', severity: 'Success',
    occurredAt: summaryData.serverTime, receivedAt: summaryData.serverTime, isRead: false, readAt: null, isArchived: false,
    reference: '', sourceType: 'Catalog', sourceId: 'operation', resourceType: 'Person', resourceId: 'person',
    rowVersion: 'AQ==', resourceDeleted: false, canApprove: false, canReject: false, requiresAction: false,
    approvalWorkflowId: null, approvalLevel: null,
  };
  vi.spyOn(notificationsApi, 'list').mockResolvedValue({ items: [notice], total: 1, page: 1, pageSize: 25, nextCursor: null });
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: Infinity } } });
  function Controls() {
    const center = useNotificationCenter();
    return <><output aria-label="No leídos">{center.unread}</output><button onClick={center.open}>Abrir bandeja</button></>;
  }
  const view = render(<MemoryRouter><QueryClientProvider client={client}>
    <NotificationCenterProvider><Controls /></NotificationCenterProvider>
  </QueryClientProvider></MemoryRouter>);
  try {
    await waitFor(() => expect(summary).toHaveBeenCalledTimes(1));
    expect(screen.getByLabelText('No leídos').textContent).toBe('0');
    fireEvent.click(screen.getByRole('button', { name: 'Abrir bandeja' }));
    expect(await screen.findByRole('heading', { name: 'Nuevo aviso' })).toBeTruthy();
    await waitFor(() => expect(screen.getByLabelText('No leídos').textContent).toBe('1'));
    expect(summary).toHaveBeenCalledTimes(2);
  } finally { view.unmount(); client.clear(); }
});
