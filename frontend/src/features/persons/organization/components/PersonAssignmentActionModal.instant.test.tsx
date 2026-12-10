// @vitest-environment jsdom
import { useState } from 'react';
import { act, cleanup, fireEvent, render, renderHook, screen, waitFor, within } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter, RouterProvider } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { UnsavedChangesNavigationProvider } from '@/shared/hooks/UnsavedChangesNavigationProvider';
import { systemTimeZoneQueryKey } from '@/services/systemTimeZone';
import { previewManualReturnApproval, previewMovementApproval } from '@/features/persons/api/identityGovernanceRepository';
import type { PersonOrganizationalAssignment, PersonOrganizationalMovement } from '../domain/personOrganization.types';
import { PersonAssignmentActionModal, type OrgAssignmentModalAction, type PersonAssignmentActionParams } from './PersonAssignmentActionModal';
import { usePersonAssignmentActionValidation } from '../hooks/usePersonAssignmentActionValidation';

vi.mock('@/features/access-approval-policy/hooks/useActionExecutionPolicy', () => ({
  useActionExecutionPolicy: () => ({ isReady: true, requiredApprovalCount: 0,
    operationReasonMode: 'Hidden', operationReasonRequiredByApproval: false }),
}));
vi.mock('@/features/persons/api/identityGovernanceRepository', () => ({
  previewManualReturnApproval: vi.fn(), previewMovementApproval: vi.fn(),
}));
vi.mock('@/features/organization-units', () => ({
  OrganizationUnitSelect: ({ onChange }: { onChange: (id: string) => void }) =>
    <button type="button" onClick={() => onChange('north')}>Elegir Norte</button>,
}));
vi.mock('@/features/positions', () => ({
  PositionSelect: ({ onChange }: { onChange: (id: string, option: { organizationUnitPositionId: string }) => void }) =>
    <button type="button" onClick={() => onChange('executive', { organizationUnitPositionId: 'north-executive' })}>Elegir Ejecutivo</button>,
}));

const assignmentStartAt = '2020-01-01T12:00:00Z';
const assignment: PersonOrganizationalAssignment = {
  id: 'assignment', rowVersion: 'original', organizationUnitPositionId: 'central-cashier',
  organizationUnitId: 'central', organizationUnitName: 'Centro', positionId: 'cashier', positionName: 'Cajero',
  isPrimary: true, validFrom: assignmentStartAt, normalizedStatus: 'Current', statusLabel: 'Vigente',
  isHistorical: false, governedOperations: [],
};
const movement: PersonOrganizationalMovement = {
  id: 'movement', rowVersion: 'movement-original', sourceAssignmentId: 'source', targetAssignmentId: 'assignment',
  sourceName: 'Centro / Cajero', targetName: 'Norte / Ejecutivo', startAt: assignmentStartAt,
  returnAssignmentId: null, returnAt: null, canCancel: false, canCompensate: true,
  cancelledAt: null, compensatedAt: null, hasReturned: false, taskId: 'task',
};
const initialNow = Date.parse('2032-06-15T12:00:00Z');
const clients: QueryClient[] = [];

function enterTime(input: HTMLElement, digits: string) {
  fireEvent.focus(input);
  for (const key of digits) fireEvent.keyDown(input, { key });
}

function openEditor(kind: OrgAssignmentModalAction = 'move', validFrom = assignmentStartAt) {
  let now = initialNow;
  vi.spyOn(Date, 'now').mockImplementation(() => now);
  vi.mocked(previewMovementApproval).mockResolvedValue({ flows: [], logicalAccountRequirements: [] });
  vi.mocked(previewManualReturnApproval).mockResolvedValue({ flows: [], logicalAccountRequirements: [] });
  const execute = vi.fn<(params: PersonAssignmentActionParams) => Promise<boolean>>().mockResolvedValue(false);
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  clients.push(client);
  client.setQueryData(systemTimeZoneQueryKey, {
    id: 'Argentina Standard Time', ianaId: 'America/Argentina/Buenos_Aires', displayName: 'Buenos Aires',
    currentUtcOffset: '-03:00', utcNow: new Date(initialNow).toISOString(), localNow: '2032-06-15T09:00:00',
  });
  function Harness() {
    const [open, setOpen] = useState(true);
    const [row, setRow] = useState({ ...assignment, validFrom });
    return <>
      <button onClick={() => setRow({ ...row, rowVersion: 'refreshed' })}>Refrescar asignación</button>
      {open ? <PersonAssignmentActionModal isOpen actionKind={kind} assignment={row}
        movement={kind === 'return' ? movement : undefined} deleteMode="Governed" onClose={() => setOpen(false)}
        onExecute={async params => { const saved = await execute(params); if (saved) setOpen(false); return saved; }} />
        : <p>Formulario cerrado</p>}
      <SataxisDialogHost />
    </>;
  }
  const router = createMemoryRouter([
    { path: '/', element: <UnsavedChangesNavigationProvider><Harness /></UnsavedChangesNavigationProvider> },
    { path: '/otra', element: <p>Otra pantalla</p> },
  ]);
  render(<QueryClientProvider client={client}><RouterProvider router={router} /></QueryClientProvider>);
  const title = kind === 'return' ? 'Volver a Centro / Cajero' : 'Mover Posición primaria';
  const dialog = () => within(screen.getByRole('dialog', { name: title }));
  const destination = () => {
    fireEvent.click(dialog().getByRole('button', { name: 'Elegir Norte' }));
    fireEvent.click(dialog().getByRole('button', { name: 'Elegir Ejecutivo' }));
  };
  return { execute, router, dialog, destination, advance: (minutes: number) => { now += minutes * 60_000; } };
}

