// @vitest-environment jsdom
import { useState } from 'react';
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { createMemoryRouter, RouterProvider, Link } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import { UnsavedChangesNavigationProvider } from '@/shared/hooks/UnsavedChangesNavigationProvider';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import * as toastNotifications from '@/shared/hooks/useToastNotification';
import * as realtime from '@/shared/governed-operations/ExecutionQueueRealtimeProvider';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { EntityOperationContextProvider } from '@/shared/governed-operations/EntityOperationContextProvider';
import { GovernedOperationStatusPill } from '@/shared/ui/GovernedOperationStatusPill/GovernedOperationStatusPill';
import { GovernedOperationStatusCell } from '@/shared/ui/GovernedOperationStatusPill/GovernedOperationStatusCell';
import userEvent from '@testing-library/user-event';
import { governedOperationSummarySchema } from '@/shared/governed-operations/governedOperationSchema';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { api } from '@/services/api';
import { workerOperationsApi } from '@/features/worker-operations/api/workerOperationsApi';
import type { ExecutionQueueItemDto, ExecutionQueueRetryPlan, ExecutionQueueRetryResult } from '@/features/worker-operations/api/workerOperations.dto';
import { accessChangeTasksApi } from '@/features/access-change-tasks/api/accessChangeTasksApi';
import type { AccessChangeTaskDto } from '@/features/access-change-tasks/api/accessChangeTasks.dto';
import { mapAccessChangeTask } from '@/features/access-change-tasks/domain/accessChangeTask.mapper';
import type { OperationReasonMode } from '@/features/access-approval-policy/domain/accessApprovalPolicyTypes';
// Precargar el módulo real: la primera transformación de Vitest no forma parte del comportamiento probado.
import './EntityOperationDialog';

// JSDOM no implementa el desplazamiento utilizado por el selector real.
HTMLElement.prototype.scrollIntoView ??= vi.fn();

let reasonMode: OperationReasonMode = 'Optional';
vi.mock('@/shared/governed-operations/useGeneralOperationReasonMode', () => ({
  useGeneralOperationReasonMode: () => reasonMode,
}));

const id = '11111111-1111-4111-8111-111111111111';
const allowed = { allowed: true, blockReason: '', visible: true };
const denied = { allowed: false, blockReason: 'No permitido', visible: false };
const operation = governedOperationSummarySchema.parse({ taskId: id, entityType: 'OrganizationUnit', entityId: id,
  operationType: 'Activate', operationLabel: 'Activar Unidad Organizativa', jobType: 'AccessModelReconciliation',
  status: 'Completed', presentationState: 'RequiresAttention', summary: 'Quedan operaciones con error', entitySequence: 1,
  requestedAt: '2026-10-31T12:00:00Z', availableAt: '2026-10-31T12:00:00Z', isPending: false, isTerminal: true,
  applied: true, effectiveState: 'Applied', childSummary: { total: 5, active: 0, failed: 3, completed: 2, cancelled: 0 },
});

function setup(options: { authorized?: boolean; status?: string; decisions?: boolean; dispatch?: boolean; parentDraft?: boolean; deletion?: boolean; multiple?: boolean; worker?: 'pause' | 'resume' | 'cancel' | 'retry'; cachedModel?: boolean; readOnly?: boolean; localReadOnly?: boolean; localRequest?: boolean } = {}) {
  const notifications = toastNotifications.useToastNotification();
  const notifySuccess = vi.fn();
  const notifyWarning = vi.fn();
  const notifyPromise = vi.fn(async (promise: Promise<unknown>, _messages: unknown, _options?: unknown) => promise);
  vi.spyOn(toastNotifications, 'useToastNotification').mockReturnValue({
    ...notifications,
    notifySuccess,
    notifyWarning,
    notifyPromise: notifyPromise as unknown as typeof notifications.notifyPromise,
  });
  const authorized = options.authorized !== false;
  let root: ExecutionQueueItemDto = { id, rowVersion: 'AQ==', status: options.status ?? 'Failed',
    queueName: 'iam-access', jobType: 'AccessModelReconciliation', operationType: 'Activate', operationVersion: 1,
    priority: 'Normal', priorityWeight: 0, payloadJson: '{}', requestSource: '', entityType: 'OrganizationUnit', entitySequence: 1,
    correlationId: '', availableAt: '2026-10-31T12:00:00Z', lockedByWorkerName: '', attempts: 1, maxAttempts: 3,
    progressPercent: 100, progressCurrent: 1, progressTotal: 1, progressMessage: '', waitingForResource: '', waitingReasonCode: '',
    pauseRequested: false, pauseReason: '', cancelRequested: false, cancelReason: '', resultJson: '{}', errorMessage: '',
    childSummary: { total: 5, failed: 3, completed: 2, pending: 0, running: 0, paused: 0, cancelled: 0, rejected: 0 },
    actionCapabilities: { canPause: denied, canResume: denied, canRetry: authorized ? allowed : denied,
      canCancel: denied, canObserve: denied, canRecoverOperability: authorized ? allowed : denied },
  };
  if (options.worker) root = { ...root, jobType: 'ConnectorRead', entitySequence: null, status: options.status ?? 'Queued', childSummary: null,
    actionCapabilities: { canPause: denied, canResume: denied, canRetry: denied, canCancel: denied, canObserve: denied,
      canRecoverOperability: denied, [options.worker === 'pause' ? 'canPause' : options.worker === 'resume' ? 'canResume' : options.worker === 'retry' ? 'canRetry' : 'canCancel']: authorized ? allowed : denied } };
  const contextualOperation = { ...operation, canManageFromContext: !options.readOnly };
  const shownOperation = options.worker ? { ...contextualOperation, taskKind: 'WorkerTask' as const, jobType: root.jobType,
    entitySequence: null, status: root.status, presentationState: root.status, isPending: true, isTerminal: false,
    childSummary: { ...operation.childSummary, total: 0, failed: 0, completed: 0, active: 0, cancelled: 0 } } : options.localRequest ? {
    ...contextualOperation, entitySequence: null, jobType: 'ModelChangeRequest', status: 'Paused',
    presentationState: 'PendingApproval', isPending: true, isTerminal: false, applied: false, effectiveState: 'Pending',
    childSummary: { ...operation.childSummary, total: 0, failed: 0, completed: 0 },
  } : contextualOperation;
  let plan: ExecutionQueueRetryPlan = { rootId: id, rootRowVersion: 'AQ==', failedCount: 3, blockedCount: authorized ? 1 : 3,
    targets: authorized ? [{ id: '22222222-2222-4222-8222-222222222222', rowVersion: 'Ag==' },
      { id: '33333333-3333-4333-8333-333333333333', rowVersion: 'Aw==' }] : [], blockReasons: ['Un caso requiere revisar el efecto externo'] };
  let model: AccessChangeTaskDto = { id, status: options.status ?? 'Failed', entitySequence: 1,
    jobType: root.jobType, entityType: root.entityType, operationType: root.operationType,
    payloadJson: '{}', resultJson: options.dispatch ? '{"approved":true}' : '{}',
    resources: [{ kind: 'organizationUnit', id, label: 'Unidad organizativa: Sucursal de prueba', parentId: null }],
    changeContext: { operation: 'Activar Unidad', resource: 'Sucursal de prueba', requestedBy: 'Solicitante',
      requestReason: 'Solicitud de prueba', observations: '', changes: [{ field: 'Estado', before: 'Inactivo', after: 'Activo' }] },
    decisionCapability: { canApprove: options.decisions, canReject: options.decisions,
      canApply: options.dispatch, canRetryDispatch: options.dispatch },
    approvalRequirements: options.decisions ? [{ workflowId: 'workflow-1', operationLabel: 'Activación', operationType: 'Activate', policyName: 'Política de prueba',
      policyId: null, status: 'Pending', requiredApprovalCount: 2, approvalCount: 0, currentLevel: 1, canApprove: true, canReject: true,
      steps: [{ level: 1, approver: 'Grupo aprobador', status: 'Pending', decidedBy: null, comment: null, decidedAt: null }] }] : [],
  };
  if (options.localRequest) model = { ...model, entitySequence: null, jobType: 'ModelChangeRequest',
    status: 'PendingApproval', applicationStatus: 'PendingApproval', executor: 'Api' };
  vi.spyOn(api, 'raw').mockResolvedValue({ ianaId: 'America/Buenos_Aires', windowsId: 'Argentina Standard Time' });
  vi.spyOn(workerOperationsApi, 'getItem').mockImplementation(async () => structuredClone(root));
  vi.spyOn(workerOperationsApi, 'getRetryPlan').mockImplementation(async () => structuredClone(plan));
  vi.spyOn(accessChangeTasksApi, 'getById').mockImplementation(async () => structuredClone(model));
  vi.spyOn(accessChangeTasksApi, 'getApprovalCapability').mockResolvedValue({ currentSysUserCanApprove: authorized });
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 }, mutations: { retry: false } } });
  if (options.cachedModel) {
    client.setQueryData(DOMAIN_QUERIES.accessChangeTasks.keys.item(id), mapAccessChangeTask(model));
    client.setQueryData(DOMAIN_QUERIES.accessChangeTasks.keys.governance, { currentSysUserCanApprove: true });
  }
  let hideRow = () => {};
  function ParentEditor() {
    const [value, setValue] = useState('');
    useUnsavedChangesGuard(value !== '', false, { blockStateChanges: true, registerBeforeClose: false });
    return <input aria-label="Descripción de la entidad" value={value} onChange={event => setValue(event.target.value)} />;
  }
  function Rows() { const [show, setShow] = useState(true); hideRow = () => setShow(false); return show ? options.deletion
    ? <GovernedOperationStatusCell deletionPending deletionTaskId={id} readOnly={options.localReadOnly} />
    : options.multiple ? <GovernedOperationStatusCell readOnly={options.localReadOnly} operations={[shownOperation, { ...shownOperation, taskId: '22222222-2222-4222-8222-222222222222' }]} />
      : <GovernedOperationStatusPill operation={shownOperation} /> : null; }
  const router = createMemoryRouter([{ path: '*', element: <UnsavedChangesNavigationProvider>
    <QueryClientProvider client={client}><EntityOperationContextProvider><SataxisDialogHost />
      <Link to="/otra">Otra vista</Link>{options.parentDraft && <ParentEditor />}<Rows />
    </EntityOperationContextProvider></QueryClientProvider>
  </UnsavedChangesNavigationProvider> }]);
  render(<RouterProvider router={router} />);
  return { client, router, hideRow: () => hideRow(), setRoot: (next: ExecutionQueueItemDto) => { root = next; },
    getRoot: () => root, setPlan: (next: ExecutionQueueRetryPlan) => { plan = next; }, getPlan: () => plan,
    getModel: () => model, setModel: (next: AccessChangeTaskDto) => { model = next; }, notifySuccess, notifyWarning, notifyPromise };
}

