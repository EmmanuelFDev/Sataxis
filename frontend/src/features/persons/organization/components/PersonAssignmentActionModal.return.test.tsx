// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { useState } from 'react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import type { PersonOrganizationalAssignment, PersonOrganizationalMovement } from '../domain/personOrganization.types';
import { PersonAssignmentActionModal } from './PersonAssignmentActionModal';

vi.mock('@/features/access-approval-policy/hooks/useActionExecutionPolicy', () => ({
  useActionExecutionPolicy: () => ({ isReady: true, requiredApprovalCount: 0, operationReasonMode: 'Optional' }),
}));
vi.mock('@/shared/governed-operations/confirmOperationReason', () => ({ confirmOperationReason: vi.fn().mockResolvedValue('Prueba de vuelta') }));
vi.mock('@/features/persons/api/identityGovernanceRepository', () => ({
  previewManualReturnApproval: vi.fn().mockResolvedValue({ flows: [], logicalAccountRequirements: [] }),
  previewMovementApproval: vi.fn().mockResolvedValue({ flows: [], logicalAccountRequirements: [] }),
}));
vi.mock('@/features/organization-units', () => ({ OrganizationUnitSelect: () => null }));
vi.mock('@/features/positions', () => ({ PositionSelect: () => null }));
vi.mock('@/services/systemTimeZone', async importOriginal => ({
  ...await importOriginal<typeof import('@/services/systemTimeZone')>(),
  useSystemTimeZone: () => ({ data: { ianaId: 'America/Argentina/Buenos_Aires' }, isError: false }),
}));

beforeEach(() => {
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
  HTMLElement.prototype.scrollIntoView ??= vi.fn();
});
afterEach(() => { cleanup(); vi.clearAllMocks(); vi.unstubAllGlobals(); });
const assignment: PersonOrganizationalAssignment = {
  id: 'asignacion', rowVersion: 'version', organizationUnitPositionId: 'destino',
  organizationUnitId: 'unidad', organizationUnitName: 'Sucursal 4', positionId: 'asistente', positionName: 'Asistente Operativo',
  isPrimary: true, validFrom: '2020-01-01T00:00:00Z', normalizedStatus: 'Current', statusLabel: 'Vigente',
  isHistorical: false, governedOperations: [],
};
const movement: PersonOrganizationalMovement = {
  id: 'movimiento', sourceAssignmentId: 'origen', targetAssignmentId: assignment.id,
  returnAssignmentId: null, sourceName: 'Sucursal 11 / Cajero', targetName: 'Sucursal 4 / Asistente Operativo',
  startAt: assignment.validFrom!, returnAt: null, rowVersion: 'version', canCancel: false,
  canCompensate: true, cancelledAt: null, compensatedAt: null, hasReturned: false, taskId: 'tarea',
};
function setup(saved = true, closeOnSuccess = false) {
  const onExecute = vi.fn().mockResolvedValue(saved);
  const onClose = vi.fn();
  function Surface() {
    const [open, setOpen] = useState(true);
    return <PersonAssignmentActionModal isOpen={open} actionKind="return" deleteMode="Governed" assignment={assignment}
      movement={movement} onClose={onClose} onExecute={async params => {
        const succeeded = await onExecute(params);
        if (succeeded && closeOnSuccess) setOpen(false);
        return succeeded;
      }} />;
  }
  render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
    <Surface /><SataxisDialogHost />
  </QueryClientProvider>);
  return { onExecute, onClose, form: within(screen.getByRole('dialog', { name: 'Volver a Sucursal 11 / Cajero' })) };
}
async function chooseTiming(label: 'Ahora' | 'Programada') {
  const choice = screen.getByRole('radio', { name: label === 'Programada' ? 'Programar' : 'Ahora' });
  fireEvent.click(choice);
  await waitFor(() => expect(choice.getAttribute('aria-checked')).toBe('true'));
}
const chooseScheduled = () => chooseTiming('Programada');

