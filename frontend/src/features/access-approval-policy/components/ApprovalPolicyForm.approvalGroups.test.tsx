// @vitest-environment jsdom
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render as rtlRender, screen, waitFor, within } from '@testing-library/react';
import type { ReactElement, ReactNode } from 'react';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import type { ActionExecutionPolicy, ActionGovernancePolicy } from '../domain/accessApprovalPolicyTypes';
import { ApprovalPolicyForm } from './ApprovalPolicyForm';
import { selectPolicyOperation, withPolicyAdministrationPolicies } from './approvalPolicyTestCatalog';

vi.mock('@/services/api', async importOriginal => {
  const original = await importOriginal<typeof import('@/services/api')>();
  return { ...original, api: { ...original.api, raw: vi.fn() } };
});

const groupOption = { id: 'group-1', type: 'Group', name: 'Aprobadores', description: 'Grupo de prueba', isActive: true };

function mockApproverOptions(items = [groupOption]) {
  vi.mocked(api.raw).mockImplementation(async <T,>(path: string) => (
    path.endsWith('/structure-locks') ? [] : { items, total: items.length, page: 1, pageSize: 20 }
  ) as T);
}

beforeEach(() => {
  vi.stubGlobal('ResizeObserver', class {
    observe() {} unobserve() {} disconnect() {}
  });
  mockApproverOptions();
});
afterEach(() => { cleanup(); vi.clearAllMocks(); vi.unstubAllGlobals(); });
function render(element: ReactElement) {
  return rtlRender(element, { wrapper: ({ children }: { children: ReactNode }) => <>{children}<SataxisDialogHost /></> });
}
async function confirmSave(label: 'Crear' | 'Guardar') {
  const dialog = await screen.findByRole('dialog', { name: label === 'Crear' ? 'Confirmar alta' : 'Confirmar cambios' });
  fireEvent.click(within(dialog).getByRole('button', { name: label }));
}

const action: ActionExecutionPolicy = {
  entityType: 'Person', operationType: 'Delete', mode: 'Governed', requiredApprovalCount: 0,
  status: 'Default', policyId: null, allowedModes: ['Governed'],
};
const group = { userId: null, groupId: 'group-1', label: 'Aprobadores' };
const groupWithDefaultMode = { ...group, decisionMode: 'Any' };
const policy: ActionGovernancePolicy = {
  id: 'policy-1', rowVersion: 'original-version', code: 'APROBACION', name: 'Aprobación',
  entityType: 'Person', operationType: 'Delete', executionMode: 'Governed', requiredApprovalCount: 2,
  approvalLevels: [group, { userId: 'user-1', groupId: null, label: 'Ana' }],
  status: 'Active', createdAt: '2026-10-30', updatedAt: null,
};

it.each([false, true])('mantiene Datos generales visible al desactivar la aprobación (edición: %s)', async edit => {
  render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
    <ApprovalPolicyForm generalReasonMode="Optional" actionPolicies={withPolicyAdministrationPolicies([action])}
      initialPolicy={edit ? policy : undefined} isEditing={edit} busy={false} onSavePolicy={vi.fn()} />
  </QueryClientProvider>);
  if (!edit) {
    selectPolicyOperation('Eliminar');
    fireEvent.click(screen.getByRole('switch', { name: 'Requiere aprobación' }));
  }
  expect(screen.getByRole('tab', { name: 'Datos generales' })).toBeTruthy();
  expect(screen.getByRole('tab', { name: 'Aprobación' })).toBeTruthy();
  fireEvent.click(screen.getByRole('switch', { name: 'Requiere aprobación' }));
  expect(screen.getByRole('tab', { name: 'Datos generales' }).getAttribute('aria-selected')).toBe('true');
  expect(screen.queryByRole('tab', { name: 'Aprobación' })).toBeNull();
  expect(screen.getByLabelText(/Código/)).toBeTruthy();
  fireEvent.click(screen.getByRole('switch', { name: 'Requiere aprobación' }));
  expect(screen.getByRole('tab', { name: 'Aprobación' })).toBeTruthy();
});

