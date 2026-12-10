// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { createMemoryRouter, RouterProvider, Link } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import { UnsavedChangesNavigationProvider } from '@/shared/hooks/UnsavedChangesNavigationProvider';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import type { WorkerQueueItem } from '../../domain/workerOperation.types';
import { workerOperationsApi } from '../../api/workerOperationsApi';
import { ResolveExternalOutcomeDialog } from './ResolveExternalOutcomeDialog';

const item: WorkerQueueItem = {
  id: '11111111-1111-4111-8111-111111111111', rowVersion: 'AQ==', status: 'Failed',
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
      <ResolveExternalOutcomeDialog item={item} onClose={close} />
    </QueryClientProvider></UnsavedChangesNavigationProvider> }, { path: '/otra', element: <p>Destino</p> }]);
  render(<RouterProvider router={router} />);
  return { close, router };
}

afterEach(() => { cleanup(); vi.restoreAllMocks(); });

it('acepta un carácter sin permitir omitir el motivo, la evidencia ni la confirmación', async () => {
  const { close } = setup();
  const request = vi.spyOn(workerOperationsApi, 'resolveExternalOutcome').mockResolvedValue({ ...item });
  fireEvent.change(screen.getAllByRole('textbox')[0], { target: { value: 'R' } });
  fireEvent.click(screen.getByRole('button', { name: 'Consultar y resolver' }));
  expect(request).not.toHaveBeenCalled();
  fireEvent.change(screen.getAllByRole('textbox')[1], { target: { value: 'Proceso anterior finalizado' } });
  fireEvent.click(screen.getByRole('button', { name: 'Consultar y resolver' }));
  expect(request).not.toHaveBeenCalled();
  fireEvent.click(screen.getByRole('checkbox'));
  fireEvent.change(screen.getAllByRole('textbox')[0], { target: { value: ' \t ' } });
  fireEvent.click(screen.getByRole('button', { name: 'Consultar y resolver' }));
  expect(request).not.toHaveBeenCalled();
  fireEvent.change(screen.getAllByRole('textbox')[0], { target: { value: ' R ' } });
  fireEvent.click(screen.getByRole('button', { name: 'Consultar y resolver' }));
  await waitFor(() => expect(close).toHaveBeenCalledOnce());
  expect(request).toHaveBeenCalledExactlyOnceWith(item.id, { rowVersion: 'AQ==', reason: 'R', evidenceReference: 'Proceso anterior finalizado', remoteExecutionFinished: true });
});

it('valida dentro del formulario y permite cerrar sin cambios', async () => {
  const { close } = setup(); const request = vi.spyOn(workerOperationsApi, 'resolveExternalOutcome');
  fireEvent.click(screen.getByRole('button', { name: 'Consultar y resolver' }));
  expect(await screen.findByText(/Indique el motivo/)).toBeTruthy(); expect(request).not.toHaveBeenCalled();
  fireEvent.click(screen.getByRole('button', { name: 'Cancelar' })); expect(close).toHaveBeenCalledOnce();
});

it('conserva el motivo al rechazar descarte y protege navegación y recarga con los controles reales', async () => {
  const { close, router } = setup();
  fireEvent.change(screen.getAllByRole('textbox')[0], { target: { value: 'Continuar con incidencia abierta' } });
  fireEvent.click(screen.getByRole('button', { name: 'Cancelar' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  expect(close).not.toHaveBeenCalled(); expect((screen.getAllByRole('textbox')[0] as HTMLTextAreaElement).value).toContain('Continuar');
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
  const request = vi.spyOn(workerOperationsApi, 'resolveExternalOutcome').mockRejectedValueOnce(new Error('La versión cambió'))
    .mockResolvedValueOnce({ ...item, status: 'Failed' });
  fireEvent.change(screen.getAllByRole('textbox')[0], { target: { value: 'Continuar con incidencia abierta' } });
  fireEvent.change(screen.getAllByRole('textbox')[1], { target: { value: 'Proceso anterior finalizado' } });
  fireEvent.click(screen.getByRole('checkbox'));
  fireEvent.click(screen.getByRole('button', { name: 'Consultar y resolver' }));
  expect(await screen.findByText('La versión cambió')).toBeTruthy(); expect(close).not.toHaveBeenCalled();
  expect((screen.getAllByRole('textbox')[0] as HTMLTextAreaElement).value).toContain('Continuar');
  await act(async () => fireEvent.click(screen.getByRole('button', { name: 'Consultar y resolver' })));
  await waitFor(() => expect(close).toHaveBeenCalledOnce());
  expect(request).toHaveBeenLastCalledWith(item.id, { rowVersion: 'AQ==', reason: 'Continuar con incidencia abierta', evidenceReference: 'Proceso anterior finalizado', remoteExecutionFinished: true });
  expect(screen.queryByText('Cambios sin guardar')).toBeNull();
});
