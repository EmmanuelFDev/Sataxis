// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { createMemoryRouter, RouterProvider, MemoryRouter } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import userEvent from '@testing-library/user-event';
import { UnsavedChangesNavigationProvider } from '@/shared/hooks/UnsavedChangesNavigationProvider';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { EntityOperationContextProvider } from '@/shared/governed-operations/EntityOperationContextProvider';
import { GovernedOperationStatusCell } from '@/shared/ui/GovernedOperationStatusPill/GovernedOperationStatusCell';
import { governedOperationSummarySchema } from '@/shared/governed-operations/governedOperationSchema';
import * as toastNotifications from '@/shared/hooks/useToastNotification';
import { api } from '@/services/api';
import { accessRemediationTasksApi } from '@/features/access-change-tasks/api/accessRemediationTasksApi';
import type { AccessRemediationOperationalRowDto } from '@/features/access-change-tasks/api/accessRemediationTasks.dto';
import { mapAccessRemediationTask } from '@/features/access-change-tasks/domain/accessRemediationTask.mapper';
import { AccessRemediationActionDialog } from '@/features/access-change-tasks/components/controls/AccessRemediationActionDialog';
import './AccessRemediationEntityOperationDialog';
import { AccessRemediationStatusContent } from './AccessRemediationStatusContent';

vi.mock('@/shared/governed-operations/useGeneralOperationReasonMode', () => ({
  useGeneralOperationReasonMode: () => 'Required',
}));
HTMLElement.prototype.scrollIntoView ??= vi.fn();
afterEach(() => { cleanup(); vi.restoreAllMocks(); });

const id = '11111111-1111-4111-8111-111111111111';
const no = { allowed: false, visible: false, blockReason: 'Sin permiso' };
const yes = { allowed: true, visible: true, blockReason: '' };
function dto(overrides: Partial<AccessRemediationOperationalRowDto> = {}): AccessRemediationOperationalRowDto {
  return { id, rowVersion: 'AQ==', status: 'Failed', executionQueueStatus: 'Failed', isAutomatic: true,
    remediationType: 'GovernedApplicationConnectorAccountRecipientSynchronization',
    requiredApprovalCount: 0, approvalCount: 0, workerDispatch: null,
    actionCapabilities: { canApprove: no, canReject: no, canAssign: no, canQueue: yes, canObserve: no,
      canRecoverSap: no, canCompleteManual: no, canRegisterException: no, canVerify: no, canRecalculate: no,
      canReopen: no, canBulkSelect: yes }, ...overrides };
}

it('la ficha conserva el fallo histórico e informa el seguimiento cerrado sin mostrarlo como bloqueo pendiente', () => {
  vi.spyOn(api, 'raw').mockResolvedValue({ ianaId: 'America/Buenos_Aires' });
  const task = mapAccessRemediationTask(dto({ administrativeClosure: { version: 1, executionQueueItemId: id,
    closedBySysUserId: '22222222-2222-4222-8222-222222222222', closedAt: '2026-11-25T20:00:00Z',
    reason: 'Lote revisado', scopeVersion: 'alcance', failedJobs: 2 },
    errorMessage: 'La sincronización tuvo consultas fallidas.', queueBlockReason: 'Consultas anteriores incompletas',
    synchronizationPrerequisites: [{ taskId: id, taskNumber: 'CONSULTA-ANTERIOR', status: 'Failed', message: 'Fallo anterior' }] }));
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  render(<QueryClientProvider client={client}><MemoryRouter><AccessRemediationStatusContent task={task} /></MemoryRouter></QueryClientProvider>);
  expect(screen.getByText('Seguimiento cerrado. Se conserva el fallo original.')).toBeTruthy();
  expect(screen.getByText('Lote revisado')).toBeTruthy();
  expect(screen.getByText('La sincronización tuvo consultas fallidas.')).toBeTruthy();
  expect(screen.queryByText('Consultas anteriores incompletas')).toBeNull();
  expect(screen.queryByRole('region', { name: 'Consultas bloqueantes' })).toBeNull();
});

function setup({ readOnly = false, row = dto() } = {}) {
  const notifications = toastNotifications.useToastNotification();
  const notifySuccess = vi.fn();
  const notifyError = vi.fn();
  const notifyPromise = vi.fn(async (promise: Promise<unknown>) => {
    try { return await promise; } catch { return false; }
  });
  vi.spyOn(toastNotifications, 'useToastNotification').mockReturnValue({
    ...notifications,
    notifySuccess,
    notifyError,
    notifyPromise: notifyPromise as unknown as typeof notifications.notifyPromise,
  });
  vi.spyOn(api, 'raw').mockResolvedValue({ ianaId: 'America/Buenos_Aires' });
  vi.spyOn(accessRemediationTasksApi, 'getById').mockResolvedValue(row);
  const queue = vi.spyOn(accessRemediationTasksApi, 'queue').mockResolvedValue({});
  const operation = governedOperationSummarySchema.parse({ taskId: id, entityType: 'AccessRemediationTask',
    taskKind: 'AccessRemediationTask', entityId: id, operationType: 'Synchronize', operationLabel: 'Sincronizar acceso de la Aplicación',
    jobType: 'AccessRemediationExecution', status: row.status, presentationState: 'RequiresAttention',
    summary: 'La sincronización requiere revisar el fallo.', applied: false, effectiveState: 'Pending',
    requestedAt: '2026-11-25T12:35:00Z', availableAt: '2026-11-25T12:35:00Z',
    canManageFromContext: !readOnly, isPending: false, isTerminal: true,
    childSummary: { total: 0, active: 0, failed: 0, completed: 0, cancelled: 0 } });
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 }, mutations: { retry: false } } });
  const router = createMemoryRouter([{ path: '*', element: <UnsavedChangesNavigationProvider>
    <QueryClientProvider client={client}><EntityOperationContextProvider><SataxisDialogHost />
      <GovernedOperationStatusCell operations={[operation]} />
    </EntityOperationContextProvider></QueryClientProvider>
  </UnsavedChangesNavigationProvider> }]);
  render(<RouterProvider router={router} />);
  return { queue, notifySuccess, notifyError, notifyPromise };
}