afterEach(() => { cleanup(); clients.splice(0).forEach(client => client.clear()); vi.restoreAllMocks(); vi.clearAllMocks(); });

it.each(['move', 'return'] as const)('conserva Ahora durante la espera del formulario y la confirmación de %s', async kind => {
  const form = openEditor(kind);
  expect(form.dialog().getByRole('radio', { name: 'Ahora' }).getAttribute('aria-checked')).toBe('true');
  if (kind === 'move') form.destination();
  form.advance(20);
  fireEvent.click(form.dialog().getByRole('button', { name: 'Guardar' }));
  const confirm = within((await screen.findByRole('button', { name: 'Volver' })).closest('[role="dialog"]')!);
  expect(confirm.getByText(/^Se solicitará/).textContent).toContain('cuando se aplique');
  form.advance(25);
  fireEvent.click(confirm.getByRole('button', { name: 'Guardar' }));
  await waitFor(() => expect(form.execute).toHaveBeenCalledWith(expect.objectContaining({
    effectiveAtIso: undefined, useCurrentTime: kind === 'move' ? true : undefined,
    rowVersion: kind === 'move' ? 'original' : 'movement-original',
  })));
  const preview = kind === 'move' ? previewMovementApproval : previewManualReturnApproval;
  expect(preview).toHaveBeenCalledWith(kind === 'move' ? 'assignment' : 'movement', expect.objectContaining({ effectiveAt: undefined }));
});

it('conserva el instante programado al alternar, y la versión original después de refrescar', async () => {
  const form = openEditor();
  form.destination();
  fireEvent.click(form.dialog().getByRole('radio', { name: 'Programar' }));
  const time = await form.dialog().findByDisplayValue('09:05:00');
  enterTime(time, '113045');
  fireEvent.click(form.dialog().getByRole('radio', { name: 'Ahora' }));
  form.advance(10);
  fireEvent.click(screen.getByRole('button', { name: 'Refrescar asignación' }));
  fireEvent.click(form.dialog().getByRole('radio', { name: 'Programar' }));
  expect(await form.dialog().findByDisplayValue('11:30:45')).toBeTruthy();
  fireEvent.click(form.dialog().getByRole('button', { name: 'Guardar' }));
  const confirm = within((await screen.findByRole('button', { name: 'Volver' })).closest('[role="dialog"]')!);
  fireEvent.click(confirm.getByRole('button', { name: 'Guardar' }));
  await waitFor(() => expect(form.execute).toHaveBeenCalledWith(expect.objectContaining({
    effectiveAtIso: '2032-06-15T14:30:45.000Z', useCurrentTime: false, rowVersion: 'original',
  })));
  expect(previewMovementApproval).toHaveBeenCalledWith('assignment', expect.objectContaining({
    effectiveAt: '2032-06-15T14:30:45.000Z', useCurrentTime: false, rowVersion: 'original',
  }));
});

it('rechaza una programación vencida y permite corregirla con Ahora', async () => {
  const form = openEditor();
  form.destination();
  fireEvent.click(form.dialog().getByRole('radio', { name: 'Programar' }));
  await form.dialog().findByDisplayValue('09:05:00');
  form.advance(10);
  fireEvent.click(form.dialog().getByRole('button', { name: 'Guardar' }));
  expect((await form.dialog().findByRole('alert')).textContent).toContain('ya pasaron');
  expect(previewMovementApproval).not.toHaveBeenCalled();
  fireEvent.click(form.dialog().getByRole('radio', { name: 'Ahora' }));
  fireEvent.click(form.dialog().getByRole('button', { name: 'Guardar' }));
  await screen.findByRole('button', { name: 'Volver' });
  expect(previewMovementApproval).toHaveBeenCalledWith('assignment', expect.objectContaining({ useCurrentTime: true }));
});

it.each(['move', 'return'] as const)('el valor inicial y volver a Ahora no producen falsos cambios en %s', async kind => {
  const form = openEditor(kind);
  fireEvent.click(form.dialog().getByRole('radio', { name: 'Programar' }));
  await form.dialog().findByDisplayValue('09:05:00');
  fireEvent.click(form.dialog().getByRole('radio', { name: 'Ahora' }));
  fireEvent.click(form.dialog().getByRole('button', { name: 'Cancelar' }));
  expect(await screen.findByText('Formulario cerrado')).toBeTruthy();
  expect(screen.queryByRole('dialog', { name: 'Cambios sin guardar' })).toBeNull();
});

