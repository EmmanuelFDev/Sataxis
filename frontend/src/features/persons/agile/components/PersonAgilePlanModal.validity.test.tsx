// @vitest-environment jsdom
import { useState } from 'react';
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { createMemoryRouter, RouterProvider } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { UnsavedChangesNavigationProvider } from '@/shared/hooks/UnsavedChangesNavigationProvider';
import type { PersonAgileRoleAssignmentItem } from '../domain/personAgileAssignment.types';
import { PersonAgilePlanModal } from './PersonAgilePlanModal';

vi.mock('@/shared/hooks/useMediaQuery', () => ({ useMediaQuery: () => false }));
vi.mock('@/features/access-approval-policy/hooks/useActionExecutionPolicy', () => ({
  useActionExecutionPolicy: () => ({ isReady: true, operationReasonMode: 'Hidden', operationReasonRequiredByApproval: false }),
}));
vi.mock('@/shared/governed-operations/useGeneralOperationReasonMode', () => ({ useGeneralOperationReasonMode: () => 'Hidden' }));
vi.mock('./AgileAssignmentValidityWarning', () => ({ AgileAssignmentValidityWarning: () => null }));
vi.mock('@/components/ui/InstantPicker', () => ({
  InstantPicker: ({ value, onChange, disabled }: { value: string; onChange: (value: string) => void; disabled: boolean }) => (
    <input type="text" value={value} onChange={event => onChange(event.target.value)} disabled={disabled} />
  ),
}));

const row: PersonAgileRoleAssignmentItem = {
  id: '11111111-1111-4111-8111-111111111111', personId: '22222222-2222-4222-8222-222222222222',
  rowVersion: 'AAAAAAAAAAE=', personName: 'Ana', employeeNumber: 'QA', email: '', positionName: '', organizationUnitName: '',
  assignmentMode: 'Permanente', structureType: 'Squad', structureId: '33333333-3333-4333-8333-333333333333',
  structureName: 'Pagos', agileRoleId: '44444444-4444-4444-8444-444444444444', agileRoleCode: 'QA', agileRoleName: 'QA',
  validFrom: '2026-11-12T14:00:00Z', validTo: null, status: 'Activo', removalReason: '', removalFailure: '',
  derivedTechnicalPermissionCount: 0, unexpectedTechnicalPermissionCount: 0, soDConflictCount: 0,
  executionQueueItemStatus: '', requiredApprovalCount: 0, governedOperations: [],
};

function Harness() {
  const [open, setOpen] = useState(true);
  const [assignment, setAssignment] = useState(row);
  return <>
    <button type="button" onClick={() => setAssignment({ ...row, rowVersion: 'AAAAAAAAAAI=' })}>Actualizar desde el servidor</button>
    {open ? <PersonAgilePlanModal assignment={assignment} action="editvalidity" onClose={() => setOpen(false)} /> : <p>Editor cerrado</p>}
    <SataxisDialogHost />
  </>;
}

function openEditor() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const router = createMemoryRouter([
    { path: '/', element: <UnsavedChangesNavigationProvider><Harness /></UnsavedChangesNavigationProvider> },
    { path: '/otra', element: <p>Otra pantalla</p> },
  ], { initialEntries: ['/'] });
  render(<QueryClientProvider client={client}><RouterProvider router={router} /></QueryClientProvider>);
  return { editor: within(screen.getByRole('dialog', { name: 'Editar vigencia de la asignación Agile' })), router };
}

afterEach(() => { cleanup(); vi.restoreAllMocks(); });

it('permite cerrar sin confirmar cuando la fecha vuelve al instante original', () => {
  const { editor } = openEditor();
  fireEvent.change(editor.getByRole('textbox'), { target: { value: '2026-11-12T15:00:00Z' } });
  fireEvent.change(editor.getByRole('textbox'), { target: { value: '2026-11-12T11:00:00-03:00' } });
  fireEvent.click(editor.getByRole('button', { name: 'Cancelar' }));
  expect(screen.getByText('Editor cerrado')).toBeTruthy();
  expect(screen.queryByRole('dialog', { name: 'Cambios sin guardar' })).toBeNull();
});

