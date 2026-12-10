// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { createMemoryRouter, RouterProvider, Link } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import { UnsavedChangesNavigationProvider } from '@/shared/hooks/UnsavedChangesNavigationProvider';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import type { WorkerQueueItem } from '../../domain/workerOperation.types';
import { workerOperationsApi } from '../../api/workerOperationsApi';
import { CloseAdministrativeDialog } from './CloseAdministrativeDialog';

const item: WorkerQueueItem = {
  id: '11111111-1111-4111-8111-111111111111', rowVersion: 'AQ==', administrativeClosureScopeVersion: 'SCOPE1', status: 'Failed',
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
      <CloseAdministrativeDialog item={item} onClose={close} />
    </QueryClientProvider></UnsavedChangesNavigationProvider> }, { path: '/otra', element: <p>Destino</p> }]);
  render(<RouterProvider router={router} />);
  return { close, router };
}

afterEach(() => { cleanup(); vi.restoreAllMocks(); });

it('valida dentro del formulario y permite cerrar sin cambios', async () => {
  const { close } = setup(); const request = vi.spyOn(workerOperationsApi, 'closeAdministrative');
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar seguimiento' }));
  expect(await screen.findByText(/Indique un motivo/)).toBeTruthy(); expect(request).not.toHaveBeenCalled();
  fireEvent.click(screen.getByRole('button', { name: 'Cancelar' })); expect(close).toHaveBeenCalledOnce();
});

it('acepta un carácter y conserva obligatorios el motivo no vacío y el reconocimiento', async () => {
  const { close } = setup();
  const request = vi.spyOn(workerOperationsApi, 'closeAdministrative').mockResolvedValue({ ...item });
  fireEvent.change(screen.getByRole('textbox'), { target: { value: 'R' } });
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar seguimiento' }));
  expect(request).not.toHaveBeenCalled();
  fireEvent.click(screen.getByRole('checkbox'));
  fireEvent.change(screen.getByRole('textbox'), { target: { value: ' \t ' } });
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar seguimiento' }));
  expect(request).not.toHaveBeenCalled();
  fireEvent.change(screen.getByRole('textbox'), { target: { value: ' R ' } });
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar seguimiento' }));
  await waitFor(() => expect(close).toHaveBeenCalledOnce());
  expect(request).toHaveBeenCalledExactlyOnceWith(item.id, { rowVersion: 'AQ==', reason: 'R', scopeVersion: 'SCOPE1', acknowledgeUnchangedOutcome: true });
});

it('conserva el motivo al rechazar descarte y protege navegación y recarga con los controles reales', async () => {
  const { close, router } = setup();
  fireEvent.change(screen.getByRole('textbox'), { target: { value: 'Cerrar seguimiento revisado' } });
  fireEvent.click(screen.getByRole('button', { name: 'Cancelar' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  expect(close).not.toHaveBeenCalled(); expect((screen.getByRole('textbox') as HTMLTextAreaElement).value).toContain('Cerrar');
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
  const request = vi.spyOn(workerOperationsApi, 'closeAdministrative').mockRejectedValueOnce(new Error('La versión cambió'))
    .mockResolvedValueOnce({ ...item, status: 'Failed' });
  fireEvent.change(screen.getByRole('textbox'), { target: { value: 'Cerrar seguimiento revisado' } });
  fireEvent.click(screen.getByRole('checkbox'));
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar seguimiento' }));
  expect(await screen.findByText('La versión cambió')).toBeTruthy(); expect(close).not.toHaveBeenCalled();
  expect((screen.getByRole('textbox') as HTMLTextAreaElement).value).toContain('Cerrar');
  await act(async () => fireEvent.click(screen.getByRole('button', { name: 'Cerrar seguimiento' })));
  await waitFor(() => expect(close).toHaveBeenCalledOnce());
  expect(request).toHaveBeenLastCalledWith(item.id, { rowVersion: 'AQ==', reason: 'Cerrar seguimiento revisado', scopeVersion: 'SCOPE1', acknowledgeUnchangedOutcome: true });
  expect(screen.queryByText('Cambios sin guardar')).toBeNull();
});