it('protege la modalidad y fecha programadas al cerrar y al navegar, con una sola confirmación', async () => {
  const form = openEditor();
  fireEvent.click(form.dialog().getByRole('radio', { name: 'Programar' }));
  const time = await form.dialog().findByDisplayValue('09:05:00');
  enterTime(time, '102233');
  fireEvent.click(form.dialog().getByRole('button', { name: 'Cancelar' }));
  let discard = within(await screen.findByRole('dialog', { name: 'Cambios sin guardar' }));
  expect(screen.getAllByRole('dialog', { name: 'Cambios sin guardar' })).toHaveLength(1);
  await userEvent.click(discard.getByRole('button', { name: 'Seguir editando' }));
  expect(form.dialog().getByDisplayValue('10:22:33')).toBeTruthy();
  await act(async () => { await form.router.navigate('/otra'); });
  discard = within(await screen.findByRole('dialog', { name: 'Cambios sin guardar' }));
  await userEvent.click(discard.getByRole('button', { name: 'Seguir editando' }));
  expect(form.router.state.location.pathname).toBe('/');
  expect(form.dialog().getByDisplayValue('10:22:33')).toBeTruthy();
  fireEvent.click(form.dialog().getByRole('button', { name: 'Cancelar' }));
  discard = within(await screen.findByRole('dialog', { name: 'Cambios sin guardar' }));
  fireEvent.click(discard.getByRole('button', { name: 'Descartar' }));
  expect(await screen.findByText('Formulario cerrado')).toBeTruthy();
});

it('conserva Ahora y el destino si falla el guardado; permite cerrar tras guardar correctamente', async () => {
  const form = openEditor();
  form.destination();
  form.execute.mockRejectedValueOnce(new Error('Cambió el servidor.')).mockResolvedValueOnce(true);
  for (let attempt = 0; attempt < 2; attempt++) {
    form.advance(15);
    fireEvent.click(form.dialog().getByRole('button', { name: 'Guardar' }));
    const confirm = within((await screen.findByRole('button', { name: 'Volver' })).closest('[role="dialog"]')!);
    fireEvent.click(confirm.getByRole('button', { name: 'Guardar' }));
    if (attempt === 0) {
      expect((await form.dialog().findByRole('alert')).textContent).toContain('Cambió el servidor.');
      expect(form.dialog().getByRole('radio', { name: 'Ahora' }).getAttribute('aria-checked')).toBe('true');
    }
  }
  expect(await screen.findByText('Formulario cerrado')).toBeTruthy();
  expect(screen.queryByRole('dialog', { name: 'Cambios sin guardar' })).toBeNull();
});

it('deshabilita Ahora si la asignación todavía no comenzó', async () => {
  const form = openEditor('move', '2032-06-16T12:00:00Z');
  expect(form.dialog().getByRole('radio', { name: 'Ahora' }).getAttribute('aria-disabled')).toBe('true');
  expect(form.dialog().getByRole('radio', { name: 'Programar' }).getAttribute('aria-checked')).toBe('true');
  expect(await form.dialog().findByDisplayValue('09:00:01')).toBeTruthy();
  expect(form.dialog().getByText(/Esta asignación todavía no comenzó/)).toBeTruthy();
});

it('vuelve a validar el retorno temporal contra Ahora después de esperar', async () => {
  const clock = vi.spyOn(Date, 'now').mockReturnValue(initialNow);
  const { result } = renderHook(() => usePersonAssignmentActionValidation({
    assignmentIsPrimary: true, assignmentRowVersion: 'original', assignmentPairId: 'central-cashier',
    assignmentValidFrom: assignment.validFrom,
  }));
  const values = { actionKind: 'move' as const, moveUnitId: 'north', movePositionId: 'executive',
    targetPairId: 'north-executive', effectiveAt: '', useCurrentTime: true, isTemporary: true,
    returnAt: '2032-06-15T12:05:00Z', reason: '' };
  act(() => { expect(result.current.validate(values)).toBe(true); });
  clock.mockReturnValue(initialNow + 10 * 60_000);
  act(() => { expect(result.current.validate(values)).toBe(false); });
  expect(result.current.fieldErrors.returnAt).toContain('posterior al inicio');
});

it('permite elegir desde toda la tarjeta y cambiar la modalidad con el teclado', async () => {
  const form = openEditor();
  const user = userEvent.setup();
  await user.click(form.dialog().getByText('En una fecha y hora elegidas'));
  expect(await form.dialog().findByDisplayValue('09:05:00')).toBeTruthy();
  expect(form.dialog().getByRole('radio', { name: 'Programar' }).getAttribute('aria-checked')).toBe('true');
  await user.click(form.dialog().getByText('Al aplicarse la solicitud'));
  const now = form.dialog().getByRole('radio', { name: 'Ahora' });
  expect(now.getAttribute('aria-checked')).toBe('true');
  now.focus();
  await user.keyboard('{ArrowRight}');
  expect(form.dialog().getByRole('radio', { name: 'Programar' }).getAttribute('aria-checked')).toBe('true');
});
