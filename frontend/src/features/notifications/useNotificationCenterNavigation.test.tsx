// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { createMemoryRouter, RouterProvider, useLocation } from 'react-router-dom';
import { useState } from 'react';
import { afterEach, expect, it } from 'vitest';
import { useNotificationCenterNavigation } from './useNotificationCenterNavigation';

const first = '01234567-89ab-4cde-8fab-0123456789ab';
const second = '11234567-89ab-4cde-8fab-0123456789ab';
afterEach(cleanup);
function setup(initial = '/notifications') {
  function View() {
    const navigation = useNotificationCenterNavigation('actor', 'login');
    const [retainedClose] = useState(() => navigation.back);
    const location = useLocation();
    return <><output aria-label="Detalle">{navigation.detailId ?? 'Cerrado'}</output>
      <output aria-label="Ruta">{location.pathname}{location.search}</output>
      <button onClick={() => navigation.show(first, 'historyModal')}>Primero</button>
      <button onClick={() => navigation.show(second, 'historyModal')}>Segundo</button>
      <button onClick={navigation.back}>Cerrar</button><button onClick={retainedClose}>Cierre conservado</button></>;
  }
  const router = createMemoryRouter([{ path: '*', element: <View /> }], { initialEntries: [initial] });
  render(<RouterProvider router={router} />);
  return router;
}
it('abre un enlace directo y lo cierra sin salir del historial', async () => {
  const router = setup(`/notifications?notice=${first}`);
  expect(screen.getByLabelText('Detalle').textContent).toBe(first);
  fireEvent.click(screen.getByText('Cerrar'));
  await waitFor(() => expect(router.state.location.search).toBe(''));
  expect(screen.getByLabelText('Detalle').textContent).toBe('Cerrado');
  expect(router.state.location.pathname).toBe('/notifications');
});
it('conserva Atrás y Adelante, y sustituye el detalle sin acumular pantallas', async () => {
  const router = setup();
  fireEvent.click(screen.getByText('Primero'));
  await waitFor(() => expect(screen.getByLabelText('Detalle').textContent).toBe(first));
  fireEvent.click(screen.getByText('Segundo'));
  await waitFor(() => expect(screen.getByLabelText('Detalle').textContent).toBe(second));
  await act(() => router.navigate(-1));
  await waitFor(() => expect(screen.getByLabelText('Detalle').textContent).toBe('Cerrado'));
  await act(() => router.navigate(1));
  expect(screen.getByLabelText('Detalle').textContent).toBe(second);
  fireEvent.click(screen.getByText('Cerrar'));
  await waitFor(() => expect(screen.getByLabelText('Detalle').textContent).toBe('Cerrado'));
});
it('ignora identificadores inválidos y parámetros de otras pantallas', () => {
  setup('/person?notice=01234567-89ab-4cde-8fab-0123456789ab');
  expect(screen.getByLabelText('Detalle').textContent).toBe('Cerrado');
});

it('un contenedor que conserva el cierre inicial puede cerrar una ficha abierta después', async () => {
  const router = setup();
  fireEvent.click(screen.getByText('Primero'));
  await waitFor(() => expect(screen.getByLabelText('Detalle').textContent).toBe(first));
  fireEvent.click(screen.getByText('Cierre conservado'));
  await waitFor(() => expect(router.state.location.search).toBe(''));
  expect(screen.getByLabelText('Detalle').textContent).toBe('Cerrado');
});
