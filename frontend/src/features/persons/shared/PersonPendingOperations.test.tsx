// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { DataGrid } from '@/shared/ui/DataGrid/DataGrid';
import { EntityOperationContext } from '@/shared/governed-operations/EntityOperationContext';
import { governedOperationSummarySchema } from '@/shared/governed-operations/governedOperationSchema';
import { hasActiveGovernedEntityWork } from '@/shared/governed-operations/governedEntityState';
import { governedOperationFallbackInterval } from '@/shared/governed-operations/governedOperationFallback';
import { synchronizeGovernedEntityCollection } from '@/shared/governed-operations/useSynchronizeGovernedEntityCache';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { Person } from '../domain/types/personTypes';
import { getPersonColumns } from './PersonColumns';
import { personTableTestData } from './personsTableTestData';

const personId = '11111111-1111-4111-8111-111111111111';
const movement = governedOperationSummarySchema.parse({
  taskId: '22222222-2222-4222-8222-222222222222', entityType: 'PersonOrganizationalAssignment',
  entityId: '33333333-3333-4333-8333-333333333333', operationType: 'Move', operationLabel: 'Trasladar Unidad/Posición · Identidad',
  actionLabel: 'Traslado',
  elementTypeLabel: 'Posición', elementLabel: 'Posición Analista (Unidad Sucursal 2)', jobType: 'FormalOrganizationLifecycle',
  status: 'Paused', presentationState: 'PendingApproval', summary: 'Traslado solicitado',
  requestedAt: '2026-11-03T00:00:00Z', availableAt: '2026-11-03T00:00:00Z',
  isPending: true, isTerminal: false, applied: false, effectiveState: 'Pending',
  childSummary: { total: 0, active: 0, failed: 0, completed: 0, cancelled: 0 },
});
const account = governedOperationSummarySchema.parse({ ...movement,
  taskId: '44444444-4444-4444-8444-444444444444', entityType: 'Account',
  operationType: 'Deactivate', elementTypeLabel: 'Cuenta', elementLabel: 'Cuenta ana · SQL Server', operationLabel: 'Desactivar Cuenta',
  actionLabel: 'Desactivación',
});
const reconciliation = governedOperationSummarySchema.parse({ ...movement,
  taskId: '77777777-7777-4777-8777-777777777777', entityType: 'Person', entityId: personId,
  operationType: 'Reconcile', jobType: 'AccessModelPersonReconciliation', taskKind: 'WorkerTask',
  elementTypeLabel: 'Accesos de la Identidad', elementLabel: 'Accesos de la Identidad',
  operationLabel: 'Reconciliación de accesos', actionLabel: 'Reconciliar accesos', status: 'Failed',
  presentationState: 'RequiresAttention', summary: 'La reconciliación de accesos falló y bloquea nuevos cambios.',
  isPending: false, isTerminal: true, blocksEntityOperations: true,
});

beforeEach(() => {
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
});
afterEach(() => { cleanup(); vi.restoreAllMocks(); vi.unstubAllGlobals(); });

function table(person: Person, isDeleteDisabled?: (person: Person) => boolean) {
  const open = vi.fn();
  const edit = vi.fn();
  const remove = vi.fn();
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<QueryClientProvider client={client}><MemoryRouter>
    <EntityOperationContext.Provider value={{ open }}>
      <div style={{ width: 1800, height: 500 }}><DataGrid rows={[person]} disableVirtualization
        columns={getPersonColumns({ onView: vi.fn(), onEdit: edit, onDelete: remove, isDeleteDisabled })} /></div>
    </EntityOperationContext.Provider>
  </MemoryRouter></QueryClientProvider>);
  return { open, edit, remove };
}

it('la columna real muestra el traslado y abre la misma tarea sin bloquear la edición de Identidad', async () => {
  const user = userEvent.setup();
  const person = { ...personTableTestData(personId), pendingOperations: [movement] };
  const { open, edit } = table(person);
  const link = await screen.findByRole('link', { name: 'Traslado de posición - Pendiente de aprobación. Ver acciones' });
  expect(link.textContent).toBe('Traslado de posición por aprobar');
  await user.hover(screen.getByText('Traslado de posición por aprobar'));
  expect((await screen.findByRole('tooltip')).textContent).toBe('Posición Analista (Unidad Sucursal 2) · Traslado · Pendiente de aprobación');
  await user.click(link);
  expect(open).toHaveBeenCalledWith(expect.objectContaining({ operation: movement }));
  expect(hasActiveGovernedEntityWork(person)).toBe(false);
  await user.click(screen.getByTitle('Acciones'));
  await user.click(await screen.findByText('Editar'));
  expect(edit).toHaveBeenCalledWith(person);
  expect(screen.queryByText(/Ver en Cuenta|Ver en Puesto/)).toBeNull();
});

