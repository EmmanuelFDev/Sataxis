// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import type { AgilePersonPickerProps } from '../../shared/components/AgilePersonPicker';
import type { AgileRolePickerProps } from '../../shared/components/AgileRolePicker';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { api } from '@/services/api';
import * as repository from '../api/agilePersonAssignmentsRepository';
import * as previews from '@/features/persons/agile/api/personAgileAssignmentsRepository';
import { AgilePersonAssignmentCreateModal } from './AgilePersonAssignmentCreateModal';
import type { CreatePersonAgileRoleAssignmentPayload } from '@/features/persons/agile/domain/personAgileAssignment.types';

vi.mock('../../shared/components/AgilePersonPicker', () => ({
  AgilePersonPicker: ({ value, onChange, disabled }: AgilePersonPickerProps) =>
    <button disabled={disabled} onClick={() => onChange({ id: '11111111-1111-4111-8111-111111111111', name: 'Ana Vera', code: '123' })}>
      {value?.name ?? 'Elegir Persona'}
    </button>,
}));
vi.mock('../../shared/components/AgileRolePicker', () => ({
  AgileRolePicker: ({ value, onChange, disabled }: AgileRolePickerProps) =>
    <button disabled={disabled} onClick={() => onChange({ id: '22222222-2222-4222-8222-222222222222', name: 'Analista', code: 'ANA' })}>
      {value?.name ?? 'Elegir Rol'}
    </button>,
}));
vi.mock('@/shared/hooks/usePersonFunctionPolicy', () => ({ usePersonFunctionPolicy: () =>
  ({ data: { allowMultipleSimultaneousPersonFunctions: false }, isError: false }) }));
vi.mock('@/features/access-approval-policy/hooks/useActionExecutionPolicy', () => ({
  useActionExecutionPolicy: () => ({ mode: 'Immediate', isReady: true, operationReasonMode: 'Required', operationReasonRequiredByApproval: false }),
}));
vi.mock('@/features/auth/AuthContext', () => ({ useAuth: () => ({ currentSysUser: null }) }));

let client: QueryClient;
const target = { scope: 'structure' as const, structure: {
  id: '33333333-3333-4333-8333-333333333333', code: 'GUILD', name: 'Guild', structureType: 'Guild' as const,
} };
beforeEach(() => {
  client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  client.setQueryData(['system-time-zone'], { id: 'UTC', ianaId: 'UTC', displayName: 'UTC', currentUtcOffset: '+00:00' });
  vi.spyOn(repository, 'validateAgilePersonAssignmentAvailability').mockResolvedValue(undefined);
  vi.spyOn(previews, 'previewAgileAssignmentAccounts').mockResolvedValue([]);
  vi.spyOn(previews, 'previewPersonAgileAssignmentValidity').mockResolvedValue({
    effectiveValidity: { validFrom: null, validTo: null, hasOverlap: true }, isClipped: false, structureInactive: false,
  });
  vi.spyOn(api, 'raw').mockRejectedValue(new Error('Consulta inesperada de la prueba.'));
  vi.stubGlobal('matchMedia', (query: string) => ({ matches: false, media: query,
    addListener: vi.fn(), removeListener: vi.fn(), addEventListener: vi.fn(), removeEventListener: vi.fn(), dispatchEvent: vi.fn() }));
});
afterEach(() => { cleanup(); client.clear(); vi.restoreAllMocks(); vi.unstubAllGlobals(); });

function open(onSubmit = vi.fn(async (_payload: CreatePersonAgileRoleAssignmentPayload) => true)) {
  const onClose = vi.fn();
  const content = (name = 'Guild') => <MemoryRouter><QueryClientProvider client={client}>
    <AgilePersonAssignmentCreateModal open target={{ ...target, structure: { ...target.structure, name } }}
      onClose={onClose} onSubmit={onSubmit} isSubmitting={false} /><SataxisDialogHost />
  </QueryClientProvider></MemoryRouter>;
  const view = render(content());
  return { ...view, refreshParent: () => view.rerender(content('Guild actualizada')), onClose, onSubmit };
}
function select() {
  fireEvent.click(screen.getByRole('button', { name: 'Elegir Persona' }));
  fireEvent.click(screen.getByRole('button', { name: 'Elegir Rol' }));
}
async function confirm() {
  fireEvent.click(screen.getByRole('button', { name: /^Asignar$/ }));
  const dialog = await screen.findByRole('dialog', { name: 'Asignar estructura Ágil' });
  fireEvent.change(within(dialog).getByRole('textbox'), { target: { value: 'Motivo conservado' } });
  fireEvent.click(within(dialog).getByRole('button', { name: /^Asignar$/ }));
}