async function open() {
  fireEvent.click(screen.getByRole('link', { name: /Ver acciones/ }));
  await screen.findByRole('menu', { name: 'Acciones de la tarea' });
  await screen.findByRole('menuitem', { name: 'Ver estado' });
}

const actionRole = () => screen.queryByRole('menu', { name: 'Acciones de la tarea' }) ? 'menuitem' : 'button';
const taskRole = () => screen.queryByRole('menu', { name: 'Acciones de la tarea' }) ? 'menuitem' : 'link';
function closeOperation() {
  const menu = screen.queryByRole('menu', { name: 'Acciones de la tarea' });
  if (menu) fireEvent.keyDown(menu, { key: 'Escape' });
  else fireEvent.click(screen.getAllByRole('button', { name: 'Cerrar' }).at(-1)!);
}

async function expectOperationClosed() {
  await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
  expect(screen.queryByRole('menu')).toBeNull();
  expect(screen.queryByRole('button', { name: 'Descartar' })).toBeNull();
}

afterEach(() => { cleanup(); vi.useRealTimers(); vi.restoreAllMocks(); reasonMode = 'Optional'; });

it.each(['principal', 'derivados', 'reanudar'] as const)(
  'espera la aceptación y conserva el error con Motivo Oculto en %s', async route => {
    reasonMode = 'Hidden';
    setup(route === 'reanudar' ? { worker: 'resume', status: 'Paused' } : {});
    let rejectRequest!: (error: Error) => void;
    const request = route === 'derivados'
      ? vi.spyOn(workerOperationsApi, 'retryDescendants').mockImplementationOnce(() =>
        new Promise<ExecutionQueueRetryResult>((_resolve, reject) => { rejectRequest = reject; }))
      : vi.spyOn(workerOperationsApi, 'executeItemAction').mockImplementationOnce(() =>
        new Promise<ExecutionQueueItemDto>((_resolve, reject) => { rejectRequest = reject; }));
    await open();
    const label = route === 'derivados' ? 'Reintentar (2 trabajos fallidos)' : route === 'reanudar' ? 'Reanudar' : 'Reintentar';
    fireEvent.click(await screen.findByRole('menuitem', { name: label }));
    const submit = await screen.findByRole('button', { name: route === 'reanudar' ? 'Reanudar' : 'Reintentar' });
    expect(screen.queryByRole('textbox', { name: /^Motivo/ })).toBeNull();
    fireEvent.click(submit);
    await waitFor(() => expect(request).toHaveBeenCalledOnce());
    if (route !== 'reanudar') {
      await expectOperationClosed();
      await act(async () => rejectRequest(new Error('El servidor no aceptó la solicitud')));
      return;
    }
    const cancel = screen.getByRole('button', { name: 'Cancelar' }) as HTMLButtonElement;
    expect(cancel.disabled).toBe(true);
    fireEvent.click(cancel);
    expect(screen.getByRole('button', { name: 'Cancelar' })).toBe(cancel);
    await act(async () => rejectRequest(new Error('El servidor no aceptó la solicitud')));
    expect(await screen.findByRole('alert')).toHaveProperty('textContent', 'El servidor no aceptó la solicitud');
    expect(screen.queryByRole('textbox', { name: /^Motivo/ })).toBeNull();
    expect(cancel.disabled).toBe(false);
    expect(request).toHaveBeenCalledWith(id, 'resume', '');
    fireEvent.click(cancel);
    await expectOperationClosed();
  },
);

it('mantiene sólo consulta cuando el backend excluye la gestión del contexto, aunque el usuario tenga todas las capacidades', async () => {
  setup({ readOnly: true, decisions: true, dispatch: true, parentDraft: true });
  fireEvent.change(screen.getByLabelText('Descripción de la entidad'), { target: { value: 'Borrador intacto' } });
  fireEvent.click(screen.getByRole('link', { name: /Ver estado/ }));
  const menu = await screen.findByRole('menu', { name: 'Acciones de la tarea' });
  await waitFor(() => expect(screen.queryByRole('status', { name: 'Cargando acciones' })).toBeNull());
  expect(within(menu).getAllByRole('menuitem').map(item => item.textContent)).toEqual(['Ver estado', 'Ver tarea']);
  expect(workerOperationsApi.getRetryPlan).not.toHaveBeenCalled();
  fireEvent.click(within(menu).getByRole('menuitem', { name: 'Ver estado' }));
  await screen.findByRole('dialog', { name: 'Estado de la tarea' });
  expect(screen.queryByRole('button', { name: /Aprobar|Rechazar|Aplicar|Reintentar|Permitir nuevos cambios/ })).toBeNull();
  expect(screen.getByLabelText('Descripción de la entidad').getAttribute('value')).toBe('Borrador intacto');
  closeOperation();
  await expectOperationClosed();
  expect(screen.getByLabelText('Descripción de la entidad').getAttribute('value')).toBe('Borrador intacto');
});

it('acota también la segunda tarea del agregado en una lista de consulta sin modificar el estado original', async () => {
  setup({ multiple: true, localReadOnly: true, decisions: true });
  await userEvent.click(screen.getByRole('button', { name: '+1 tarea' }));
  const list = await screen.findByRole('menu', { name: 'Tareas pendientes' });
  fireEvent.click(within(list).getByRole('menuitem'));
  const menu = await screen.findByRole('menu', { name: 'Acciones de la tarea' });
  await waitFor(() => expect(screen.queryByRole('status', { name: 'Cargando acciones' })).toBeNull());
  expect(within(menu).getAllByRole('menuitem').map(item => item.textContent)).toEqual(['Ver estado', 'Ver tarea']);
  expect(operation.canManageFromContext).toBe(true);
});

it('conserva la restricción de consulta en la alternativa de eliminación que sólo tiene el ID de tarea', async () => {
  setup({ deletion: true, localReadOnly: true, decisions: true, dispatch: true });
  fireEvent.click(screen.getByRole('link', { name: /Eliminación pendiente.*Ver estado/ }));
  const menu = await screen.findByRole('menu', { name: 'Acciones de la tarea' });
  await waitFor(() => expect(screen.queryByRole('status', { name: 'Cargando acciones' })).toBeNull());
  expect(within(menu).getAllByRole('menuitem').map(item => item.textContent)).toEqual(['Ver estado', 'Ver tarea']);
});

it.each(['pause', 'resume', 'cancel', 'retry'] as const)('no ofrece %s de una tarea operativa visible sólo para consulta', async worker => {
  setup({ readOnly: true, worker });
  fireEvent.click(screen.getByRole('link', { name: /Ver estado/ }));
  const menu = await screen.findByRole('menu', { name: 'Acciones de la tarea' });
  await waitFor(() => expect(screen.queryByRole('status', { name: 'Cargando acciones' })).toBeNull());
  expect(within(menu).getAllByRole('menuitem').map(item => item.textContent)).toEqual(['Ver estado', 'Ver tarea']);
});

it('un trabajo nativo no reutiliza aprobaciones de modelo presentes en caché', async () => {
  setup({ worker: 'pause', status: 'Paused', decisions: true, dispatch: true, cachedModel: true });
  await open();
  expect(screen.getByRole('menuitem', { name: 'Pausar' })).toBeTruthy();
  expect(screen.queryByRole('menuitem', { name: 'Aprobar' })).toBeNull();
  expect(screen.queryByRole('menuitem', { name: 'Rechazar' })).toBeNull();
  expect(screen.queryByRole('menuitem', { name: 'Aplicar ahora' })).toBeNull();
  expect(accessChangeTasksApi.getById).not.toHaveBeenCalled();
});

it.each([
  ['pause', 'Pausar', 'Pausar tarea'], ['resume', 'Reanudar', 'Reanudar tarea'], ['cancel', 'Cancelar tarea', 'Cancelar tarea'],
] as const)('el trabajo nativo permite %s con capacidad real y conserva su circuito', async (action, label, title) => {
  const context = setup({ worker: action, parentDraft: true });
  const execute = vi.spyOn(workerOperationsApi, 'executeItemAction').mockRejectedValueOnce(new Error('La tarea cambió')).mockResolvedValue(context.getRoot());
  const parent = screen.getByRole('textbox', { name: 'Descripción de la entidad' });
  fireEvent.change(parent, { target: { value: 'Borrador conservado' } });
  await open();
  expect(screen.getByRole('menuitem', { name: 'Ver tarea' }).getAttribute('href')).toBe('/worker-operations');
  expect(accessChangeTasksApi.getById).not.toHaveBeenCalled();
  expect(accessChangeTasksApi.getApprovalCapability).not.toHaveBeenCalled();
  fireEvent.click(screen.getByRole('menuitem', { name: label }));
  await screen.findByRole('dialog', { name: title });
  const field = screen.getByRole('textbox', { name: /^Motivo/ });
  expect((screen.getByRole('button', { name: label }) as HTMLButtonElement).disabled).toBe(false);
  fireEvent.change(field, { target: { value: 'Motivo de prueba' } });
  fireEvent.click(screen.getByRole('button', { name: label }));
  await screen.findByText('La tarea cambió');
  expect((field as HTMLTextAreaElement).value).toBe('Motivo de prueba');
  fireEvent.click(screen.getByRole('button', { name: label }));
  await expectOperationClosed();
  expect(execute).toHaveBeenLastCalledWith(id, action, 'Motivo de prueba');
  expect((parent as HTMLInputElement).value).toBe('Borrador conservado');
  expect(context.router.state.location.pathname).toBe('/');
});

it.each([['pause', 'Escape'], ['pause', 'Cancelar'], ['retry', 'Escape'], ['retry', 'Cancelar']] as const)('el motivo del control %s resiste %s, refresco y pérdida de permiso', async (action, closeMethod) => {
  const label = action === 'pause' ? 'Pausar' : 'Reintentar';
  const capability = action === 'pause' ? 'canPause' : 'canRetry';
  const context = setup({ worker: action });
  const execute = vi.spyOn(workerOperationsApi, 'executeItemAction').mockResolvedValue(context.getRoot());
  await open(); fireEvent.click(screen.getByRole('menuitem', { name: label }));
  const field = await screen.findByRole('textbox', { name: /^Motivo/ });
  fireEvent.change(field, { target: { value: 'No perder este motivo' } });
  context.setRoot({ ...context.getRoot(), actionCapabilities: { ...context.getRoot().actionCapabilities!, [capability]: denied } });
  await act(async () => context.client.invalidateQueries({ queryKey: DOMAIN_QUERIES.executionQueue.keys.domain }));
  await waitFor(() => expect((screen.getByRole('button', { name: label }) as HTMLButtonElement).disabled).toBe(true));
  const close = () => closeMethod === 'Escape' ? fireEvent.keyDown(field, { key: 'Escape' }) : fireEvent.click(screen.getByRole('button', { name: 'Cancelar' }));
  close(); fireEvent.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  await waitFor(() => expect(screen.queryByRole('button', { name: 'Seguir editando' })).toBeNull());
  expect((field as HTMLTextAreaElement).value).toBe('No perder este motivo');
  close(); fireEvent.click(await screen.findByRole('button', { name: 'Descartar' }));
  await expectOperationClosed();
  expect(execute).not.toHaveBeenCalled();
});

