// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { createMemoryRouter, RouterProvider } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import { UnsavedChangesNavigationProvider } from '@/shared/hooks/UnsavedChangesNavigationProvider';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { api } from '@/services/api';
import { NotificationCenterProvider, useNotificationCenter } from './NotificationCenterProvider';
import { NotificationsPage } from './NotificationsPage';
import { notificationsApi } from './notificationsApi';
import type { NotificationDetail } from './notificationTypes';

vi.mock('@/features/auth/AuthContext', () => ({ useAuth: () => ({ currentSysUser: { id: 'operador' }, loginEventId: 'login' }) }));
afterEach(() => { cleanup(); vi.restoreAllMocks(); vi.unstubAllGlobals(); });

it.each([false, true])('cierra el contenedor real y protege su comentario: modificado=%s', async dirty => {
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
  vi.stubGlobal('matchMedia', (media: string) => ({ matches: false, media, addEventListener() {}, removeEventListener() {} }));
  vi.stubGlobal('BroadcastChannel', undefined);
  const id = '01234567-89ab-4cde-8fab-0123456789ab';
  const detail: NotificationDetail = { notification: {
    id, kind: 'ApprovalPending', title: 'Caso de cierre', summary: 'Propuesta conservada', severity: 'Attention',
    occurredAt: '2026-11-24T12:00:00Z', receivedAt: '2026-11-24T12:00:00Z', isRead: true, readAt: null, isArchived: false,
    reference: '', sourceType: 'Model', sourceId: id, resourceType: 'Person', resourceId: id, rowVersion: 'AQ==',
    resourceDeleted: false, canApprove: true, canReject: true, requiresAction: true, approvalWorkflowId: id, approvalLevel: 1,
    state: { code: 'Pending', label: 'Pendiente', severity: 'Attention', description: '', decidedAt: null, decidedBy: null },
  }, currentStatus: 'Pending', businessReference: '', approvalSteps: [], resources: [], canOpenOrigin: false,
    approvalFlow: { workflowId: id, operationLabel: 'Actualizar Identidad', policyName: 'Política', status: 'Pending',
      requiredApprovalCount: 1, approvalCount: 0, currentLevel: 1, canApprove: true, canReject: true } };
  vi.spyOn(api, 'raw').mockResolvedValue({ ianaId: 'America/Buenos_Aires', windowsId: 'Argentina Standard Time' });
  vi.spyOn(notificationsApi, 'summary').mockResolvedValue({ totalCount: 1, inboxCount: 1, archivedCount: 0,
    unreadCount: 0, actionRequiredCount: 1, recent: [], serverTime: detail.notification.occurredAt });
  vi.spyOn(notificationsApi, 'list').mockResolvedValue({ items: [detail.notification], total: 1, page: 1, pageSize: 10, nextCursor: null });
  vi.spyOn(notificationsApi, 'detail').mockResolvedValue(detail);
  const state = vi.spyOn(notificationsApi, 'state');
  function Controls() { const center = useNotificationCenter(); return <button onClick={() => center.openHistoryDetail(id)}>Abrir caso</button>; }
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  const router = createMemoryRouter([{ path: '*', element: <UnsavedChangesNavigationProvider><QueryClientProvider client={client}>
    <SataxisDialogHost /><NotificationCenterProvider><Controls /><NotificationsPage /></NotificationCenterProvider>
  </QueryClientProvider></UnsavedChangesNavigationProvider> }], { initialEntries: ['/notifications'] });
  render(<RouterProvider router={router} />);
  fireEvent.click(await screen.findByRole('button', { name: 'Abrir caso' }));
  const comment = await screen.findByRole<HTMLTextAreaElement>('textbox', { name: 'Comentario de la decisión' });
  if (dirty) fireEvent.change(comment, { target: { value: 'Comentario conservado' } });
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar detalle' }));
  if (dirty) {
    fireEvent.click(await screen.findByRole('button', { name: 'Seguir editando' }));
    await waitFor(() => expect(screen.queryByRole('button', { name: 'Seguir editando' })).toBeNull());
    expect(comment.value).toBe('Comentario conservado');
    expect(router.state.location.search).toBe('?notice=' + id);
    fireEvent.click(screen.getByRole('button', { name: 'Cerrar detalle' }));
    fireEvent.click(await screen.findByRole('button', { name: 'Descartar' }));
  }
  await waitFor(() => expect(router.state.location.search).toBe(''));
  await waitFor(() => expect(screen.queryByRole('textbox', { name: 'Comentario de la decisión' })).toBeNull());
  expect(state).not.toHaveBeenCalled();
});