it('un alta limpia cierra directamente; una selección conserva el borrador al rechazar descarte', async () => {
  const view = open();
  fireEvent.click(screen.getByRole('button', { name: 'Cancelar' }));
  expect(view.onClose).toHaveBeenCalledOnce(); view.onClose.mockClear();
  select(); view.refreshParent();
  expect(screen.getByRole('button', { name: 'Ana Vera' })).toBeTruthy();
  const unload = new Event('beforeunload', { cancelable: true }); window.dispatchEvent(unload);
  expect(unload.defaultPrevented).toBe(true);
  fireEvent.click(screen.getByRole('button', { name: 'Cancelar' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  await act(async () => { await Promise.resolve(); });
  expect(view.onClose).not.toHaveBeenCalled(); expect(screen.getByRole('button', { name: 'Analista' })).toBeTruthy();
  fireEvent.click(screen.getByRole('button', { name: 'Cancelar' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Descartar' }));
  await waitFor(() => expect(view.onClose).toHaveBeenCalledOnce());
  expect(view.onSubmit).not.toHaveBeenCalled();
});

it('un duplicado fuera de la página impide avanzar y conserva las selecciones al refrescar el padre', async () => {
  vi.mocked(repository.validateAgilePersonAssignmentAvailability).mockRejectedValue(new Error('La Identidad ya tiene una asignación vigente.'));
  const view = open(); select();
  fireEvent.click(screen.getByRole('button', { name: /^Asignar$/ }));
  expect((await screen.findByRole('alert')).textContent).toContain('La Identidad ya tiene una asignación vigente.');
  view.refreshParent();
  expect(screen.getByRole('button', { name: 'Ana Vera' })).toBeTruthy();
  expect(screen.getByRole('button', { name: 'Analista' })).toBeTruthy();
  expect(previews.previewAgileAssignmentAccounts).not.toHaveBeenCalled(); expect(view.onSubmit).not.toHaveBeenCalled();
  expect(view.onClose).not.toHaveBeenCalled();
});

it('un error al guardar conserva motivo y borrador; el éxito cierra sin pedir descarte', async () => {
  const save = vi.fn(async (_payload: CreatePersonAgileRoleAssignmentPayload) => true).mockRejectedValueOnce(new Error('Conflicto de prueba.'));
  const view = open(save); select(); await confirm();
  expect((await screen.findByRole('alert')).textContent).toContain('Conflicto de prueba.');
  view.refreshParent();
  fireEvent.click(screen.getByRole('button', { name: /^Asignar$/ }));
  const dialog = await screen.findByRole('dialog', { name: 'Asignar estructura Ágil' });
  expect(within(dialog).getByDisplayValue('Motivo conservado')).toBeTruthy();
  fireEvent.click(within(dialog).getByRole('button', { name: /^Asignar$/ }));
  await waitFor(() => expect(view.onClose).toHaveBeenCalledOnce());
  expect(save).toHaveBeenCalledTimes(2);
  expect(save.mock.calls[0][0]).toEqual(save.mock.calls[1][0]);
  expect(screen.queryByRole('dialog', { name: 'Cambios sin guardar' })).toBeNull();
});

it('impide cerrar mientras espera disponibilidad y conserva el alta si la consulta falla', async () => {
  let fail: (error: Error) => void = () => {};
  vi.mocked(repository.validateAgilePersonAssignmentAvailability).mockImplementation(() => new Promise<void>((_resolve, reject) => { fail = reject; }));
  const view = open(); select(); fireEvent.click(screen.getByRole('button', { name: /^Asignar$/ }));
  await waitFor(() => expect(repository.validateAgilePersonAssignmentAvailability).toHaveBeenCalledOnce());
  expect(screen.getByRole('button', { name: 'Cancelar' }).hasAttribute('disabled')).toBe(true);
  fireEvent.keyDown(document, { key: 'Escape' }); expect(view.onClose).not.toHaveBeenCalled();
  await act(async () => { fail(new Error('Consulta interrumpida.')); });
  expect((await screen.findByRole('alert')).textContent).toContain('Consulta interrumpida.');
  expect(screen.getByRole('button', { name: 'Ana Vera' })).toBeTruthy(); expect(view.onClose).not.toHaveBeenCalled();
});
