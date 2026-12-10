// @vitest-environment jsdom
import { cleanup, render, waitFor } from '@testing-library/react';
import { createMemoryRouter, RouterProvider } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import { PrivateRoute } from './PrivateRoute';
import { LoginPage } from '@/features/login/pages/LoginPage';
import { loginReturnPath } from './loginReturnPath';

const auth = vi.hoisted(() => ({ currentSysUser: null as { id: string } | null, loading: false, sessionExpired: false }));
vi.mock('./AuthContext', () => ({ useAuth: () => auth }));
afterEach(() => { cleanup(); auth.currentSysUser = null; });

it('conserva la ruta y los parámetros del correo al pedir inicio de sesión', async () => {
  const path = '/notifications/open?sourceType=Model&sourceId=01234567-89ab-4cde-8fab-0123456789ab#evento';
  const router = createMemoryRouter([{ path: '/notifications/open', element: <PrivateRoute><p>Recurso</p></PrivateRoute> },
    { path: '/login', element: <p>Ingreso</p> }], { initialEntries: [path] });
  render(<RouterProvider router={router} />);
  await waitFor(() => expect(router.state.location.pathname).toBe('/login'));
  expect(router.state.location.state).toEqual({ returnTo: path });
});

it('regresa desde el login al enlace completo después de autenticar', async () => {
  auth.currentSysUser = { id: 'usuario' };
  const path = '/notifications/open?occurrenceId=01234567-89ab-4cde-8fab-0123456789ab';
  const router = createMemoryRouter([{ path: '/login', element: <LoginPage /> }, { path: '*', element: <p>Recurso</p> }],
    { initialEntries: [{ pathname: '/login', state: { returnTo: path } }] });
  render(<RouterProvider router={router} />);
  await waitFor(() => expect(router.state.location.pathname + router.state.location.search).toBe(path));
});

it.each(['https://evil.test', '//evil.test', '/\\evil.test', '/login', 'javascript:alert(1)'])('rechaza destinos externos o circulares: %s', path => {
  expect(loginReturnPath({ returnTo: path })).toBe('/');
});