it('cierra Ahora limpio sin pedir descarte', () => {
  const { form, onClose } = setup();
  fireEvent.click(form.getByRole('button', { name: 'Cancelar' }));
  expect(onClose).toHaveBeenCalledTimes(1);
  expect(screen.queryByRole('button', { name: 'Descartar' })).toBeNull();
});

it('volver al modo inicial sin modificar la fecha retira el estado de cambios', async () => {
  const { form, onClose } = setup();
  await chooseScheduled(); await chooseTiming('Ahora');
  fireEvent.click(form.getByRole('button', { name: 'Cancelar' }));
  expect(onClose).toHaveBeenCalledTimes(1);
  expect(screen.queryByRole('button', { name: 'Descartar' })).toBeNull();
});

it('la X conserva Programada al rechazar el descarte y cierra al aceptarlo', async () => {
  const { form, onClose } = setup();
  const user = userEvent.setup();
  await chooseScheduled();
  await user.click(form.getByTitle('Cerrar'));
  await user.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  expect(onClose).not.toHaveBeenCalled();
  expect(form.getByRole('radio', { name: 'Programar' }).getAttribute('aria-checked')).toBe('true');
  await user.click(form.getByTitle('Cerrar'));
  await user.click(await screen.findByRole('button', { name: 'Descartar' }));
  expect(onClose).toHaveBeenCalledTimes(1);
});

it('un guardado confirmado permite cerrar el borrador sin pedir descarte', async () => {
  const { form, onExecute } = setup(true, true);
  await chooseScheduled();
  fireEvent.click(form.getByRole('button', { name: 'Guardar' }));
  await waitFor(() => expect(onExecute).toHaveBeenCalledTimes(1));
  await waitFor(() => expect(screen.queryByRole('dialog', { name: 'Volver a Sucursal 11 / Cajero' })).toBeNull());
  expect(screen.queryByRole('button', { name: 'Descartar' })).toBeNull();
});

it('abre en Ahora y envía la vuelta sin congelar una fecha de programación', async () => {
  const { form, onExecute } = setup();
  expect(form.getByText('Ahora')).toBeTruthy();
  expect(form.queryByPlaceholderText('HH:mm:ss (24h)')).toBeNull();
  fireEvent.click(form.getByRole('button', { name: 'Guardar' }));
  await waitFor(() => expect(onExecute).toHaveBeenCalledWith(expect.objectContaining({ kind: 'return', effectiveAtIso: undefined })));
});

it('Programada muestra el instante y lo conserva en el comando', async () => {
  const { form, onExecute } = setup();
  await chooseScheduled();
  expect(form.getByPlaceholderText('HH:mm:ss (24h)')).toBeTruthy();
  fireEvent.click(form.getByRole('button', { name: 'Guardar' }));
  await waitFor(() => expect(onExecute).toHaveBeenCalledWith(expect.objectContaining({ kind: 'return', effectiveAtIso: expect.any(String) })));
});

it('Cancelar con una vuelta programada consulta el descarte y permite seguir editando', async () => {
  const { form, onClose } = setup();
  await chooseScheduled();
  fireEvent.click(form.getByRole('button', { name: 'Cancelar' }));
  await screen.findByRole('button', { name: /Seguir editando/i });
  fireEvent.click(screen.getByRole('button', { name: /Seguir editando/i }));
  expect(onClose).not.toHaveBeenCalled();
  expect(form.getByRole('radio', { name: 'Programar' }).getAttribute('aria-checked')).toBe('true');
});

it('rechazar el guardado conserva el modo Programada y la protección del borrador', async () => {
  const { form, onExecute, onClose } = setup(false);
  await chooseScheduled();
  fireEvent.click(form.getByRole('button', { name: 'Guardar' }));
  await waitFor(() => expect(onExecute).toHaveBeenCalledTimes(1));
  fireEvent.click(form.getByRole('button', { name: 'Cancelar' }));
  await screen.findByRole('button', { name: /Seguir editando/i });
  expect(onClose).not.toHaveBeenCalled();
});