it('oculta controles nativos que el servidor no autoriza y cierra un motivo limpio sin confirmación', async () => {
  setup({ worker: 'pause', authorized: false }); await open();
  expect(screen.queryByRole('menuitem', { name: 'Pausar' })).toBeNull();
  closeOperation(); await expectOperationClosed();
  cleanup(); vi.restoreAllMocks();
  setup({ worker: 'cancel' }); await open();
  fireEvent.click(screen.getByRole('menuitem', { name: 'Cancelar tarea' }));
  await screen.findByRole('textbox', { name: /^Motivo/ });
  fireEvent.click(screen.getByRole('button', { name: 'Cancelar' }));
  await expectOperationClosed();
});

it('muestra un loader centrado hasta resolver las capacidades de aprobación', async () => {
  const context = setup({ status: 'Paused', decisions: true });
  let resolveModel!: (model: AccessChangeTaskDto) => void;
  vi.mocked(accessChangeTasksApi.getById).mockImplementationOnce(() => new Promise(resolve => { resolveModel = resolve; }));

  fireEvent.click(screen.getByRole('link', { name: /Ver acciones/ }));
  const menu = await screen.findByRole('menu', { name: 'Acciones de la tarea' });
  const loading = within(menu).getByRole('status', { name: 'Cargando acciones' });
  expect(loading.className).toContain('items-center');
  expect(loading.className).toContain('justify-center');
  expect(within(menu).queryByRole('menuitem', { name: 'Aprobar' })).toBeNull();

  await act(async () => resolveModel(context.getModel()));
  await waitFor(() => expect(within(menu).queryByRole('status', { name: 'Cargando acciones' })).toBeNull());
  expect(within(menu).getByRole('menuitem', { name: 'Aprobar' })).toBeTruthy();
});

it('muestra todas las acciones permitidas, incluso más de dos, y conserva Ver tarea sin navegar al abrir', async () => {
  const { router } = setup(); await open();
  expect(await screen.findByRole(actionRole(), { name: 'Reintentar (2 trabajos fallidos)' })).toBeTruthy();
  expect(screen.getByRole(actionRole(), { name: 'Reintentar' })).toBeTruthy();
  expect(screen.getByRole(actionRole(), { name: 'Permitir nuevos cambios' })).toBeTruthy();
  expect(screen.getByRole(taskRole(), { name: 'Ver tarea' }).getAttribute('href')).toBe('/access-change-tasks');
  expect(router.state.location.pathname).toBe('/');
});

it('abre Ver estado en el drawer operativo y permite volver a la entidad', async () => {
  const { router } = setup();
  await open();
  const origin = router.state.location.key;
  fireEvent.click(screen.getByRole('menuitem', { name: 'Ver estado' }));
  const drawer = await screen.findByRole('dialog', { name: 'Estado y acciones' });
  expect(document.querySelector('[data-slot="drawer-overlay"]')).toBeTruthy();
  expect(await within(drawer).findByText('Resultado de la operación')).toBeTruthy();
  expect(within(drawer).getByText('Entidad principal')).toBeTruthy();
  expect(within(drawer).getByText('Trabajos derivados')).toBeTruthy();
  expect(within(drawer).getByText('Completados')).toBeTruthy();
  expect(within(drawer).getByText('Requieren atención')).toBeTruthy();
  expect(within(drawer).getByText('En curso o pendientes')).toBeTruthy();
  expect(within(drawer).getByText('Incidencias y seguimiento')).toBeTruthy();
  const sections = drawer.querySelectorAll('[data-operational-drawer-section="true"]');
  expect(sections).toHaveLength(3);
  sections.forEach(section => {
    expect(section.getAttribute('class')).toContain('py-5');
    expect(section.getAttribute('class')).toContain('border-b');
  });
  expect(within(drawer).queryByText('Acciones disponibles')).toBeNull();
  expect(within(drawer).getByRole('button', { name: 'Acciones' })).toBeTruthy();
  fireEvent.click(within(drawer).getByRole('button', { name: 'Volver' }));
  await expectOperationClosed();
  expect(router.state.location.key).toBe(origin);
});

it('muestra las acciones operativas en el desplegable del encabezado de identidad', async () => {
  setup();
  await open();
  fireEvent.click(screen.getByRole('menuitem', { name: 'Ver estado' }));
  const drawer = await screen.findByRole('dialog', { name: 'Estado y acciones' });
  const trigger = within(drawer).getByRole('button', { name: 'Acciones' });
  fireEvent.keyDown(trigger, { key: 'Enter' });
  expect(await screen.findByText('Acciones disponibles')).toBeTruthy();
  expect(await screen.findByRole('menuitem', { name: 'Reintentar (2 trabajos fallidos)' })).toBeTruthy();
});

it.each([
  [false, false, 'Pendiente de aprobación', 'La solicitud espera las aprobaciones requeridas.'],
  [true, false, 'Pendiente de ejecución', 'La solicitud está aprobada y espera su ejecución.'],
  [true, true, 'Pendiente de ejecución', 'La solicitud está aprobada; su ejecución está pausada.'],
])('Ver estado distingue aprobación=%s y pausa operativa=%s', async (approved, pauseRequested, label, result) => {
  const context = setup({ status: 'Paused', decisions: !approved });
  context.setModel({ ...context.getModel(), status: 'Paused', resultJson: JSON.stringify({ approved }) });
  context.setRoot({ ...context.getRoot(), status: 'Paused', pauseRequested });
  await open();
  fireEvent.click(screen.getByRole('menuitem', { name: 'Ver estado' }));
  const drawer = await screen.findByRole('dialog', { name: 'Estado y acciones' });
  expect(await within(drawer).findByText(label)).toBeTruthy();
  expect(within(drawer).getByText(result)).toBeTruthy();
  expect(within(drawer).queryByText('Pausado', { exact: true })).toBeNull();
});

it('Ver estado conserva la pausa de un trabajo nativo aunque exista un modelo en caché', async () => {
  setup({ worker: 'resume', status: 'Paused', cachedModel: true });
  await open();
  fireEvent.click(screen.getByRole('menuitem', { name: 'Ver estado' }));
  const drawer = await screen.findByRole('dialog', { name: 'Estado y acciones' });
  expect(await within(drawer).findAllByText('Pausado')).toHaveLength(2);
  expect(within(drawer).queryByText('Pendiente de aprobación')).toBeNull();
  expect(accessChangeTasksApi.getById).not.toHaveBeenCalled();
});

it('Ver estado no presenta una aprobación atrasada si el Worker ya comenzó', async () => {
  const context = setup({ status: 'Running' });
  context.setModel({ ...context.getModel(), status: 'Paused', resultJson: '{"approved":false}' });
  await open();
  fireEvent.click(screen.getByRole('menuitem', { name: 'Ver estado' }));
  const drawer = await screen.findByRole('dialog', { name: 'Estado y acciones' });
  expect(await within(drawer).findByText('La operación se encuentra en ejecución.')).toBeTruthy();
  expect(within(drawer).queryByText('Pendiente de aprobación')).toBeNull();
});

it('mantiene el loader global hasta recibir la operación y luego habilita Ver estado', async () => {
  const context = setup();
  let resolveRoot!: (item: ExecutionQueueItemDto) => void;
  vi.mocked(workerOperationsApi.getItem).mockImplementationOnce(() => new Promise(resolve => { resolveRoot = resolve; }));

  fireEvent.click(screen.getByRole('link', { name: /Ver acciones/ }));
  const menu = await screen.findByRole('menu', { name: 'Acciones de la tarea' });
  const loading = within(menu).getByRole('status', { name: 'Cargando acciones' });
  expect(loading.className).toContain('items-center');
  expect(within(menu).queryByRole('menuitem', { name: 'Ver estado' })).toBeNull();

  await act(async () => resolveRoot(context.getRoot()));
  const status = await within(menu).findByRole('menuitem', { name: 'Ver estado' });
  fireEvent.click(status);
  const drawer = await screen.findByRole('dialog', { name: 'Estado y acciones' });
  expect(await within(drawer).findByText('Resultado de la operación')).toBeTruthy();
});

it('muestra los errores históricos junto a los conteos vacíos de trabajos vigentes', async () => {
  const context = setup();
  context.setRoot({
    ...context.getRoot(),
    childSummary: {
      ...context.getRoot().childSummary!,
      completed: 0,
      failed: 12,
      failedRequiringAttention: 0,
      historicalFailed: 12,
      pending: 0,
      running: 0,
    },
  });

  await open();
  fireEvent.click(screen.getByRole('menuitem', { name: 'Ver estado' }));
  const drawer = await screen.findByRole('dialog', { name: 'Estado y acciones' });
  expect(await within(drawer).findByText('Sin trabajos completados')).toBeTruthy();
  expect(within(drawer).getByText('Sin trabajos que requieran atención')).toBeTruthy();
  expect(within(drawer).getByText('Errores históricos')).toBeTruthy();
  expect(within(drawer).getByText('12')).toBeTruthy();
  expect(within(drawer).getByText('Sin trabajos en curso ni pendientes')).toBeTruthy();
});

it('el menú abierto no reaparece después de salir de la tabla y volver con Atrás', async () => {
  const { router } = setup();
  await open();
  await act(async () => router.navigate('/otra'));
  await expectOperationClosed();
  await act(async () => router.navigate(-1));
  await expectOperationClosed();
});

it('usa Aprobar antes de Rechazar con el estilo del centro de eventos', async () => {
  setup({ status: 'Paused', decisions: true }); await open();
  const dialog = screen.getByRole('menu', { name: 'Acciones de la tarea' });
  const buttons = within(dialog).getAllByRole('menuitem').filter(button => /^(Aprobar|Rechazar)$/.test(button.textContent ?? ''));
  expect(buttons.map(button => button.textContent)).toEqual(['Aprobar', 'Rechazar']);
  expect(buttons.every(button => button.querySelector('svg'))).toBe(true);
  expect(screen.queryByRole('dialog')).toBeNull();
});

