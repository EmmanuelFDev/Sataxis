// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { createMemoryRouter, RouterProvider, Link } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import { UnsavedChangesNavigationProvider } from '@/shared/hooks/UnsavedChangesNavigationProvider';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import type { WorkerQueueItem } from '../../domain/workerOperation.types';
import { workerOperationsApi } from '../../api/workerOperationsApi';
import { RecoverOperabilityDialog } from './RecoverOperabilityDialog';

vi.mock('@/features/auth/AuthContext', () => ({
  useResourcePermission: (key: string) => key === 'Worker.CloseAdministrative',
}));

const item: WorkerQueueItem = {
  id: '11111111-1111-4111-8111-111111111111', rowVersion: 'AQ==', administrativeClosureScopeVersion: 'SCOPE-ORIGINAL', status: 'Failed',
  queueName: 'iam-access', jobType: 'AccessModelReconciliation', operationType: 'Deactivate',
  operationVersion: 1, priority: 'Normal', priorityWeight: 0, payloadJson: '{}', requestSource: '',
  entityType: 'OrganizationUnit', entitySequence: 1, correlationId: '', availableAt: '2026-10-31T12:00:00Z',
  lockedByWorkerName: '', attempts: 1, maxAttempts: 3, progressPercent: 15, progressCurrent: 1, progressTotal: 2,
  progressMessage: '', waitingForResource: '', waitingReasonCode: '', pauseRequested: false, pauseReason: '',
  cancelRequested: false, cancelReason: '', resultJson: '{}', errorMessage: 'Fallo externo',
};

function setup() {
  const close = vi.fn(); const client = new QueryClient({ defaultOptions: { mutations: { retry: false }, queries: { retry: false } } });
  const router = createMemoryRouter([{ path: '/', element: <UnsavedChangesNavigationProvider>
    <QueryClientProvider client={client}><SataxisDialogHost /><Link to="/otra">Otra vista</Link>
      <RecoverOperabilityDialog item={item} onClose={close} />
    </QueryClientProvider></UnsavedChangesNavigationProvider> }, { path: '/otra', element: <p>Destino</p> }]);
  render(<RouterProvider router={router} />);
  return { close, router };
}

afterEach(() => { cleanup(); vi.restoreAllMocks(); });