it('permite elegir cada pendiente por su elemento conservando su ID original', async () => {
  const user = userEvent.setup();
  const { open } = table({ ...personTableTestData(personId), pendingOperations: [movement, account] });
  await user.click(await screen.findByRole('button', { name: '+1 tarea' }));
  await user.click(await screen.findByRole('menuitem', { name: 'Cuenta - Desactivación - Pendiente de aprobación' }));
  expect(open).toHaveBeenCalledWith(expect.objectContaining({ operation: account }));
});

it.each([
  ['PendingApproval', 'PendingApproval', 'La tarea espera completar las aprobaciones requeridas.', 'Pendiente de aprobación'],
  ['WaitingManual', 'WaitingManual', 'La tarea aprobada espera que una persona seleccione Aplicar ahora o Programar.', 'Espera envío'],
  ['Queued', 'PendingExecution', 'La tarea fue enviada al Worker.', 'Pendiente de ejecución'],
])('el tooltip omite la explicación normal de despacho %s', async (dispatchStatus, presentationState, blockReason, stateLabel) => {
  const user = userEvent.setup();
  const operation = { ...account, presentationState, workerDispatch: {
    group: 'AccessModelChange', mode: 'Manual', status: dispatchStatus, blockReason, policy: '',
    approvalCount: 0, requiredApprovalCount: 1, decidedAt: null, canRetry: false,
  } };
  table({ ...personTableTestData(personId), pendingOperations: [operation] });
  const link = await screen.findByRole('link', { name: `Cuenta - Desactivación - ${stateLabel}. Ver acciones` });
  await user.hover(link.querySelector('.governedTaskPillLabel')!);
  expect((await screen.findByRole('tooltip')).textContent).toBe(`Cuenta ana · SQL Server · Desactivación · ${stateLabel}`);
});

it.each([
  ['Blocked', '', 'Falta completar la dependencia anterior.', 'Falta completar la dependencia anterior.'],
  ['DispatchFailed', '', 'No se pudo reservar la ejecución.', 'No se pudo reservar la ejecución.'],
  ['WaitingManual', 'El Conector no está disponible.', 'La tarea espera envío manual.', 'El Conector no está disponible.'],
])('el tooltip conserva un diagnóstico útil con despacho %s', async (dispatchStatus, errorMessage, blockReason, diagnostic) => {
  const user = userEvent.setup();
  const operation = { ...account, errorMessage, workerDispatch: {
    group: 'AccessModelChange', mode: 'Manual', status: dispatchStatus, blockReason, policy: '',
    approvalCount: 0, requiredApprovalCount: 1, decidedAt: null, canRetry: false,
  } };
  table({ ...personTableTestData(personId), pendingOperations: [operation] });
  await user.hover(await screen.findByText('Cuenta - Desactivación por aprobar'));
  expect((await screen.findByRole('tooltip')).textContent).toBe(`Cuenta ana · SQL Server · Desactivación · Pendiente de aprobación · ${diagnostic}`);
});

it('tres Cuentas pueden repetir la etiqueta breve y se distinguen en tooltip sin mezclar sus tareas', async () => {
  const user = userEvent.setup();
  const accounts = [
    { ...account, operationType: 'Activate', actionLabel: 'Activación', elementLabel: 'Cuenta ana · SQL Server' },
    { ...account, operationType: 'Activate', actionLabel: 'Activación', taskId: '55555555-5555-4555-8555-555555555555', elementLabel: 'Cuenta ana · Windows AD' },
    { ...account, operationType: 'Activate', actionLabel: 'Activación', taskId: '66666666-6666-4666-8666-666666666666', elementLabel: 'Cuenta soporte · SQL Server' },
  ];
  const { open } = table({ ...personTableTestData(personId), pendingOperations: accounts });
  expect(await screen.findByRole('link', { name: 'Cuenta - Activación - Pendiente de aprobación. Ver acciones' })).toBeTruthy();
  await user.click(screen.getByRole('button', { name: '+2 tareas' }));
  const items = await screen.findAllByRole('menuitem', { name: 'Cuenta - Activación - Pendiente de aprobación' });
  expect(items).toHaveLength(2);
  await user.keyboard('{ArrowDown}');
  expect(document.activeElement).toBe(items[0]);
  await user.hover(items[0]);
  expect((await screen.findByRole('tooltip')).textContent).toBe('Cuenta ana · Windows AD · Activación · Pendiente de aprobación');
  await user.keyboard('{ArrowDown}{Enter}');
  expect(open).toHaveBeenCalledWith(expect.objectContaining({ operation: accounts[2] }));
});

it('una tarea propia conserva el bloqueo de edición', async () => {
  const user = userEvent.setup();
  const own = { ...account, entityType: 'Person', entityId: personId, elementTypeLabel: undefined, elementLabel: undefined };
  const person = { ...personTableTestData(personId), governedOperations: [own], pendingOperations: [own] };
  const { edit } = table(person);
  expect(hasActiveGovernedEntityWork(person)).toBe(true);
  await user.click(screen.getByTitle('Acciones'));
  fireEvent.click(await screen.findByText('Editar'));
  expect(edit).not.toHaveBeenCalled();
});