it.each([false, true])('selecciona el mismo grupo y conserva ambos niveles en el guardado (edición: %s)', async edit => {
  const save = vi.fn().mockResolvedValue(false);
  render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
    <ApprovalPolicyForm generalReasonMode="Optional" actionPolicies={withPolicyAdministrationPolicies([action])} initialPolicy={edit ? policy : undefined}
      isEditing={edit} busy={false} onSavePolicy={save} />
  </QueryClientProvider>);
  if (!edit) {
    fireEvent.change(screen.getByLabelText(/Código/), { target: { value: 'APROBACION' } });
    fireEvent.change(screen.getByLabelText(/Nombre/), { target: { value: 'Aprobación' } });
    selectPolicyOperation('Eliminar');
    fireEvent.click(screen.getByRole('switch', { name: 'Requiere aprobación' }));
  }
  fireEvent.click(screen.getByRole('tab', { name: 'Aprobación' }));
  if (!edit) {
    fireEvent.click(screen.getByText('Seleccionar aprobador'));
    fireEvent.click(await within(screen.getByRole('dialog')).findByText('Aprobadores'));
    fireEvent.click(screen.getByRole('button', { name: 'Aceptar' }));
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
    fireEvent.click(screen.getByRole('button', { name: 'Agregar nivel' }));
  }
  fireEvent.click(screen.getByText(edit ? 'Ana' : 'Seleccionar aprobador'));
  if (edit) fireEvent.click(await screen.findByRole('option', { name: /Ana/, selected: true }));
  fireEvent.click(await within(screen.getByRole('dialog')).findByText('Aprobadores'));
  fireEvent.click(screen.getByRole('button', { name: 'Aceptar' }));
  await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
  fireEvent.click(screen.getByRole('button', { name: edit ? 'Guardar' : 'Crear' }));
  await confirmSave(edit ? 'Guardar' : 'Crear');

  const expectedLevels = edit
    ? [group, expect.objectContaining(group)]
    : [expect.objectContaining(groupWithDefaultMode), expect.objectContaining({ ...groupWithDefaultMode, levelId: expect.any(String) })];
  await waitFor(() => expect(save).toHaveBeenCalledWith(expect.objectContaining({
    requiredApprovalCount: 2, approvalLevels: expectedLevels,
  }), edit ? expect.objectContaining({ rowVersion: 'original-version' }) : undefined));
  // Un guardado fallido no descarta ni fusiona los dos niveles del borrador.
  expect(screen.getAllByText('Aprobadores')).toHaveLength(2);
  expect(document.querySelectorAll('[aria-invalid="true"]')).toHaveLength(0);
});

it('mantiene disponible el grupo y oculta sólo el usuario individual utilizado en otro nivel', async () => {
  mockApproverOptions([groupOption, { id: 'USER-1', type: 'User', name: 'Ana', description: 'Usuario de prueba', isActive: true }]);
  const user = { userId: 'user-1', groupId: null, label: 'Ana' };
  const save = vi.fn().mockResolvedValue(false);
  render(<QueryClientProvider client={new QueryClient()}>
    <ApprovalPolicyForm generalReasonMode="Optional" actionPolicies={withPolicyAdministrationPolicies([action])} initialPolicy={{ ...policy, requiredApprovalCount: 3,
      approvalLevels: [group, user, { userId: null, groupId: null, label: '' }],
    }} isEditing busy={false} onSavePolicy={save} />
  </QueryClientProvider>);
  fireEvent.click(screen.getByRole('tab', { name: 'Aprobación' }));
  fireEvent.click(screen.getByText('Seleccionar aprobador'));
  const dialog = within(screen.getByRole('dialog'));
  await dialog.findByText('Aprobadores');
  expect(dialog.queryByText('Ana')).toBeNull();
  fireEvent.click(dialog.getByText('Aprobadores'));
  fireEvent.click(screen.getByRole('button', { name: 'Aceptar' }));
  await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
  fireEvent.click(screen.getByRole('button', { name: 'Guardar' }));
  await confirmSave('Guardar');
  await waitFor(() => expect(save).toHaveBeenCalledWith(expect.objectContaining({
    requiredApprovalCount: 3, approvalLevels: [group, user, expect.objectContaining(groupWithDefaultMode)],
  }), expect.objectContaining({ rowVersion: 'original-version' })));
});

it('rechaza el mismo usuario individual en dos niveles', async () => {
  const save = vi.fn();
  const user = { userId: 'USER-1', groupId: null, label: 'Ana' };
  render(<QueryClientProvider client={new QueryClient()}>
    <ApprovalPolicyForm generalReasonMode="Optional" actionPolicies={[action]} initialPolicy={{ ...policy,
      approvalLevels: [user, { ...user, userId: 'user-1' }],
    }} isEditing busy={false} onSavePolicy={save} />
  </QueryClientProvider>);
  fireEvent.click(screen.getByRole('button', { name: 'Guardar' }));
  await screen.findByText('El mismo usuario no puede asignarse a más de un nivel.');
  expect(save).not.toHaveBeenCalled();
  expect(document.querySelectorAll('[aria-invalid="true"]')).toHaveLength(2);
});