it('cierra inmediatamente al reintentar y conserva el resultado únicamente en el toast', async () => {
  const context = setup();
  context.queue.mockRejectedValueOnce(new Error('El destino sigue sin responder.'));
  fireEvent.click(screen.getByRole('link', { name: /Ver acciones/ }));
  fireEvent.click(await screen.findByRole('menuitem', { name: 'Reintentar' }));
  expect(await screen.findByRole('heading', { name: 'Reintentar operación' })).toBeTruthy();
  const submit = screen.getByRole('button', { name: 'Reintentar' });
  expect((submit as HTMLButtonElement).disabled).toBe(true);
  fireEvent.change(screen.getByRole('textbox', { name: /^Motivo/ }), { target: { value: 'Revisada la conexión de prueba' } });
  fireEvent.click(submit);
  expect(context.notifyPromise).toHaveBeenCalledWith(expect.any(Promise), {
    loading: 'Solicitando el reintento…',
    success: 'El reintento quedó enviado al Worker.',
    errorMessage: 'No se pudo solicitar el reintento',
  }, { presentation: 'toast' });
  await waitFor(() => expect(screen.queryByRole('menu', { name: 'Confirmar reintento' })).toBeNull());
  await waitFor(() => expect(context.notifyPromise).toHaveReturned());
  expect(context.queue).toHaveBeenCalledExactlyOnceWith(id, { operationReason: 'Revisada la conexión de prueba' });
  expect(screen.queryByRole('textbox', { name: /^Motivo/ })).toBeNull();
  expect(context.notifySuccess).not.toHaveBeenCalled();
  expect(context.notifyError).not.toHaveBeenCalled();
});

it('el formulario de reintento conserva el Motivo al rechazar el descarte y cierra al aceptarlo', async () => {
  const user = userEvent.setup();
  const context = setup();
  await user.click(screen.getByRole('link', { name: /Ver acciones/ }));
  await user.click(await screen.findByRole('menuitem', { name: 'Reintentar' }));
  fireEvent.change(await screen.findByRole('textbox', { name: /^Motivo/ }), { target: { value: 'Conservar borrador' } });
  await user.click(screen.getByRole('button', { name: 'Cancelar' }));
  await user.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  await waitFor(() => expect(screen.queryByRole('button', { name: 'Seguir editando' })).toBeNull());
  expect((screen.getByRole('textbox', { name: /^Motivo/ }) as HTMLTextAreaElement).value).toBe('Conservar borrador');
  await user.click(screen.getByRole('button', { name: 'Cancelar' }));
  await user.click(await screen.findByRole('button', { name: 'Descartar' }));
  await waitFor(() => expect(screen.queryByRole('heading', { name: 'Reintentar operación' })).toBeNull());
  expect(context.queue).not.toHaveBeenCalled();
});

it.each([true, false])('una celda de consulta no concede reintento (restricción local=%s)', async local => {
  setup({ readOnly: !local, row: local ? dto({ actionCapabilities: { ...dto().actionCapabilities!, canQueue: no } }) : dto() });
  fireEvent.click(screen.getByRole('link', { name: local ? /Ver acciones/ : /Ver estado/ }));
  await screen.findByRole('menuitem', { name: 'Ver estado' });
  expect(screen.queryByRole('menuitem', { name: /Reintentar|Enviar al Worker/ })).toBeNull();
});

it.each([
  ['Failed', null, 'Reintentar operación', 'Reintentar'],
  ['Approved', { canRetry: true }, 'Reintentar despacho al Worker', 'Reintentar despacho'],
  ['Approved', null, 'Enviar operación al Worker', 'Enviar al Worker'],
] as const)('el diálogo completo conserva la misma acción para %s/%j', async (status, workerDispatch, title, label) => {
  const task = mapAccessRemediationTask(dto({ status, workerDispatch }));
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<QueryClientProvider client={client}><AccessRemediationActionDialog dialog={{ action: 'queue', task }}
    form={{ comment: 'Revisar y reintentar', responsibleSysUserId: '', resultSummary: '', evidenceReference: '', expiresAt: '', remoteExecutionFinished: false }}
    responsibleUsers={[]} dispatchReasonMode="Required" onChange={vi.fn()} onCancel={vi.fn()} onSubmit={vi.fn()} />
  </QueryClientProvider>);
  expect(screen.getByRole('heading', { name: title })).toBeTruthy();
  expect((screen.getByRole('button', { name: label }) as HTMLButtonElement).disabled).toBe(false);
});