it('una tarea propia bloquea edición y eliminación aunque la página no agregue otro bloqueo', async () => {
  const user = userEvent.setup();
  const own = { ...account, entityType: 'Person', entityId: personId, elementTypeLabel: undefined, elementLabel: undefined };
  const person = { ...personTableTestData(personId), governedOperations: [own], pendingOperations: [own] };
  const pageDeleteBlock = vi.fn(() => false);
  const { edit, remove } = table(person, pageDeleteBlock);

  await user.click(screen.getByTitle('Acciones'));
  fireEvent.click(await screen.findByText('Editar'));
  await user.click(screen.getByTitle('Acciones'));
  fireEvent.click(await screen.findByText('Eliminar'));

  expect(pageDeleteBlock).not.toHaveBeenCalled();
  expect(edit).not.toHaveBeenCalled();
  expect(remove).not.toHaveBeenCalled();
});

it('una reconciliación directa fallida se muestra y bloquea la edición de esa Identidad', async () => {
  const user = userEvent.setup();
  const person = { ...personTableTestData(personId), pendingOperations: [reconciliation] };
  const { open, edit } = table(person);
  expect(hasActiveGovernedEntityWork(person)).toBe(true);
  const link = await screen.findByRole('link', {
    name: /Accesos de la Identidad.*Reconciliar accesos.*Error pendiente de resolución.*Ver acciones/,
  });
  await user.click(link);
  expect(open).toHaveBeenCalledWith(expect.objectContaining({ operation: reconciliation }));
  await user.click(screen.getByTitle('Acciones'));
  fireEvent.click(await screen.findByText('Editar'));
  expect(edit).not.toHaveBeenCalled();
});

it.each([
  ['UpdateConnectors', 'Modificar los Conectores de la Cuenta', 'Conectores'],
  ['UpdateMainAccount', 'Modificar la Cuenta principal de la Identidad', 'Cuenta principal'],
  ['UpdateOwnership', 'Modificar la titularidad de la Cuenta', 'Titularidad'],
])('la operación %s conserva un nombre breve en la celda', async (operationType, operationLabel, action) => {
  table({ ...personTableTestData(personId), pendingOperations: [{ ...account, operationType, operationLabel, actionLabel: undefined }] });
  const link = await screen.findByRole('link', { name: `Cuenta - ${action} - Pendiente de aprobación. Ver acciones` });
  expect(link.textContent).toBe(`Cuenta - ${action} por aprobar`);
});

it('sincroniza sólo el estado operativo entre ficha y tabla y conserva la versión y los datos del borrador', () => {
  const client = new QueryClient();
  const key = [...DOMAIN_QUERIES.persons.keys.table, { page: 3, search: 'Ana' }];
  const person = personTableTestData(personId);
  client.setQueryData(key, { items: [person], total: 41 });
  const serverSnapshot: Person = {
    ...person, firstName: 'Nombre del servidor', rowVersion: 'versión-posterior', pendingOperations: [account],
  };
  synchronizeGovernedEntityCollection(client, DOMAIN_QUERIES.persons.keys.table, serverSnapshot);
  const snapshot = client.getQueryData<{ items: Person[]; total: number }>(key)!;
  expect(snapshot.items[0].pendingOperations).toEqual([account]);
  expect(snapshot.items[0].governedOperations).toEqual([]);
  expect(snapshot.items[0].firstName).toBe(person.firstName);
  expect(snapshot.items[0].rowVersion).toBe(person.rowVersion);
  expect(snapshot.total).toBe(41);
  expect(governedOperationFallbackInterval(snapshot.items[0].pendingOperations)).toBe(15_000);
  expect(hasActiveGovernedEntityWork(snapshot.items[0])).toBe(false);

  synchronizeGovernedEntityCollection(client, DOMAIN_QUERIES.persons.keys.table, { ...person, pendingOperations: [] });
  const completed = client.getQueryData<{ items: Person[] }>(key)!.items[0];
  expect(completed.pendingOperations).toEqual([]);
  expect(governedOperationFallbackInterval(completed.pendingOperations)).toBe(false);
  expect(completed.rowVersion).toBe(person.rowVersion);
  client.clear();
});

it('no reemplaza con una ficha anterior el estado operativo de una tabla recién actualizada', () => {
  const client = new QueryClient();
  const key = [...DOMAIN_QUERIES.persons.keys.table, { page: 1 }];
  const person = { ...personTableTestData(personId), pendingOperations: [] };
  client.setQueryData(key, { items: [person], total: 1 }, { updatedAt: 200 });
  synchronizeGovernedEntityCollection(client, DOMAIN_QUERIES.persons.keys.table,
    { ...person, pendingOperations: [account] }, 'items', 100);
  expect(client.getQueryData<{ items: Person[] }>(key)!.items[0].pendingOperations).toEqual([]);
  synchronizeGovernedEntityCollection(client, DOMAIN_QUERIES.persons.keys.table,
    { ...person, pendingOperations: [account] }, 'items', 300);
  expect(client.getQueryData<{ items: Person[] }>(key)!.items[0].pendingOperations).toEqual([account]);
  client.clear();
});
