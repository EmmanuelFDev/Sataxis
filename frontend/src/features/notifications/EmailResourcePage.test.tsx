// @vitest-environment jsdom
import { cleanup, render, waitFor } from '@testing-library/react';
import { createMemoryRouter, RouterProvider } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import { EmailResourcePage, emailResourceNavigation } from './EmailResourcePage';
import { notificationsApi } from './notificationsApi';

const id = '01234567-89ab-4cde-8fab-0123456789ab';
const notice = '11111111-2222-4333-8444-555555555555';
afterEach(() => { cleanup(); vi.restoreAllMocks(); });

it('abre el evento personal del mismo hecho, sin ejecutar una acción ni marcarlo leído', async () => {
  vi.spyOn(notificationsApi, 'eventLink').mockResolvedValue({ notificationId: notice });
  const state = vi.spyOn(notificationsApi, 'state');
  const router = createMemoryRouter([{ path: '/notifications/open', element: <EmailResourcePage /> }, { path: '*', element: <p>Destino</p> }],
    { initialEntries: [`/notifications/open?occurrenceId=${id}&sourceType=Model&sourceId=${id}`] });
  render(<RouterProvider router={router} />);
  await waitFor(() => expect(router.state.location.search).toBe(`?notice=${notice}`));
  expect(notificationsApi.eventLink).toHaveBeenCalledWith(id, expect.any(AbortSignal)); expect(state).not.toHaveBeenCalled();
});

it('usa la tarea como respaldo cuando el usuario no tiene copia accesible del evento', async () => {
  vi.spyOn(notificationsApi, 'eventLink').mockResolvedValue({ notificationId: null });
  const router = createMemoryRouter([{ path: '/notifications/open', element: <EmailResourcePage /> }, { path: '*', element: <p>Destino</p> }],
    { initialEntries: [`/notifications/open?occurrenceId=${id}&sourceType=Access&sourceId=${id}`] });
  render(<RouterProvider router={router} />);
  await waitFor(() => expect(router.state.location.pathname).toBe('/access-change-tasks'));
  expect(router.state.location.state).toEqual({ tab: 'access', taskId: id, mode: 'view' });
});

it('limita los destinos a recursos admitidos e identificadores públicos', () => {
  expect(emailResourceNavigation(new URLSearchParams('sourceType=https://evil.test&sourceId=123'))).toBeNull();
  expect(emailResourceNavigation(new URLSearchParams(`resourceType=ReportRun&resourceId=${id}`)))
    .toEqual({ to: '/reportruns', state: { reportRunId: id, mode: 'view' } });
});
