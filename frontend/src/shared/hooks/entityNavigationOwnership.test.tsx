// @vitest-environment jsdom
import { act, cleanup, render, renderHook } from '@testing-library/react';
import type { PropsWithChildren } from 'react';
import { createMemoryRouter, MemoryRouter, RouterProvider, useLocation, useNavigate } from 'react-router-dom';
import { afterEach, expect, it } from 'vitest';
import { useAgileEntityNavigation } from '@/features/agile-governance/shared/hooks/useAgileEntityNavigation';
import { useFunctionalAccessNavigation } from '@/features/functional-access/hooks/useFunctionalAccessNavigation';
import { useConnectorEntityNavigation } from '@/features/connectors/hooks/useConnectorEntityNavigation';
import { useBusinessApplicationNavigation } from '@/features/business-applications/hooks/useBusinessApplicationNavigation';
import { useCatalogEntityNavigation } from './useCatalogEntityNavigation';
import { useEntityNavigation } from './useEntityNavigation';

const coordinators = [
  { name: 'catálogo', key: 'costCenterId', useNavigation: () => useCatalogEntityNavigation('costCenterId') },
  { name: 'Agile', key: 'tribeId', useNavigation: () => useAgileEntityNavigation('tribeId') },
  { name: 'acceso técnico', key: 'technicalRoleId', useNavigation: () => useFunctionalAccessNavigation('technicalRoleId') },
  { name: 'Conectores', key: 'connectorId', useNavigation: () => useConnectorEntityNavigation('connectorId') },
  { name: 'Aplicaciones', key: 'applicationId', useNavigation: () => useBusinessApplicationNavigation() },
];
afterEach(cleanup);

it('la navegación compartida ignora una acción después de desmontar su productor', async () => {
  let lateAction = () => {};
  function Origin() {
    const navigate = useEntityNavigation();
    lateAction = () => navigate({ strategy: 'state', selection: [['mode', null], ['originId', null]] });
    return <p>Origen</p>;
  }
  const router = createMemoryRouter([
    { path: '/origin', element: <Origin /> },
    { path: '/destination', element: <p>Destino</p> },
  ], { initialEntries: [{ pathname: '/origin', state: { originId: 'origin-item', mode: 'view' } }] });
  render(<RouterProvider router={router} />);
  await act(async () => { await router.navigate('/destination', { state: { organizationUnitId: 'destination-unit', mode: 'view' } }); });
  await act(async () => { lateAction(); });
  expect(router.state.location.pathname).toBe('/destination');
  expect(router.state.location.state).toEqual({ organizationUnitId: 'destination-unit', mode: 'view' });
  router.dispose();
});

it.each(coordinators)('el coordinador de $name no normaliza ni borra la ficha de otra página', async ({ useNavigation, key }) => {
  function wrapper({ children }: PropsWithChildren) {
    return <MemoryRouter initialEntries={[{ pathname: '/origin', state: { [key]: 'origin-item', mode: 'view' } }]}>{children}</MemoryRouter>;
  }
  const hook = renderHook(() => ({
    navigation: useNavigation(),
    navigate: useNavigate(),
    location: useLocation(),
  }), { wrapper });
  const closeFromOrigin = hook.result.current.navigation.clearSelection;
  await act(async () => {
    hook.result.current.navigate('/destination', { state: { organizationUnitId: 'destination-unit', mode: 'view' } });
  });
  expect(hook.result.current.location.pathname).toBe('/destination');
  expect(hook.result.current.location.state).toEqual({ organizationUnitId: 'destination-unit', mode: 'view' });
  await act(async () => { await hook.result.current.navigation.clearSelection(); });
  expect(hook.result.current.location.state).toEqual({ organizationUnitId: 'destination-unit', mode: 'view' });
  await act(async () => { await closeFromOrigin(); });
  expect(hook.result.current.location.pathname).toBe('/destination');
  expect(hook.result.current.location.state).toEqual({ organizationUnitId: 'destination-unit', mode: 'view' });
});

it.each(coordinators)('un cierre tardío de $name no vuelve a su página después de desmontarse', async ({ useNavigation, key }) => {
  let closeFromOrigin: () => void | Promise<unknown> = () => {};
  function Origin() {
    closeFromOrigin = useNavigation().clearSelection;
    return <p>Origen</p>;
  }
  const router = createMemoryRouter([
    { path: '/origin', element: <Origin /> },
    { path: '/destination', element: <p>Destino</p> },
  ], { initialEntries: [{ pathname: '/origin', state: { [key]: 'origin-item', mode: 'view' } }] });
  render(<RouterProvider router={router} />);
  await act(async () => { await router.navigate('/destination', { state: { organizationUnitId: 'destination-unit', mode: 'view' } }); });
  await act(async () => { await closeFromOrigin(); });
  expect(router.state.location.pathname).toBe('/destination');
  expect(router.state.location.state).toEqual({ organizationUnitId: 'destination-unit', mode: 'view' });
  router.dispose();
});