it('conserva las fechas y la versión tras un error y después de rechazar el descarte', async () => {
  const save = vi.spyOn(api, 'post').mockResolvedValueOnce([])
    .mockRejectedValueOnce(new Error('Cambió la versión.'))
    .mockResolvedValueOnce([]).mockResolvedValueOnce({});
  const { editor } = openEditor();
  const validFrom = '2026-11-12T15:00:00Z';
  fireEvent.change(editor.getByRole('textbox'), { target: { value: validFrom } });
  fireEvent.click(editor.getByRole('button', { name: 'Guardar' }));
  expect((await editor.findByRole('alert')).textContent).toContain('Cambió la versión.');
  fireEvent.click(editor.getByRole('button', { name: 'Cancelar' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  expect(editor.getByDisplayValue(validFrom)).toBeTruthy();
  fireEvent.click(screen.getByRole('button', { name: 'Actualizar desde el servidor' }));
  fireEvent.click(editor.getByRole('button', { name: 'Guardar' }));
  expect(await screen.findByText('Editor cerrado')).toBeTruthy();
  expect(save).toHaveBeenLastCalledWith(`/api/agile/personroleassignments/${row.id}/editvalidity`, {
    rowVersion: row.rowVersion, reason: '', effectiveAt: undefined,
    validity: { assignmentMode: 'Permanente', validFrom, validTo: null }, logicalAccountDecisions: [],
  });
});

it('envía la decisión de Cuenta confirmada y la conserva si el guardado falla', async () => {
  const user = userEvent.setup();
  const requirement = {
    applicationId: 'app', applicationName: 'Créditos', connectorId: 'connector', connectorName: 'Directorio',
    effectiveAt: '2030-01-01T00:00:00Z', isReturn: false, status: 'MissingAccount', proposedName: 'cuenta',
    nameIssue: null, previewVersion: 'v-cuenta',
  };
  const save = vi.spyOn(api, 'post').mockResolvedValueOnce([requirement])
    .mockRejectedValueOnce(new Error('Error al guardar.'))
    .mockResolvedValueOnce([requirement]).mockResolvedValueOnce({});
  const { editor } = openEditor();
  const validFrom = '2026-11-12T13:00:00Z';
  fireEvent.change(editor.getByRole('textbox'), { target: { value: validFrom } });
  fireEvent.click(editor.getByRole('button', { name: 'Guardar' }));
  const reviewDialog = () => screen.getByRole('dialog', { name: 'Cuentas para los accesos' });
  await waitFor(() => expect(reviewDialog().parentElement?.parentElement).toBe(document.body));
  const review = within(reviewDialog());
  const choice = 'Resolución de Créditos / Directorio';
  const deferredChoice = () => review.getByRole('radio', { name: /Resolver después/ });
  expect(review.getByRole('radiogroup', { name: choice })).toBeTruthy();
  await user.click(deferredChoice());
  expect(deferredChoice().getAttribute('aria-checked')).toBe('true');
  fireEvent.click(review.getByRole('button', { name: 'Volver' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  expect(deferredChoice().getAttribute('aria-checked')).toBe('true');
  fireEvent.click(review.getByRole('button', { name: 'Continuar' }));
  const confirm = within(await screen.findByRole('dialog', { name: 'Confirmar cambios' }));
  expect(confirm.getByText('Créditos')).toBeTruthy();
  expect(confirm.getByText('Directorio')).toBeTruthy();
  expect(confirm.getByText('Resolver después (tarea pendiente)')).toBeTruthy();
  expect(save).toHaveBeenCalledTimes(1);
  fireEvent.click(confirm.getByRole('button', { name: 'Guardar' }));
  expect((await editor.findByRole('alert')).textContent).toContain('Error al guardar.');
  expect(editor.getByDisplayValue(validFrom)).toBeTruthy();
  fireEvent.click(editor.getByRole('button', { name: 'Guardar' }));
  await waitFor(() => expect(reviewDialog().parentElement?.parentElement).toBe(document.body));
  const retry = within(reviewDialog());
  expect(retry.getByRole('radio', { name: /Resolver después/ }).getAttribute('aria-checked')).toBe('true');
  fireEvent.click(retry.getByRole('button', { name: 'Continuar' }));
  fireEvent.click(within(await screen.findByRole('dialog', { name: 'Confirmar cambios' })).getByRole('button', { name: 'Guardar' }));
  expect(await screen.findByText('Editor cerrado')).toBeTruthy();
  expect(save).toHaveBeenLastCalledWith(`/api/agile/personroleassignments/${row.id}/editvalidity`, expect.objectContaining({
    rowVersion: row.rowVersion, validity: { assignmentMode: 'Permanente', validFrom, validTo: null },
    logicalAccountDecisions: [{ applicationId: 'app', connectorId: 'connector', isReturn: false,
      previewVersion: 'v-cuenta', mode: 'Deferred' }],
  }));
});

it('guarda la vigencia con una Cuenta automática sin abrir una confirmación adicional', async () => {
  const save = vi.spyOn(api, 'post').mockResolvedValueOnce([{
    applicationId: 'app', applicationName: 'Créditos', connectorId: 'connector', connectorName: 'Directorio',
    effectiveAt: '2030-01-01T00:00:00Z', isReturn: false, status: 'ReusableAccount', proposedName: 'ana',
    nameIssue: null, previewVersion: 'current-version', reusableAccountId: 'account', automaticExistingLink: true,
    candidates: [{ accountId: 'account', username: 'ana', domain: 'BANCO', canLinkAutomatically: true }],
  }]).mockResolvedValueOnce({});
  const { editor } = openEditor();
  const validFrom = '2026-11-12T13:00:00Z';
  fireEvent.change(editor.getByRole('textbox'), { target: { value: validFrom } });
  fireEvent.click(editor.getByRole('button', { name: 'Guardar' }));
  expect(await screen.findByText('Editor cerrado')).toBeTruthy();
  expect(screen.queryByRole('dialog', { name: 'Cuentas para los accesos' })).toBeNull();
  expect(screen.queryByRole('dialog', { name: 'Confirmar cambios' })).toBeNull();
  expect(save).toHaveBeenLastCalledWith(`/api/agile/personroleassignments/${row.id}/editvalidity`, {
    rowVersion: row.rowVersion, reason: '', effectiveAt: undefined,
    validity: { assignmentMode: 'Permanente', validFrom, validTo: null },
    logicalAccountDecisions: [{ applicationId: 'app', connectorId: 'connector', isReturn: false,
      previewVersion: 'current-version', mode: 'Reuse', existingAccountId: 'account' }],
  });
});

it('sólo permite navegar fuera del editor después de aceptar el descarte', async () => {
  const { editor, router } = openEditor();
  const validFrom = '2026-11-12T15:00:00Z';
  fireEvent.change(editor.getByRole('textbox'), { target: { value: validFrom } });
  await act(() => router.navigate('/otra'));
  fireEvent.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  expect(editor.getByDisplayValue(validFrom)).toBeTruthy();
  expect(router.state.location.pathname).toBe('/');
  await act(() => router.navigate('/otra'));
  fireEvent.click(await screen.findByRole('button', { name: 'Descartar' }));
  expect(await screen.findByText('Otra pantalla')).toBeTruthy();
});