it('deja el cierre desactivado por defecto y protege también un cambio sólo de ese tilde', async () => {
  const { close } = setup();
  const option = screen.getByRole('checkbox', { name: 'Cerrar también el seguimiento de los fallos actuales' });
  expect(option.getAttribute('aria-checked')).toBe('false');
  fireEvent.click(option);
  fireEvent.click(screen.getByRole('button', { name: 'Cancelar' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  expect(close).not.toHaveBeenCalled(); expect(option.getAttribute('aria-checked')).toBe('true');
  fireEvent.click(option);
  fireEvent.click(screen.getByRole('button', { name: 'Cancelar' }));
  expect(close).toHaveBeenCalledOnce();
});

it('envía una sola petición para permitir cambios y cerrar el alcance reconocido', async () => {
  const { close } = setup();
  const request = vi.spyOn(workerOperationsApi, 'recoverOperability').mockResolvedValue({ ...item });
  const separateClosure = vi.spyOn(workerOperationsApi, 'closeAdministrative');
  fireEvent.change(screen.getByRole('textbox'), { target: { value: 'Continuar y cerrar el seguimiento' } });
  fireEvent.click(screen.getByRole('checkbox', { name: 'Cerrar también el seguimiento de los fallos actuales' }));
  fireEvent.click(screen.getByRole('checkbox', { name: /^Entiendo que/ }));
  fireEvent.click(screen.getByRole('button', { name: 'Permitir nuevos cambios' }));
  await waitFor(() => expect(close).toHaveBeenCalledOnce());
  expect(request).toHaveBeenCalledExactlyOnceWith(item.id, { rowVersion: 'AQ==', reason: 'Continuar y cerrar el seguimiento',
    acknowledgeOpenIncidents: true, closeFollowUp: true, scopeVersion: 'SCOPE-ORIGINAL' });
  expect(separateClosure).not.toHaveBeenCalled();
});

it('valida dentro del formulario y permite cerrar sin cambios', async () => {
  const { close } = setup(); const request = vi.spyOn(workerOperationsApi, 'recoverOperability');
  fireEvent.click(screen.getByRole('button', { name: 'Permitir nuevos cambios' }));
  expect(await screen.findByText(/Indique un motivo/)).toBeTruthy(); expect(request).not.toHaveBeenCalled();
  fireEvent.click(screen.getByRole('button', { name: 'Cancelar' })); expect(close).toHaveBeenCalledOnce();
});

it('acepta un carácter y conserva obligatorios el motivo no vacío y el reconocimiento', async () => {
  const { close } = setup();
  const request = vi.spyOn(workerOperationsApi, 'recoverOperability').mockResolvedValue({ ...item });
  fireEvent.change(screen.getByRole('textbox'), { target: { value: 'R' } });
  fireEvent.click(screen.getByRole('button', { name: 'Permitir nuevos cambios' }));
  expect(request).not.toHaveBeenCalled();
  fireEvent.click(screen.getByRole('checkbox', { name: /^Entiendo que/ }));
  fireEvent.change(screen.getByRole('textbox'), { target: { value: ' \t ' } });
  fireEvent.click(screen.getByRole('button', { name: 'Permitir nuevos cambios' }));
  expect(request).not.toHaveBeenCalled();
  fireEvent.change(screen.getByRole('textbox'), { target: { value: ' R ' } });
  fireEvent.click(screen.getByRole('button', { name: 'Permitir nuevos cambios' }));
  await waitFor(() => expect(close).toHaveBeenCalledOnce());
  expect(request).toHaveBeenCalledExactlyOnceWith(item.id, { rowVersion: 'AQ==', reason: 'R', acknowledgeOpenIncidents: true });
});

it('conserva el motivo al rechazar descarte y protege navegación y recarga con los controles reales', async () => {
  const { close, router } = setup();
  fireEvent.change(screen.getByRole('textbox'), { target: { value: 'Continuar con incidencia abierta' } });
  fireEvent.click(screen.getByRole('button', { name: 'Cancelar' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  expect(close).not.toHaveBeenCalled(); expect((screen.getByRole('textbox') as HTMLTextAreaElement).value).toContain('Continuar');
  await waitFor(() => expect(screen.queryByText('Cambios sin guardar')).toBeNull());
  await act(async () => { void router.navigate('/otra'); });
  fireEvent.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  await waitFor(() => expect(router.state.location.pathname).toBe('/'));
  const unload = new Event('beforeunload', { cancelable: true }); window.dispatchEvent(unload); expect(unload.defaultPrevented).toBe(true);
  fireEvent.click(screen.getByRole('button', { name: 'Cancelar' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Descartar' }));
  await waitFor(() => expect(close).toHaveBeenCalledOnce());
});

it('conserva el borrador ante error y sólo lo cierra después de la respuesta autoritativa', async () => {
  const { close } = setup();
  const request = vi.spyOn(workerOperationsApi, 'recoverOperability').mockRejectedValueOnce(new Error('La versión cambió'))
    .mockResolvedValueOnce({ ...item, status: 'Failed' });
  fireEvent.change(screen.getByRole('textbox'), { target: { value: 'Continuar con incidencia abierta' } });
  fireEvent.click(screen.getByRole('checkbox', { name: /^Entiendo que/ }));
  fireEvent.click(screen.getByRole('button', { name: 'Permitir nuevos cambios' }));
  expect(await screen.findByText('La versión cambió')).toBeTruthy(); expect(close).not.toHaveBeenCalled();
  expect((screen.getByRole('textbox') as HTMLTextAreaElement).value).toContain('Continuar');
  await act(async () => fireEvent.click(screen.getByRole('button', { name: 'Permitir nuevos cambios' })));
  await waitFor(() => expect(close).toHaveBeenCalledOnce());
  expect(request).toHaveBeenLastCalledWith(item.id, { rowVersion: 'AQ==', reason: 'Continuar con incidencia abierta', acknowledgeOpenIncidents: true });
  expect(screen.queryByText('Cambios sin guardar')).toBeNull();
});
