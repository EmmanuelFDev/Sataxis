// @vitest-environment jsdom
import { useState } from 'react';
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter, RouterProvider, Routes, Route, useLocation, useNavigate } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import { UnsavedChangesNavigationProvider } from '@/shared/hooks/UnsavedChangesNavigationProvider';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import type { ExecutionQueueTaskReferenceDto } from '../api/workerOperations.dto';
import { WorkerOperationalTaskLink } from './WorkerOperationalTaskLink';
import { WorkerOperationFlowTab } from './detail/WorkerOperationFlowTab';
import type { WorkerQueueItem } from '../domain/workerOperation.types';

vi.mock('./ExecutionQueueTracePanel', () => ({ ExecutionQueueTracePanel: () => null }));

const taskId = '11111111-1111-4111-8111-111111111111';
afterEach(cleanup);

function Destination() {
  const location = useLocation(); const navigate = useNavigate();
  return <><pre>{JSON.stringify(location.state)}</pre><button onClick={() => navigate(-1)}>Volver al trabajo</button></>;
}
function Origin({ reference }: { reference?: ExecutionQueueTaskReferenceDto | null }) {
  const [draft, setDraft] = useState('');
  useUnsavedChangesGuard(draft !== '', false, { registerBeforeClose: false, blockStateChanges: true });
  return <><h1>Trabajo de Worker</h1><input aria-label="Borrador" value={draft} onChange={event => setDraft(event.target.value)} />
    <WorkerOperationalTaskLink reference={reference} /></>;
}
function setup(reference?: ExecutionQueueTaskReferenceDto | null) {
  const router = createMemoryRouter([{ path: '*', element: <UnsavedChangesNavigationProvider><SataxisDialogHost /><Routes>
    <Route path="/worker-operations" element={<Origin reference={reference} />} />
    <Route path="/access-change-tasks" element={<Destination />} />
  </Routes></UnsavedChangesNavigationProvider> }], { initialEntries: ['/worker-operations'] });
  render(<RouterProvider router={router} />); return router;
}

it.each([
  ['ModelChange', false, 'Abrir tarea de cambio', 'model', 'modelTaskId'],
  ['AccessRemediation', false, 'Abrir tarea de acceso', 'access', 'taskId'],
  ['ModelChange', true, 'Abrir tarea de cambio de origen', 'model', 'modelTaskId'],
  ['AccessRemediation', true, 'Abrir tarea de acceso de origen', 'access', 'taskId'],
] as const)('abre la tarea %s y conserva Atrás/Adelante', async (kind, isOrigin, label, tab, idKey) => {
  const router = setup({ id: taskId, kind, isOrigin });
  await userEvent.click(screen.getByRole('link', { name: label }));
  await waitFor(() => expect(router.state.location.pathname).toBe('/access-change-tasks'));
  expect(router.state.location.state).toEqual({ tab, [idKey]: taskId, mode: 'view' });
  await userEvent.click(screen.getByRole('button', { name: 'Volver al trabajo' }));
  await screen.findByRole('heading', { name: 'Trabajo de Worker' });
  await router.navigate(1);
  await waitFor(() => expect(router.state.location.pathname).toBe('/access-change-tasks'));
  expect(router.state.location.state).toEqual({ tab, [idKey]: taskId, mode: 'view' });
});

it('protege el borrador al rechazar y aceptar la salida sin confirmar dos veces', async () => {
  const router = setup({ id: taskId, kind: 'ModelChange', isOrigin: false });
  fireEvent.change(screen.getByRole('textbox', { name: 'Borrador' }), { target: { value: 'Texto conservado' } });
  await userEvent.click(screen.getByRole('link', { name: 'Abrir tarea de cambio' }));
  expect(await screen.findByText('Cambios sin guardar')).toBeTruthy();
  expect(screen.getAllByRole('button', { name: 'Descartar' })).toHaveLength(1);
  await userEvent.click(screen.getByRole('button', { name: 'Seguir editando' }));
  expect(router.state.location.pathname).toBe('/worker-operations');
  expect((screen.getByRole('textbox', { name: 'Borrador' }) as HTMLInputElement).value).toBe('Texto conservado');
  await userEvent.click(screen.getByRole('link', { name: 'Abrir tarea de cambio' }));
  await userEvent.click(await screen.findByRole('button', { name: 'Descartar' }));
  await waitFor(() => expect(router.state.location.pathname).toBe('/access-change-tasks'));
  expect(screen.queryByText('Cambios sin guardar')).toBeNull();
});

it.each([null, undefined])('no inventa navegación sin referencia', reference => {
  setup(reference); expect(screen.queryByRole('link')).toBeNull();
});

it.each([0, 1, 2])('abre la referencia correcta en el vínculo de dependencia %s', async index => {
  const refs = [1, 2, 3].map(value => ({ id: `22222222-2222-4222-8222-${String(value).padStart(12, '0')}`,
    kind: 'ModelChange' as const, isOrigin: false }));
  const job: WorkerQueueItem = {
    id: taskId, jobType: 'AccessModelReconciliation', operationType: 'UpdateConnectors', operationVersion: 1,
    queueName: 'iam-access', status: 'Queued', priority: 'Normal', priorityWeight: 50,
    payloadJson: '{}', requestSource: 'SATAxis.AccessChange', entityType: 'Person', correlationId: '',
    availableAt: '', lockedByWorkerName: '', attempts: 0, maxAttempts: 3, progressPercent: 0,
    progressCurrent: 0, progressTotal: 0, progressMessage: '', waitingForResource: '',
    waitingReasonCode: 'PredecessorPending', pauseRequested: false, pauseReason: '',
    cancelRequested: false, cancelReason: '', resultJson: '{}', errorMessage: '',
    predecessorExecutionQueueItemPublicId: refs[0].id, predecessorOperationalTask: refs[0],
    waitingForExecutionQueueItemPublicId: refs[1].id, blockingOperationalTask: refs[1],
    blockingChain: [{ id: refs[2].id, jobType: 'FormalOrganizationLifecycle', operationType: 'UpdateAttributes',
      status: 'Paused', depth: 1, isRootCause: true, isActionableAccessChangeTask: true,
      directDependentCount: 1, cancellationImpact: '', operationalTask: refs[2] }],
  };
  const router = createMemoryRouter([{ path: '*', element: <UnsavedChangesNavigationProvider><Routes>
    <Route path="/worker-operations" element={<WorkerOperationFlowTab item={job} />} />
    <Route path="/access-change-tasks" element={<Destination />} />
  </Routes></UnsavedChangesNavigationProvider> }], { initialEntries: ['/worker-operations'] });
  render(<RouterProvider router={router} />);
  await userEvent.click(index === 0 ? screen.getByRole('link', { name: 'Abrir tarea de cambio' })
    : screen.getAllByRole('link', { name: 'Abrir tarea bloqueante' })[index - 1]);
  await waitFor(() => expect(router.state.location.pathname).toBe('/access-change-tasks'));
  expect(router.state.location.state).toEqual({ tab: 'model', modelTaskId: refs[index].id, mode: 'view' });
});