it('abre también el menú de una eliminación que sólo entrega el identificador, consultando las capacidades reales', async () => {
  const { router } = setup({ deletion: true }); await open();
  expect(await screen.findByRole('menuitem', { name: 'Permitir nuevos cambios' })).toBeTruthy();
  expect(workerOperationsApi.getItem).toHaveBeenCalledWith(id, expect.any(AbortSignal));
  expect(screen.queryByRole('dialog')).toBeNull();
  expect(router.state.location.pathname).toBe('/');
});

it('las tareas adicionales se eligen en un menú, sin abrir un modal intermedio', async () => {
  setup({ multiple: true });
  fireEvent.pointerDown(screen.getByRole('button', { name: /\+1 tarea/ }), { button: 0, ctrlKey: false });
  const menu = await screen.findByRole('menu', { name: 'Tareas pendientes' });
  fireEvent.click(within(menu).getByRole('menuitem'));
  await screen.findByRole('menu', { name: 'Acciones de la tarea' });
  expect(workerOperationsApi.getItem).toHaveBeenCalledWith(
    '22222222-2222-4222-8222-222222222222',
    expect.any(AbortSignal),
  );
  expect(screen.queryByRole('dialog')).toBeNull();
});

it('permite recorrer las acciones con teclado, conserva foco durante un refresco y Escape vuelve a la celda', async () => {
  const context = setup();
  const trigger = screen.getByRole('link', { name: /Ver acciones/ });
  trigger.focus(); await open();
  const menu = screen.getByRole('menu', { name: 'Acciones de la tarea' });
  await userEvent.keyboard('{ArrowDown}');
  const focused = document.activeElement;
  expect(menu.contains(focused)).toBe(true);
  await act(async () => context.client.invalidateQueries({ queryKey: DOMAIN_QUERIES.executionQueue.keys.domain }));
  expect(document.activeElement).toBe(focused);
  await userEvent.keyboard('{Escape}');
  await waitFor(() => expect(screen.queryByRole('menu')).toBeNull());
  await waitFor(() => expect(document.activeElement).toBe(trigger));
});