it('reconcilia los circuitos en el mismo cambio de la selección de operaciones', async () => {
  const actions: ActionExecutionPolicy[] = [
    { ...action, operationType: 'Create', operationLabel: 'Crear' },
    { ...action, operationType: 'Deactivate', operationLabel: 'Desactivar' },
    { ...action, operationType: 'Delete', operationLabel: 'Eliminar' },
  ];
  const save = vi.fn().mockResolvedValue(false);
  const circuitPolicy: ActionGovernancePolicy = {
    ...policy,
    operationType: 'Create',
    operationTypes: ['Create', 'Deactivate', 'Delete'],
    flows: [
      { id: 'flow-primary', name: 'Crear', operations: ['Create'], levels: [group] },
      {
        id: 'flow-removal',
        name: 'Desactivar y Eliminar',
        operations: ['Deactivate', 'Delete'],
        levels: [{ userId: 'user-2', groupId: null, label: 'Bruno' }],
      },
    ],
  };
  render(<QueryClientProvider client={new QueryClient()}>
    <ApprovalPolicyForm
      generalReasonMode="Optional"
      actionPolicies={withPolicyAdministrationPolicies(actions)}
      initialPolicy={circuitPolicy}
      isEditing
      busy={false}
      onSavePolicy={save}
    />
  </QueryClientProvider>);

  fireEvent.click(screen.getByRole('combobox', { name: 'Operaciones' }));
  fireEvent.click(screen.getByRole('button', { name: 'Deseleccionar Eliminar' }));
  fireEvent.click(within(await screen.findByRole('dialog', { name: 'Actualizar operaciones de la política' }))
    .getByRole('button', { name: 'Actualizar operaciones' }));
  await waitFor(() => expect(screen.getByRole('combobox', { name: 'Operaciones' }).textContent).not.toContain('Eliminar'));
  fireEvent.click(screen.getByRole('tab', { name: 'Aprobación' }));
  fireEvent.click(screen.getByLabelText('Circuito de aprobación'));
  expect(screen.getByRole('option', { name: 'Circuito para Desactivar' })).toBeTruthy();
  expect(screen.queryByRole('option', { name: /Eliminar/ })).toBeNull();

  fireEvent.click(screen.getByRole('option', { name: 'Circuito primario' }));
  fireEvent.click(screen.getByRole('button', { name: 'Guardar' }));
  await confirmSave('Guardar');
  await waitFor(() => expect(save).toHaveBeenCalledWith(expect.objectContaining({
    operationTypes: ['Create', 'Deactivate'],
    flows: [
      expect.objectContaining({ id: 'flow-primary', name: 'Crear', operations: ['Create'] }),
      expect.objectContaining({ id: 'flow-removal', name: 'Desactivar', operations: ['Deactivate'] }),
    ],
  }), expect.objectContaining({ rowVersion: 'original-version' })));
});

it('pide confirmación antes de eliminar un circuito que queda sin operaciones', async () => {
  const actions: ActionExecutionPolicy[] = [
    { ...action, operationType: 'Create', operationLabel: 'Crear' },
    { ...action, operationType: 'Delete', operationLabel: 'Eliminar' },
  ];
  const circuitPolicy: ActionGovernancePolicy = {
    ...policy,
    operationType: 'Create',
    operationTypes: ['Create', 'Delete'],
    flows: [
      { id: 'flow-primary', name: 'Crear', operations: ['Create'], levels: [group] },
      {
        id: 'flow-removal',
        name: 'Eliminar',
        operations: ['Delete'],
        levels: [{ userId: 'user-2', groupId: null, label: 'Bruno' }],
      },
    ],
  };
  render(<QueryClientProvider client={new QueryClient()}>
    <ApprovalPolicyForm
      generalReasonMode="Optional"
      actionPolicies={withPolicyAdministrationPolicies(actions)}
      initialPolicy={circuitPolicy}
      isEditing
      busy={false}
      onSavePolicy={vi.fn()}
    />
  </QueryClientProvider>);

  fireEvent.click(screen.getByRole('combobox', { name: 'Operaciones' }));
  fireEvent.click(screen.getByRole('button', { name: 'Deseleccionar Eliminar' }));
  const confirmation = within(await screen.findByRole('dialog', { name: 'Actualizar operaciones de la política' }));
  expect(confirmation.getByText(/circuito para Eliminar/i)).toBeTruthy();
  expect(confirmation.getByText(/1 nivel de aprobación/)).toBeTruthy();
  fireEvent.click(confirmation.getByRole('button', { name: 'Cancelar' }));
  await waitFor(() => expect(screen.queryByRole('dialog', { name: 'Actualizar operaciones de la política' })).toBeNull());
  const operationsTrigger = screen.getByRole('combobox', { name: 'Operaciones' });
  expect(operationsTrigger.textContent).toContain('Eliminar');
  await waitFor(() => expect(operationsTrigger.getAttribute('aria-disabled')).toBe('false'));

  if (!screen.queryByRole('button', { name: 'Deseleccionar Eliminar' })) fireEvent.click(operationsTrigger);
  fireEvent.click(await screen.findByRole('button', { name: 'Deseleccionar Eliminar' }));
  fireEvent.click(within(await screen.findByRole('dialog', { name: 'Actualizar operaciones de la política' }))
    .getByRole('button', { name: 'Actualizar operaciones' }));
  await waitFor(() => expect(screen.getByRole('combobox', { name: 'Operaciones' }).textContent).not.toContain('Eliminar'));
});