it('deja las observaciones al final y protege la navegación a un recurso relacionado', async () => {
  const { router } = setup({ status: 'Paused', decisions: true }); await open();
  fireEvent.click(await screen.findByRole(actionRole(), { name: 'Aprobar' }));
  expect(await screen.findByRole('dialog', { name: 'Aprobar cambio de modelo' })).toBeTruthy();
  expect(document.querySelector('[data-slot="drawer-overlay"]')).toBeTruthy();
  const related = await screen.findByRole('link', { name: 'Abrir Unidad organizativa: Sucursal de prueba' });
  const comment = screen.getByRole('textbox', { name: 'Observaciones (opcional)' });
  expect(related.compareDocumentPosition(comment) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  expect(screen.getByText('Antes')).toBeTruthy();
  expect(screen.getByText('Después')).toBeTruthy();
  fireEvent.change(comment, { target: { value: 'Conservar esta observación' } });
  fireEvent.click(related);
  fireEvent.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  await waitFor(() => expect(screen.queryByRole('button', { name: 'Seguir editando' })).toBeNull());
  expect(router.state.location.pathname).toBe('/');
  expect((comment as HTMLTextAreaElement).value).toBe('Conservar esta observación');
  fireEvent.click(related);
  fireEvent.click(await screen.findByRole('button', { name: 'Descartar' }));
  await waitFor(() => expect(router.state.location.pathname).toBe('/organizationunits'));
  expect(router.state.location.state).toMatchObject({ organizationUnitId: id, mode: 'view' });
  await act(async () => router.navigate(-1));
  await waitFor(() => expect((screen.getByRole('textbox', { name: 'Observaciones (opcional)' }) as HTMLTextAreaElement).value).toBe(''));
});

it('no oculta Aplicar ahora cuando también está permitido Reintentar despacho', async () => {
  setup({ status: 'Paused', dispatch: true }); await open();
  expect(await screen.findByRole(actionRole(), { name: 'Aplicar ahora' })).toBeTruthy();
  expect(screen.getByRole(actionRole(), { name: 'Reintentar despacho' })).toBeTruthy();
});

it('mantiene Ver tarea y no concede acciones a una persona sin autoridad', async () => {
  setup({ authorized: false }); await open();
  expect(screen.queryByRole(actionRole(), { name: /^Reintentar/ })).toBeNull();
  expect(screen.queryByRole(actionRole(), { name: 'Permitir nuevos cambios' })).toBeNull();
  expect(screen.getByRole(taskRole(), { name: 'Ver tarea' })).toBeTruthy();
  fireEvent.click(screen.getByRole(actionRole(), { name: 'Ver estado' }));
  await screen.findByRole('dialog', { name: 'Estado y acciones' });
  expect(screen.queryByRole('button', { name: 'Aprobar' })).toBeNull();
});

it('protege el motivo con el router real y conserva el formulario al desaparecer la fila de origen', async () => {
  const context = setup(); await open(); fireEvent.click(await screen.findByRole(actionRole(), { name: 'Reintentar (2 trabajos fallidos)' }));
  fireEvent.change(await screen.findByRole('textbox', { name: /^Motivo/ }), { target: { value: 'Se recuperó la conexión externa' } });
  await act(async () => context.hideRow());
  expect((screen.getByRole('textbox', { name: /^Motivo/ }) as HTMLTextAreaElement).value).toContain('recuperó');
  fireEvent.click(screen.getByRole('button', { name: 'Cancelar' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  await waitFor(() => expect(screen.queryByRole('button', { name: 'Seguir editando' })).toBeNull());
  await act(async () => context.router.navigate('/otra'));
  fireEvent.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  expect(context.router.state.location.pathname).toBe('/');
  await waitFor(() => expect(screen.queryByRole('button', { name: 'Seguir editando' })).toBeNull());
  expect((screen.getByRole('textbox', { name: /^Motivo/ }) as HTMLTextAreaElement).value).toContain('recuperó');
  fireEvent.click(screen.getByRole('button', { name: 'Cancelar' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Descartar' }));
  await waitFor(() => expect(screen.queryByRole('textbox', { name: /^Motivo/ })).toBeNull());
  await expectOperationClosed();
});

it('congela selección y versiones ante refrescos y cierra el formulario al enviar el reintento', async () => {
  const context = setup(); const retry = vi.spyOn(workerOperationsApi, 'retryDescendants').mockRejectedValueOnce(new Error('La selección cambió'));
  await open(); fireEvent.click(await screen.findByRole(actionRole(), { name: 'Reintentar (2 trabajos fallidos)' }));
  fireEvent.change(await screen.findByRole('textbox', { name: /^Motivo/ }), { target: { value: 'Reintentar sólo la selección confirmada' } });
  context.setPlan({ ...context.getPlan(), rootRowVersion: 'NUEVA', targets: [] });
  await act(async () => { await context.client.invalidateQueries({ queryKey: DOMAIN_QUERIES.executionQueue.keys.retryPlan(id) }); });
  fireEvent.click(screen.getAllByRole('button', { name: 'Reintentar' }).at(-1)!);
  await expectOperationClosed();
  expect(context.notifyPromise).toHaveBeenCalledOnce();
  expect(retry.mock.calls[0][1].rootRowVersion).toBe('AQ=='); expect(retry.mock.calls[0][1].targets).toHaveLength(2);
});

it('actualiza capacidades al refrescar sin cerrar el resumen y mantiene el contexto al cerrar', async () => {
  const context = setup(); await open(); await screen.findByRole(actionRole(), { name: 'Permitir nuevos cambios' });
  context.setRoot({ ...context.getRoot(), status: 'Completed', childSummary: null,
    actionCapabilities: { canPause: denied, canResume: denied, canRetry: denied, canObserve: denied, canCancel: denied, canRecoverOperability: denied } });
  await act(async () => { await context.client.invalidateQueries({ queryKey: DOMAIN_QUERIES.executionQueue.keys.item(id) }); });
  await waitFor(() => expect(screen.queryByRole(actionRole(), { name: 'Permitir nuevos cambios' })).toBeNull());
  expect(screen.getByRole('menu', { name: 'Acciones de la tarea' })).toBeTruthy();
  closeOperation();
  expect(context.router.state.location.pathname).toBe('/');
});

it.each([0, 1])('notifica como informativo cuando sólo acepta %s de dos reintentos', async accepted => {
  const context = setup();
  vi.spyOn(workerOperationsApi, 'retryDescendants').mockResolvedValue({ accepted, skipped: 2 - accepted,
    messages: ['Una operación seleccionada cambió durante el reintento. Revise las restantes.'] });
  await open(); fireEvent.click(await screen.findByRole('menuitem', { name: 'Reintentar (2 trabajos fallidos)' }));
  fireEvent.change(await screen.findByRole('textbox', { name: /^Motivo/ }), { target: { value: 'Reintentar sólo las operaciones seleccionadas' } });
  fireEvent.click(screen.getByRole('button', { name: 'Reintentar' }));
  await expectOperationClosed();
  expect(context.notifyPromise).toHaveBeenCalledOnce();
  const options = context.notifyPromise.mock.calls[0][2] as { isInformational?: (value: { accepted: number; skipped: number; messages: string[] }) => boolean };
  expect(options.isInformational?.({ accepted, skipped: 2 - accepted, messages: ['observación'] })).toBe(true);
});

it('reintenta sólo la selección autorizada aunque otros derivados sigan activos', async () => {
  const context = setup();
  context.setRoot({ ...context.getRoot(), status: 'Completed',
    childSummary: { ...context.getRoot().childSummary!, total: 8, running: 1, pending: 2 } });
  const retry = vi.spyOn(workerOperationsApi, 'retryDescendants').mockResolvedValue({ accepted: 2, skipped: 0, messages: [] });
  await open(); fireEvent.click(await screen.findByRole('menuitem', { name: 'Reintentar (2 trabajos fallidos)' }));
  fireEvent.change(await screen.findByRole('textbox', { name: /^Motivo/ }), { target: { value: ' R ' } });
  fireEvent.click(screen.getByRole('button', { name: 'Reintentar' }));
  await expectOperationClosed();
  expect(retry).toHaveBeenCalledExactlyOnceWith(id, { rootRowVersion: 'AQ==', targets: context.getPlan().targets,
    reason: 'R' });
});

it('cierra el formulario de reintento mientras el toast espera la respuesta autoritativa', async () => {
  const context = setup();
  let resolveRetry!: (value: { accepted: number; skipped: number; messages: string[] }) => void;
  const retry = vi.spyOn(workerOperationsApi, 'retryDescendants').mockImplementation(() => new Promise(resolve => { resolveRetry = resolve; }));
  await open(); fireEvent.click(await screen.findByRole('menuitem', { name: 'Reintentar (2 trabajos fallidos)' }));
  fireEvent.change(await screen.findByRole('textbox', { name: /^Motivo/ }), { target: { value: 'Reintentar sin bloquear la pantalla' } });
  fireEvent.click(screen.getByRole('button', { name: 'Reintentar' }));

  await waitFor(() => expect(retry).toHaveBeenCalledOnce());
  await expectOperationClosed();
  expect(context.notifyPromise).toHaveBeenCalledOnce();

  await act(async () => resolveRetry({ accepted: 2, skipped: 0, messages: [] }));
});

it.each(['', '   ', '\t'])('permite reintentos con motivo opcional vacío o sólo espacios (%j)', async reason => {
  const context = setup();
  const retry = vi.spyOn(workerOperationsApi, 'retryDescendants')
    .mockResolvedValue({ accepted: 2, skipped: 0, messages: [] });
  await open(); fireEvent.click(await screen.findByRole('menuitem', { name: 'Reintentar (2 trabajos fallidos)' }));
  fireEvent.change(await screen.findByRole('textbox', { name: /^Motivo/ }), { target: { value: reason } });
  fireEvent.click(screen.getByRole('button', { name: 'Reintentar' }));
  await expectOperationClosed();
  expect(retry).toHaveBeenCalledExactlyOnceWith(id, {
    rootRowVersion: 'AQ==', targets: context.getPlan().targets, reason: '',
  });
});

it.each(['approve', 'reject'] as const)('conserva la designación y la versión contextual al decidir desde la entidad (%s)', async decision => {
  const context = setup({ status: 'Paused', decisions: true });
  const label = decision === 'approve' ? 'Aprobar' : 'Rechazar';
  const target = { obligationId: 'designacion-1', cycleId: 'ciclo-1', rowVersion: 'version-designacion' };
  const model = context.getModel();
  context.setModel({ ...model, approvalRequirements: model.approvalRequirements!.map(flow => ({
    ...flow, eligibleObligationIds: [target.obligationId], steps: [{
      ...target, level: 1, approver: 'Responsable de la entidad', approverType: 'Responsible', status: 'Pending',
      decidedBy: null, comment: null, decidedAt: null,
    }],
  })) });
  const decide = vi.spyOn(accessChangeTasksApi, decision).mockResolvedValue({ id });
  await open(); fireEvent.click(await screen.findByRole(actionRole(), { name: label }));
  expect(screen.queryByRole('menu', { name: 'Acciones de la tarea' })).toBeNull();
  const commentLabel = decision === 'approve' ? 'Observaciones (opcional)' : 'Motivo';
  await screen.findByRole('textbox', { name: commentLabel });
  const dialog = within(screen.getByRole('heading', { name: decision === 'approve' ? 'Aprobar cambio de modelo' : 'Rechazar propuesta completa' }).closest('[role="dialog"]') as HTMLElement);
  expect(dialog.queryByRole('combobox')).toBeNull();
  fireEvent.change(dialog.getByRole('textbox', { name: commentLabel }), { target: { value: 'Apruebo el cambio revisado' } });
  await waitFor(() => expect((dialog.getByRole('button', { name: label }) as HTMLButtonElement).disabled).toBe(false));
  fireEvent.click(dialog.getByRole('button', { name: label }));
  await waitFor(() => expect(decide).toHaveBeenCalledWith(id, 'Apruebo el cambio revisado', 'workflow-1', 1, target));
  await expectOperationClosed();
  await act(async () => context.router.navigate(-1));
  await act(async () => context.router.navigate(1));
  expect(screen.queryByRole('dialog')).toBeNull();
  expect(screen.queryByRole('menu')).toBeNull();
  await open();
  expect(screen.getByRole('menu', { name: 'Acciones de la tarea' })).toBeTruthy();
  expect(context.router.state.location.pathname).toBe('/');
});

it('Ver tarea desde el menú conserva el origen sin restaurar el menú al volver', async () => {
  const { router } = setup(); await open();
  const source = router.state.location.key;
  fireEvent.click(screen.getByRole(taskRole(), { name: 'Ver tarea' }));
  await waitFor(() => expect(router.state.location.pathname).toBe('/access-change-tasks'));
  expect(router.state.location.search).toBe('');
  expect(router.state.location.state.modelTaskId).toBe(id);
  expect(screen.queryByRole('menu', { name: 'Acciones de la tarea' })).toBeNull();
  await act(async () => router.navigate(-1));
  await expectOperationClosed();
  expect(router.state.location.key).toBe(source);
  await act(async () => router.navigate(1));
  expect(screen.queryByRole('menu', { name: 'Acciones de la tarea' })).toBeNull();
  await act(async () => router.navigate(-1));
  await expectOperationClosed();
  fireEvent.click(screen.getByRole('link', { name: 'Otra vista' }));
  await act(async () => router.navigate(-1));
  expect(screen.queryByRole('menu', { name: 'Acciones de la tarea' })).toBeNull();
});

it('protege las observaciones y al descartar cierra sin reabrir el menú', async () => {
  setup({ status: 'Paused', decisions: true }); await open();
  fireEvent.click(await screen.findByRole(actionRole(), { name: 'Aprobar' }));
  const field = await screen.findByRole('textbox', { name: 'Observaciones (opcional)' });
  field.focus(); expect(document.activeElement).toBe(field);
  fireEvent.change(field, { target: { value: 'Observación que debe conservarse' } });
  fireEvent.click(screen.getByRole('button', { name: 'Cancelar' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  await waitFor(() => expect(screen.queryByRole('button', { name: 'Seguir editando' })).toBeNull());
  expect((field as HTMLTextAreaElement).value).toContain('conservarse');
  expect(screen.queryByRole('menu', { name: 'Acciones de la tarea' })).toBeNull();
  fireEvent.click(screen.getByRole('button', { name: 'Cancelar' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Descartar' }));
  await expectOperationClosed();
  expect(screen.queryByRole('textbox', { name: 'Observaciones (opcional)' })).toBeNull();
});

it.each([
  ['Aprobar', { status: 'Paused', decisions: true }],
  ['Rechazar', { status: 'Paused', decisions: true }],
  ['Aplicar ahora', { status: 'Paused', dispatch: true }],
  ['Reintentar despacho', { status: 'Paused', dispatch: true }],
  ['Reintentar', {}],
  ['Reintentar (2 trabajos fallidos)', {}],
  ['Permitir nuevos cambios', {}],
  ['Permitir nuevos cambios', { deletion: true }],
] as const)('cancelar %s cierra el recorrido y no reabre el menú', async (label, options) => {
  const { router } = setup(options);
  await open();
  fireEvent.click(await screen.findByRole('menuitem', { name: label }));
  const cancel = await screen.findByRole('button', { name: 'Cancelar' });
  expect(screen.queryByRole('menu', { name: 'Acciones de la tarea' })).toBeNull();
  fireEvent.click(cancel);
  await expectOperationClosed();
  await act(async () => router.navigate(-1));
  await act(async () => router.navigate(1));
  await expectOperationClosed();
  await open();
});

it('recuperar desde el menú cierra sin descarte ni menú y conserva el borrador de la entidad', async () => {
  const context = setup({ parentDraft: true });
  vi.spyOn(workerOperationsApi, 'recoverOperability').mockResolvedValue(context.getRoot());
  const parent = screen.getByRole('textbox', { name: 'Descripción de la entidad' });
  fireEvent.change(parent, { target: { value: 'Borrador de la entidad todavía sin guardar' } });
  await open();
  fireEvent.click(await screen.findByRole(actionRole(), { name: 'Permitir nuevos cambios' }));
  fireEvent.change(await screen.findByRole('textbox', { name: /^Motivo/ }), { target: { value: ' R ' } });
  fireEvent.click(screen.getByRole('checkbox', { name: /^Entiendo que/ }));
  fireEvent.click(screen.getByRole('button', { name: 'Permitir' }));
  await expectOperationClosed();
  expect(workerOperationsApi.recoverOperability).toHaveBeenCalledExactlyOnceWith(id, {
    rowVersion: 'AQ==', reason: 'R', acknowledgeOpenIncidents: true,
  });
  expect((parent as HTMLInputElement).value).toBe('Borrador de la entidad todavía sin guardar');
  fireEvent.click(screen.getByRole('link', { name: 'Otra vista' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  await waitFor(() => expect(screen.queryByRole('button', { name: 'Seguir editando' })).toBeNull());
  expect(context.router.state.location.pathname).toBe('/');
  expect((parent as HTMLInputElement).value).toBe('Borrador de la entidad todavía sin guardar');
});

it('explica el bloqueo de recuperación y lo retira al terminar el último trabajo activo', async () => {
  const context = setup();
  context.setRoot({ ...context.getRoot(), actionCapabilities: { ...context.getRoot().actionCapabilities!,
    canRecoverOperability: { ...allowed, allowed: false, blockReason: 'Espere a que terminen los trabajos en ejecución.' } } });
  await open();
  expect(screen.getByRole(actionRole(), { name: 'Permitir nuevos cambios' }).getAttribute('aria-disabled')).toBe('true');
  expect(screen.queryByText('Espere a que terminen los trabajos en ejecución.')).toBeNull();
  fireEvent.pointerEnter(screen.getByRole(actionRole(), { name: 'Permitir nuevos cambios' }).parentElement!);
  expect(await screen.findByRole('tooltip')).toHaveProperty('textContent', 'Espere a que terminen los trabajos en ejecución.');
  context.setRoot({ ...context.getRoot(), actionCapabilities: { ...context.getRoot().actionCapabilities!, canRecoverOperability: allowed } });
  await act(async () => context.client.invalidateQueries({ queryKey: DOMAIN_QUERIES.executionQueue.keys.item(id) }));
  await waitFor(() => expect(screen.getByRole(actionRole(), { name: 'Permitir nuevos cambios' }).getAttribute('aria-disabled')).not.toBe('true'));
});

it('mantiene obligatorio el motivo del rechazo y cierra sin mostrar el resumen después de enviarlo', async () => {
  setup({ status: 'Paused', decisions: true });
  const reject = vi.spyOn(accessChangeTasksApi, 'reject').mockResolvedValue({ id });
  await open(); fireEvent.click(await screen.findByRole(actionRole(), { name: 'Rechazar' }));
  const dialog = within(await screen.findByRole('dialog', { name: 'Rechazar propuesta completa' }));
  const confirm = dialog.getByRole('button', { name: 'Rechazar' }) as HTMLButtonElement;
  expect(confirm.disabled).toBe(true);
  fireEvent.change(dialog.getByRole('textbox', { name: /Motivo/ }), { target: { value: 'R' } });
  await waitFor(() => expect(confirm.disabled).toBe(false));
  fireEvent.click(confirm);
  await waitFor(() => expect(reject).toHaveBeenCalledWith(id, 'R', undefined, undefined, undefined));
  await expectOperationClosed();
});

it('conserva las observaciones y el formulario cuando falla la aprobación', async () => {
  setup({ status: 'Paused', decisions: true });
  const approve = vi.spyOn(accessChangeTasksApi, 'approve').mockRejectedValue(new Error('La aprobación cambió de nivel'));
  await open(); fireEvent.click(await screen.findByRole(actionRole(), { name: 'Aprobar' }));
  const dialog = within(await screen.findByRole('dialog', { name: 'Aprobar cambio de modelo' }));
  const field = dialog.getByRole('textbox', { name: 'Observaciones (opcional)' });
  fireEvent.change(field, { target: { value: 'Observaciones antes del conflicto' } });
  await waitFor(() => expect((dialog.getByRole('button', { name: 'Aprobar' }) as HTMLButtonElement).disabled).toBe(false));
  fireEvent.click(dialog.getByRole('button', { name: 'Aprobar' }));
  await waitFor(() => expect(approve).toHaveBeenCalledOnce());
  await waitFor(() => expect((dialog.getByRole('button', { name: 'Aprobar' }) as HTMLButtonElement).disabled).toBe(false));
  expect((field as HTMLTextAreaElement).value).toBe('Observaciones antes del conflicto');
  expect(screen.queryByRole('menu', { name: 'Acciones de la tarea' })).toBeNull();
});

it('aprueba la solicitud local desde la entidad con el ID de la ficha', async () => {
  setup({ localRequest: true, decisions: true });
  const approve = vi.spyOn(accessChangeTasksApi, 'approve').mockResolvedValue({ id });

  await open();
  fireEvent.click(await screen.findByRole(actionRole(), { name: 'Aprobar' }));
  const dialog = within(await screen.findByRole('dialog', { name: 'Aprobar cambio de modelo' }));
  fireEvent.change(dialog.getByRole('textbox', { name: 'Observaciones (opcional)' }), { target: { value: 'Revisado desde la entidad' } });
  const confirm = dialog.getByRole('button', { name: 'Aprobar' }) as HTMLButtonElement;
  await waitFor(() => expect(confirm.disabled).toBe(false));
  fireEvent.click(confirm);

  await waitFor(() => expect(approve).toHaveBeenCalledWith(id, 'Revisado desde la entidad', 'workflow-1', 1, undefined));
  expect(accessChangeTasksApi.getById).toHaveBeenCalledWith(id, expect.any(AbortSignal));
  expect(workerOperationsApi.getItem).not.toHaveBeenCalled();
  await expectOperationClosed();
});

it('reintenta el despacho desde la entidad y conserva el Motivo ante un error', async () => {
  const { router } = setup({ status: 'Paused', dispatch: true });
  const retry = vi.spyOn(accessChangeTasksApi, 'retryDispatch')
    .mockRejectedValueOnce(new Error('El despacho no pudo confirmarse'))
    .mockResolvedValueOnce({ id });
  await open();
  fireEvent.click(await screen.findByRole(actionRole(), { name: 'Reintentar despacho' }));
  const dialog = within(await screen.findByRole('menu', { name: 'Confirmar reintento' }));
  const reason = dialog.getByRole('textbox', { name: /^Motivo/ }) as HTMLTextAreaElement;
  expect(reason.value).toBe('');
  fireEvent.change(reason, { target: { value: 'Se recuperó la conexión' } });
  expect(screen.queryByRole('menu', { name: 'Acciones de la tarea' })).toBeNull();
  fireEvent.click(dialog.getByRole('button', { name: 'Enviar al Worker' }));
  await waitFor(() => expect(retry).toHaveBeenCalledExactlyOnceWith(id, 'Se recuperó la conexión'));
  await waitFor(() => expect((dialog.getByRole('button', { name: 'Enviar al Worker' }) as HTMLButtonElement).disabled).toBe(false));
  expect(reason.value).toBe('Se recuperó la conexión');
  fireEvent.click(dialog.getByRole('button', { name: 'Enviar al Worker' }));
  await expectOperationClosed();
  expect(retry).toHaveBeenCalledTimes(2);
  expect(router.state.location.pathname).toBe('/');
});

it('protege el Motivo del despacho al cancelar y permite descartarlo una vez', async () => {
  setup({ status: 'Paused', dispatch: true });
  await open();
  fireEvent.click(await screen.findByRole(actionRole(), { name: 'Reintentar despacho' }));
  const dialog = within(await screen.findByRole('menu', { name: 'Confirmar reintento' }));
  const reason = dialog.getByRole('textbox', { name: /^Motivo/ }) as HTMLTextAreaElement;
  fireEvent.change(reason, { target: { value: 'Se habilitó el servicio' } });
  fireEvent.click(dialog.getByRole('button', { name: 'Cancelar' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  expect(reason.value).toBe('Se habilitó el servicio');
  await waitFor(() => expect(screen.queryByRole('button', { name: 'Seguir editando' })).toBeNull());
  fireEvent.click(dialog.getByRole('button', { name: 'Cancelar' }));
  fireEvent.click(await screen.findByRole('button', { name: /Descartar/ }));
  await expectOperationClosed();
});


it('Atrás protege las observaciones, conserva al cancelar y descarta una sola vez al aceptar', async () => {
  const { router } = setup({ status: 'Paused', decisions: true }); await open();
  fireEvent.click(screen.getByRole(actionRole(), { name: 'Aprobar' }));
  const field = await screen.findByRole('textbox', { name: 'Observaciones (opcional)' });
  fireEvent.change(field, { target: { value: 'Borrador de aprobación' } });
  const entry = router.state.location.key;
  await act(async () => router.navigate(-1));
  fireEvent.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  await waitFor(() => expect(router.state.blockers.size === 0 || [...router.state.blockers.values()].every(blocker => blocker.state === 'unblocked')).toBe(true));
  expect(router.state.location.key).toBe(entry);
  expect((field as HTMLTextAreaElement).value).toBe('Borrador de aprobación');
  await act(async () => router.navigate(-1));
  fireEvent.click(await screen.findByRole('button', { name: 'Descartar' }));
  await expectOperationClosed();
  expect(screen.queryByRole('button', { name: 'Descartar' })).toBeNull();
  await act(async () => router.navigate(1));
  expect((await screen.findByRole('textbox', { name: 'Observaciones (opcional)' }) as HTMLTextAreaElement).value).toBe('');
});

it('los pasos conservan el borrador de la entidad y siguen protegiendo el borrador hijo y la salida real', async () => {
  const { router } = setup({ status: 'Paused', decisions: true, parentDraft: true });
  const parent = screen.getByRole('textbox', { name: 'Descripción de la entidad' });
  fireEvent.change(parent, { target: { value: 'Descripción todavía sin guardar' } });
  await open();
  fireEvent.click(screen.getByRole(actionRole(), { name: 'Aprobar' }));
  const child = await screen.findByRole('textbox', { name: 'Observaciones (opcional)' });
  expect(screen.queryByRole('button', { name: 'Descartar' })).toBeNull();
  fireEvent.change(child, { target: { value: 'Comentario del hijo' } });
  await act(async () => router.navigate(-1));
  fireEvent.click(await screen.findByRole('button', { name: 'Descartar' }));
  await expectOperationClosed();
  expect((parent as HTMLInputElement).value).toBe('Descripción todavía sin guardar');
  await act(async () => router.navigate('/', { state: { ...router.state.location.state, organizationUnitId: 'otra-unidad' } }));
  fireEvent.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  expect(router.state.location.state?.organizationUnitId).toBeUndefined();
  await waitFor(() => expect([...router.state.blockers.values()].every(blocker => blocker.state === 'unblocked')).toBe(true));
  fireEvent.click(screen.getByRole('link', { name: 'Otra vista' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  expect(router.state.location.pathname).toBe('/');
  expect((parent as HTMLInputElement).value).toBe('Descripción todavía sin guardar');
});

it('la aprobación desde el menú cierra sin descarte y conserva el borrador de la entidad', async () => {
  const { router } = setup({ status: 'Paused', decisions: true, parentDraft: true });
  vi.spyOn(accessChangeTasksApi, 'approve').mockResolvedValue({ id });
  const parent = screen.getByRole('textbox', { name: 'Descripción de la entidad' });
  fireEvent.change(parent, { target: { value: 'Descripción sin guardar de la entidad' } });
  await open();
  fireEvent.click(await screen.findByRole(actionRole(), { name: 'Aprobar' }));
  fireEvent.change(await screen.findByRole('textbox', { name: 'Observaciones (opcional)' }), { target: { value: 'Decisión guardada del formulario hijo' } });
  fireEvent.click(screen.getByRole('button', { name: 'Aprobar' }));
  await expectOperationClosed();
  expect((parent as HTMLInputElement).value).toBe('Descripción sin guardar de la entidad');
  fireEvent.click(screen.getByRole('link', { name: 'Otra vista' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  await waitFor(() => expect(screen.queryByRole('button', { name: 'Seguir editando' })).toBeNull());
  expect(router.state.location.pathname).toBe('/');
  expect((parent as HTMLInputElement).value).toBe('Descripción sin guardar de la entidad');
});

it('el refresco del plan conserva las acciones sin avisos ni bloqueos de carga', async () => {
  const { client, getPlan } = setup(); await open();
  const button = await screen.findByRole(actionRole(), { name: 'Reintentar (2 trabajos fallidos)' });
  let resolve!: (plan: ExecutionQueueRetryPlan) => void;
  vi.mocked(workerOperationsApi.getRetryPlan).mockImplementation(() => new Promise(done => { resolve = done; }));
  let refresh!: Promise<void>;
  await act(async () => { refresh = client.invalidateQueries({ queryKey: DOMAIN_QUERIES.executionQueue.keys.retryPlan(id) }); });
  expect(button.getAttribute('aria-disabled')).not.toBe('true');
  expect(screen.queryByText(/Comprobando qué operaciones/)).toBeNull();
  fireEvent.click(button);
  await screen.findByRole('textbox', { name: /^Motivo/ });
  await act(async () => { resolve(getPlan()); await refresh; });
  expect(screen.getByRole('textbox', { name: /^Motivo/ })).toBeTruthy();
});

it('mantiene revisión y observaciones durante un refresco y retira permisos sólo al recibir una nueva respuesta', async () => {
  const { client, getModel } = setup({ status: 'Paused', decisions: true }); await open();
  fireEvent.click(screen.getByRole(actionRole(), { name: 'Aprobar' }));
  const field = await screen.findByRole('textbox', { name: 'Observaciones (opcional)' });
  const approve = screen.getByRole(actionRole(), { name: 'Aprobar' }) as HTMLButtonElement;
  await waitFor(() => expect(approve.disabled).toBe(false));
  fireEvent.change(field, { target: { value: 'Conservar durante el refresco' } });
  let resolve!: (model: AccessChangeTaskDto) => void;
  vi.mocked(accessChangeTasksApi.getById).mockImplementation(() => new Promise(done => { resolve = done; }));
  let refresh!: Promise<void>;
  await act(async () => { refresh = client.invalidateQueries({ queryKey: DOMAIN_QUERIES.accessChangeTasks.keys.domain }); });
  expect(approve.disabled).toBe(false); expect((field as HTMLTextAreaElement).disabled).toBe(false);
  expect(screen.getByText('Antes')).toBeTruthy();
  const model = getModel();
  await act(async () => { resolve({ ...model, approvalRequirements: model.approvalRequirements!.map(flow => ({ ...flow, canApprove: false, canReject: false, decisionBlockReason: 'Ya no es aprobador del nivel' })) }); await refresh; });
  expect(screen.queryByRole(actionRole(), { name: 'Aprobar' })).toBeNull();
  expect((field as HTMLTextAreaElement).value).toBe('Conservar durante el refresco');
});

it('Aplicar ahora pide confirmar antes de enviar y cierra sin resumen después de aplicar', async () => {
  setup({ status: 'Paused', dispatch: true });
  const apply = vi.spyOn(accessChangeTasksApi, 'applyNow').mockResolvedValue([{ id }]);
  await open(); fireEvent.click(screen.getByRole(actionRole(), { name: 'Aplicar ahora' }));
  const dialog = await screen.findByRole('dialog', { name: 'Aplicar cambio de modelo' });
  expect(apply).not.toHaveBeenCalled();
  expect((within(dialog).getByRole('textbox', { name: /^Motivo/ }) as HTMLTextAreaElement).value).toBe('');
  fireEvent.click(within(dialog).getByRole('button', { name: 'Aplicar ahora' }));
  await waitFor(() => expect(apply).toHaveBeenCalledExactlyOnceWith([id], null));
  await expectOperationClosed();
});

it('Reintentar pide motivo y no ejecuta hasta confirmar', async () => {
  const context = setup();
  const retry = vi.spyOn(workerOperationsApi, 'executeItemAction').mockResolvedValue(context.getRoot());
  await open(); fireEvent.click(screen.getByRole(actionRole(), { name: 'Reintentar' }));
  const dialog = await screen.findByRole('menu', { name: 'Confirmar reintento' });
  expect(retry).not.toHaveBeenCalled();
  fireEvent.change(await within(dialog).findByRole('textbox', { name: /^Motivo/ }), { target: { value: 'R' } });
  fireEvent.click(within(dialog).getByRole('button', { name: 'Reintentar' }));
  await waitFor(() => expect(retry).toHaveBeenCalledWith(id, 'retry', 'R'));
  await expectOperationClosed();
  expect(context.notifyPromise).toHaveBeenCalledOnce();
  expect(context.notifyPromise.mock.calls[0][1]).toMatchObject({
    loading: 'Solicitando el reintento…',
    success: 'El reintento quedó programado. El Worker lo procesará en cuanto esté disponible.',
  });
});

it.each(['ScheduledJob', 'ReportGeneration'])('el reintento nativo de %s conserva motivo y no consulta aprobaciones de modelo', async jobType => {
  const context = setup({ worker: 'retry', status: 'Failed', cachedModel: true });
  context.setRoot({ ...context.getRoot(), jobType });
  const retry = vi.spyOn(workerOperationsApi, 'executeItemAction').mockResolvedValue(context.getRoot());
  await open(); fireEvent.click(screen.getByRole(actionRole(), { name: 'Reintentar' }));
  const dialog = await screen.findByRole('menu', { name: 'Confirmar reintento' });
  expect(retry).not.toHaveBeenCalled();
  fireEvent.change(await within(dialog).findByRole('textbox', { name: /^Motivo/ }), { target: { value: 'Recuperar la ejecución' } });
  fireEvent.click(within(dialog).getByRole('button', { name: 'Reintentar' }));
  await waitFor(() => expect(retry).toHaveBeenCalledWith(id, 'retry', 'Recuperar la ejecución'));
  await expectOperationClosed();
  expect(accessChangeTasksApi.getById).not.toHaveBeenCalled();
  expect(workerOperationsApi.getRetryPlan).not.toHaveBeenCalled();
});

it.each(['retry', 'pause', 'resume', 'cancel'] as const)('conserva el motivo del control %s cuando falla y protege su descarte', async action => {
  const context = setup({ worker: action });
  const control = vi.spyOn(workerOperationsApi, 'executeItemAction').mockRejectedValueOnce(new Error('No se pudo aplicar el control'));
  const label = { retry: 'Reintentar', pause: 'Pausar', resume: 'Reanudar', cancel: 'Cancelar tarea' }[action];
  await open();
  fireEvent.click(screen.getByRole('menuitem', { name: label }));
  const reason = await screen.findByRole('textbox', { name: /^Motivo/ });
  fireEvent.change(reason, { target: { value: 'Conservar motivo del control' } });
  fireEvent.click(screen.getByRole('button', { name: label }));
  if (action === 'retry') {
    await expectOperationClosed();
    expect(context.notifyPromise).toHaveBeenCalledOnce();
    expect(control).toHaveBeenCalledExactlyOnceWith(id, action, 'Conservar motivo del control');
    return;
  }
  expect(await screen.findByText('No se pudo aplicar el control')).toBeTruthy();
  expect((reason as HTMLTextAreaElement).value).toBe('Conservar motivo del control');
  expect(control).toHaveBeenCalledExactlyOnceWith(id, action, 'Conservar motivo del control');
  fireEvent.click(screen.getByRole('button', { name: 'Cancelar' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  expect(screen.getByRole('textbox', { name: /^Motivo/ })).toBe(reason);
  await waitFor(() => expect(screen.queryByRole('button', { name: 'Seguir editando' })).toBeNull());
  fireEvent.click(screen.getByRole('button', { name: 'Cancelar' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Descartar' }));
  await expectOperationClosed();
  expect(context.router.state.location.pathname).toBe('/');
});

it('separa cada aprobación con su observación y envía únicamente la decisión elegida', async () => {
  const context = setup({ status: 'Paused', decisions: true });
  const model = context.getModel();
  const flow = model.approvalRequirements![0];
  context.setModel({ ...model, approvalRequirements: [flow, { ...flow, workflowId: 'workflow-2',
    operationLabel: 'Cambio de atributos', policyName: 'Identidad Mod atributos', currentLevel: 2 }] });
  const approve = vi.spyOn(accessChangeTasksApi, 'approve').mockResolvedValue({ id });
  await open(); fireEvent.click(screen.getByRole(actionRole(), { name: 'Aprobar' }));
  const first = await screen.findByRole('group', { name: 'Activación' });
  const second = screen.getByRole('group', { name: 'Cambio de atributos' });
  const firstComment = within(first).getByRole('textbox', { name: 'Observaciones para Activación' });
  const secondComment = within(second).getByRole('textbox', { name: 'Observaciones para Cambio de atributos' });
  fireEvent.change(firstComment, { target: { value: 'Comentario de activación' } });
  fireEvent.change(secondComment, { target: { value: 'Comentario de atributos' } });
  expect((firstComment as HTMLTextAreaElement).value).toBe('Comentario de activación');
  expect(screen.queryByText('Identidad · Modificación de atributos')).toBeNull();
  const button = within(second).getByRole('button', { name: 'Aprobar' }) as HTMLButtonElement;
  await waitFor(() => expect(button.disabled).toBe(false));
  fireEvent.click(button);
  await waitFor(() => expect(approve).toHaveBeenCalledWith(id, 'Comentario de atributos', 'workflow-2', 2, undefined));
  await expectOperationClosed();
});

it.each(['Cancelar', 'Cerrar detalle', 'Escape'])('cancelar recuperación mediante %s descarta una sola vez aun después de un refresco', async closeMethod => {
  const context = setup();
  const recover = vi.spyOn(workerOperationsApi, 'recoverOperability');
  await open(); fireEvent.click(screen.getByRole(actionRole(), { name: 'Permitir nuevos cambios' }));
  const field = await screen.findByRole('textbox', { name: /^Motivo/ });
  fireEvent.change(field, { target: { value: 'Conservar los errores y permitir nuevos cambios' } });
  fireEvent.click(screen.getByRole('checkbox', { name: /^Entiendo que/ }));
  await act(async () => context.client.invalidateQueries({ queryKey: DOMAIN_QUERIES.executionQueue.keys.domain }));
  const close = () => closeMethod === 'Escape' ? fireEvent.keyDown(window, { key: 'Escape' })
    : fireEvent.click(screen.getByRole('button', { name: closeMethod }));
  close(); fireEvent.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  await waitFor(() => expect(screen.queryByRole('button', { name: 'Seguir editando' })).toBeNull());
  expect((field as HTMLTextAreaElement).value).toContain('Conservar los errores');
  expect(screen.getByRole('checkbox', { name: /^Entiendo que/ }).getAttribute('aria-checked')).toBe('true');
  close(); fireEvent.click(await screen.findByRole('button', { name: 'Descartar' }));
  await expectOperationClosed();
  expect(screen.queryByRole('textbox', { name: /^Motivo/ })).toBeNull();
  expect(recover).not.toHaveBeenCalled();
});

it('la recuperación fallida conserva el borrador y la recuperación confirmada conserva la versión elegida sin doble descarte', async () => {
  const context = setup();
  const recover = vi.spyOn(workerOperationsApi, 'recoverOperability').mockRejectedValueOnce(new Error('La versión cambió'))
    .mockResolvedValue(context.getRoot());
  await open(); fireEvent.click(screen.getByRole(actionRole(), { name: 'Permitir nuevos cambios' }));
  const field = await screen.findByRole('textbox', { name: /^Motivo/ });
  fireEvent.change(field, { target: { value: 'Continuar con la incidencia abierta y conservar evidencia' } });
  fireEvent.click(screen.getByRole('checkbox', { name: /^Entiendo que/ }));
  context.setRoot({ ...context.getRoot(), rowVersion: 'VERSION-POSTERIOR' });
  await act(async () => context.client.invalidateQueries({ queryKey: DOMAIN_QUERIES.executionQueue.keys.domain }));
  fireEvent.click(screen.getByRole('button', { name: 'Permitir' }));
  await screen.findByText('La versión cambió');
  expect((field as HTMLTextAreaElement).value).toContain('conservar evidencia');
  fireEvent.click(screen.getByRole('button', { name: 'Permitir' }));
  await expectOperationClosed();
  expect(recover).toHaveBeenLastCalledWith(id, { rowVersion: 'AQ==', reason: 'Continuar con la incidencia abierta y conservar evidencia', acknowledgeOpenIncidents: true });
  expect(screen.queryByRole('button', { name: 'Descartar' })).toBeNull();
});

it.each([
  ['Cerrar detalle', false], ['Cancelar', false], ['Escape', false],
  ['Cerrar detalle', true], ['Cancelar', true], ['Escape', true],
] as const)('cerrar seguimiento con %s y borrador modificado=%s cierra la ventana sin abrir Estado', async (closeMethod, dirty) => {
  const context = setup();
  context.setRoot({ ...context.getRoot(), administrativeClosureScopeVersion: 'SCOPE-ORIGINAL',
    actionCapabilities: { ...context.getRoot().actionCapabilities!, canRecoverOperability: denied, canCloseAdministrative: allowed } });
  const execute = vi.spyOn(workerOperationsApi, 'closeAdministrative');
  await open(); fireEvent.click(screen.getByRole(actionRole(), { name: 'Cerrar seguimiento' }));
  const field = await screen.findByRole('textbox', { name: /^Motivo/ });
  if (dirty) fireEvent.change(field, { target: { value: 'Conservar este motivo' } });
  const close = () => closeMethod === 'Escape' ? fireEvent.keyDown(window, { key: 'Escape' })
    : fireEvent.click(screen.getByRole('button', { name: closeMethod }));
  close();
  if (dirty) {
    fireEvent.click(await screen.findByRole('button', { name: 'Seguir editando' }));
    await waitFor(() => expect(screen.queryByRole('button', { name: 'Seguir editando' })).toBeNull());
    expect((field as HTMLTextAreaElement).value).toBe('Conservar este motivo');
    close(); fireEvent.click(await screen.findByRole('button', { name: 'Descartar' }));
  }
  await expectOperationClosed();
  expect(screen.queryByText('Estado y acciones')).toBeNull();
  expect(execute).not.toHaveBeenCalled();
});

it('ofrece permitir cambios primero, cerrar después y ninguna de ambas cuando ya terminó', async () => {
  const context = setup();
  context.setRoot({ ...context.getRoot(), administrativeClosureScopeVersion: 'SCOPE-ORIGINAL',
    actionCapabilities: { ...context.getRoot().actionCapabilities!, canRecoverOperability: allowed, canCloseAdministrative: allowed } });
  const recovery = vi.spyOn(workerOperationsApi, 'recoverOperability').mockImplementation(async () => {
    context.setRoot({ ...context.getRoot(), rowVersion: 'VERSION-RECUPERADA', administrativeClosureScopeVersion: 'SCOPE-RECUPERADO',
      actionCapabilities: { ...context.getRoot().actionCapabilities!, canRecoverOperability: denied, canCloseAdministrative: allowed } });
    return context.getRoot();
  });
  vi.spyOn(workerOperationsApi, 'closeAdministrative').mockImplementation(async () => {
    context.setRoot({ ...context.getRoot(), actionCapabilities: { ...context.getRoot().actionCapabilities!, canRecoverOperability: denied, canCloseAdministrative: denied } });
    return context.getRoot();
  });
  await open();
  expect(screen.queryByRole(actionRole(), { name: 'Cerrar seguimiento' })).toBeNull();
  fireEvent.click(screen.getByRole(actionRole(), { name: 'Permitir nuevos cambios' }));
  await screen.findByRole('textbox', { name: /^Motivo/ });
  expect(screen.getByRole('checkbox', { name: 'Cerrar también el seguimiento de los fallos actuales' }).getAttribute('aria-checked')).toBe('false');
  fireEvent.change(screen.getByRole('textbox', { name: /^Motivo/ }), { target: { value: 'Continuar con el seguimiento abierto' } });
  fireEvent.click(screen.getByRole('checkbox', { name: /^Entiendo que/ }));
  fireEvent.click(screen.getByRole('button', { name: 'Permitir' }));
  await expectOperationClosed();
  expect(recovery).toHaveBeenCalledExactlyOnceWith(id, { rowVersion: 'AQ==', reason: 'Continuar con el seguimiento abierto', acknowledgeOpenIncidents: true });
  await open();
  expect(screen.queryByRole(actionRole(), { name: 'Permitir nuevos cambios' })).toBeNull();
  fireEvent.click(screen.getByRole(actionRole(), { name: 'Cerrar seguimiento' }));
  fireEvent.change(await screen.findByRole('textbox', { name: /^Motivo/ }), { target: { value: 'Cerrar lo revisado' } });
  fireEvent.click(screen.getByRole('checkbox', { name: /^Entiendo que/ }));
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar seguimiento' }));
  await expectOperationClosed();
  await open();
  expect(screen.queryByRole(actionRole(), { name: 'Permitir nuevos cambios' })).toBeNull();
  expect(screen.queryByRole(actionRole(), { name: 'Cerrar seguimiento' })).toBeNull();
});

it('el tilde de cierre conserva su alcance inicial durante un refresco y un error del servidor', async () => {
  const context = setup();
  context.setRoot({ ...context.getRoot(), administrativeClosureScopeVersion: 'SCOPE-ORIGINAL' });
  const recovery = vi.spyOn(workerOperationsApi, 'recoverOperability').mockRejectedValue(new Error('No se pudo cerrar el seguimiento'));
  const closure = vi.spyOn(workerOperationsApi, 'closeAdministrative');
  await open(); fireEvent.click(screen.getByRole(actionRole(), { name: 'Permitir nuevos cambios' }));
  const field = await screen.findByRole('textbox', { name: /^Motivo/ });
  fireEvent.change(field, { target: { value: 'Conservar la decisión conjunta' } });
  const option = screen.getByRole('checkbox', { name: 'Cerrar también el seguimiento de los fallos actuales' });
  fireEvent.click(option); fireEvent.click(screen.getByRole('checkbox', { name: /^Entiendo que/ }));
  context.setRoot({ ...context.getRoot(), rowVersion: 'NUEVA-VERSION', administrativeClosureScopeVersion: 'NUEVO-SCOPE' });
  await act(async () => context.client.invalidateQueries({ queryKey: DOMAIN_QUERIES.executionQueue.keys.domain }));
  fireEvent.click(screen.getByRole('button', { name: 'Permitir' }));
  await screen.findByText('No se pudo cerrar el seguimiento');
  expect((field as HTMLTextAreaElement).value).toBe('Conservar la decisión conjunta');
  expect(option.getAttribute('aria-checked')).toBe('true');
  expect(recovery).toHaveBeenCalledExactlyOnceWith(id, { rowVersion: 'AQ==', reason: 'Conservar la decisión conjunta',
    acknowledgeOpenIncidents: true, closeFollowUp: true, scopeVersion: 'SCOPE-ORIGINAL' });
  expect(closure).not.toHaveBeenCalled();
});

it('cierra el seguimiento con la versión y alcance originales y conserva el borrador ante refresco', async () => {
  const context = setup();
  context.setRoot({ ...context.getRoot(), administrativeClosureScopeVersion: 'SCOPE-ORIGINAL',
    actionCapabilities: { ...context.getRoot().actionCapabilities!, canRecoverOperability: denied, canCloseAdministrative: allowed } });
  const close = vi.spyOn(workerOperationsApi, 'closeAdministrative').mockRejectedValueOnce(new Error('Cambió el alcance'))
    .mockResolvedValue(context.getRoot());
  await open(); fireEvent.click(screen.getByRole(actionRole(), { name: 'Cerrar seguimiento' }));
  const field = await screen.findByRole('textbox', { name: /^Motivo/ });
  fireEvent.change(field, { target: { value: 'Incidente revisado sin repetir accesos' } });
  fireEvent.click(screen.getByRole('checkbox', { name: /^Entiendo que/ }));
  context.setRoot({ ...context.getRoot(), rowVersion: 'VERSION-NUEVA', administrativeClosureScopeVersion: 'SCOPE-NUEVO' });
  await act(async () => context.client.invalidateQueries({ queryKey: DOMAIN_QUERIES.executionQueue.keys.domain }));
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar seguimiento' }));
  await screen.findByText('Cambió el alcance');
  expect((field as HTMLTextAreaElement).value).toContain('sin repetir accesos');
  expect(close).toHaveBeenLastCalledWith(id, { rowVersion: 'AQ==', scopeVersion: 'SCOPE-ORIGINAL',
    reason: 'Incidente revisado sin repetir accesos', acknowledgeUnchangedOutcome: true });
  fireEvent.click(screen.getByRole('button', { name: 'Cancelar' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  expect((field as HTMLTextAreaElement).value).toContain('sin repetir accesos');
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar seguimiento' }));
  await expectOperationClosed();
  expect(screen.queryByRole('textbox', { name: /^Motivo/ })).toBeNull();
});

it.each([true, false])('usa consulta de respaldo sólo con el canal desconectado y la detiene al finalizar (conectado=%s)', async connected => {
  vi.spyOn(realtime, 'useGovernedOperationsRealtimeConnected').mockReturnValue(connected);
  const context = setup({ status: 'Running' }); await open();
  await screen.findByRole(actionRole(), { name: 'Reintentar (2 trabajos fallidos)' });
  await act(async () => { await context.client.invalidateQueries(); });
  const rootCalls = vi.mocked(workerOperationsApi.getItem).mock.calls.length;
  const modelCalls = vi.mocked(accessChangeTasksApi.getById).mock.calls.length;
  const planCalls = vi.mocked(workerOperationsApi.getRetryPlan).mock.calls.length;
  await act(async () => { await new Promise(resolve => setTimeout(resolve, 5100)); });
  expect(vi.mocked(workerOperationsApi.getItem).mock.calls.length).toBe(rootCalls + (connected ? 0 : 1));
  expect(vi.mocked(accessChangeTasksApi.getById).mock.calls.length).toBe(modelCalls + (connected ? 0 : 1));
  expect(vi.mocked(workerOperationsApi.getRetryPlan).mock.calls.length).toBe(planCalls + (connected ? 0 : 1));
  context.setRoot({ ...context.getRoot(), status: 'Completed', childSummary: null });
  await act(async () => { await context.client.invalidateQueries(); });
  const finalCalls = vi.mocked(workerOperationsApi.getItem).mock.calls.length;
  await act(async () => { await new Promise(resolve => setTimeout(resolve, 11000)); });
  expect(vi.mocked(workerOperationsApi.getItem).mock.calls.length).toBe(finalCalls);
}, 30_000);
