// @vitest-environment jsdom
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render as rtlRender, screen, waitFor, within } from '@testing-library/react';
import { cloneElement, type ComponentProps, type ReactElement, type ReactNode } from 'react';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { api } from '@/services/api';
import userEvent from '@testing-library/user-event';
import { afterAll, afterEach, beforeAll, beforeEach, expect, it, vi } from 'vitest';
import { ApprovalPolicyForm } from './ApprovalPolicyForm';
import { selectPolicyOperation, withPolicyAdministrationPolicies } from './approvalPolicyTestCatalog';
import type { ActionExecutionPolicy, ActionGovernancePolicy } from '../domain/accessApprovalPolicyTypes';
import { actionGovernanceOperationLabel } from '../domain/actionGovernancePresentation';

beforeEach(() => { vi.spyOn(api, 'raw').mockResolvedValue([]); });
afterEach(() => { cleanup(); vi.restoreAllMocks(); });
function render(element: ReactElement) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  function Wrapper({ children }: { children: ReactNode }) {
    const form = children as ReactElement<ComponentProps<typeof ApprovalPolicyForm>>;
    return <QueryClientProvider client={client}>
      {cloneElement(form, { actionPolicies: withPolicyAdministrationPolicies(form.props.actionPolicies, form.props.generalReasonMode) })}
      <SataxisDialogHost />
    </QueryClientProvider>;
  }
  return rtlRender(element, { wrapper: Wrapper });
}
async function confirmSave(label: 'Guardar' | 'Crear') {
  const dialog = await screen.findByRole('dialog', { name: label === 'Crear' ? 'Confirmar alta' : 'Confirmar cambios' });
  fireEvent.click(within(dialog).getByRole('button', { name: label }));
}

// JSDOM no implementa estas APIs del navegador que usa el selector real.
const browserMethods = {
  hasPointerCapture: () => false,
  setPointerCapture: () => {},
  releasePointerCapture: () => {},
  scrollIntoView: () => {},
};
const originalDescriptors = Object.fromEntries(Object.keys(browserMethods)
  .map(name => [name, Object.getOwnPropertyDescriptor(HTMLElement.prototype, name)]));
beforeAll(() => {
  for (const [name, value] of Object.entries(browserMethods)) {
    Object.defineProperty(HTMLElement.prototype, name, { configurable: true, value });
  }
});
afterAll(() => {
  for (const [name, descriptor] of Object.entries(originalDescriptors)) {
    if (descriptor) Object.defineProperty(HTMLElement.prototype, name, descriptor);
    else Reflect.deleteProperty(HTMLElement.prototype, name);
  }
});

const attributes: ActionExecutionPolicy = {
  entityType: 'LaborRole', operationType: 'UpdateAttributes', mode: 'Governed',
  operationLabel: 'Modificar atributos',
  requiredApprovalCount: 0, status: 'Default', policyId: null, allowedModes: ['Immediate', 'Governed'],
};
const creation: ActionExecutionPolicy = { ...attributes, operationType: 'Create', operationLabel: 'Crear', allowedModes: ['Governed'] };
const policy: ActionGovernancePolicy = {
  id: 'policy-1', rowVersion: 'original-version', code: 'ATRIBUTOS', name: 'Atributos',
  entityType: 'LaborRole', operationType: 'UpdateAttributes', executionMode: 'Immediate',
  requiredApprovalCount: 0, approvalLevels: [], status: 'Active', createdAt: '2026-10-21', updatedAt: null,
};

it('ordena las entidades por su nombre visible en español sin cambiar la selección ni el catálogo', async () => {
  const user = userEvent.setup();
  const actions: ActionExecutionPolicy[] = [
    { ...creation, entityType: 'SysUser' },
    { ...creation, entityType: 'TechnicalConnection' },
    { ...creation, entityType: 'Company' },
    attributes,
    { ...creation, entityType: 'BusinessApplication' },
    { ...attributes, entityType: 'AccessDeviation', operationType: 'Grant',
      entityLabel: 'Desvío de acceso', operationLabel: 'Asignar acceso' },
  ];
  const originalActions = structuredClone(actions);
  const save = vi.fn().mockResolvedValue(false);
  render(<ApprovalPolicyForm generalReasonMode="Optional" actionPolicies={actions} initialPolicy={policy} isEditing busy={false} onSavePolicy={save} />);

  await user.click(screen.getByRole('combobox', { name: /Entidad/ }));
  expect(within(screen.getByRole('listbox')).getAllByRole('option').map(option => option.textContent)).toEqual([
    'Aplicación', 'Conexión técnica', 'Desvío de acceso', 'Empresa', 'Política de cambio', 'Rol Laboral', 'Usuario del Sistema',
  ]);
  await user.keyboard('{Escape}');
  expect(screen.getByRole('combobox', { name: /Entidad/ }).textContent).toContain('Rol Laboral');
  expect(screen.getByRole('combobox', { name: 'Operaciones' }).textContent).toContain('Modificar atributos');
  await user.click(screen.getByRole('combobox', { name: /Entidad/ }));
  await user.click(screen.getByRole('option', { name: 'Desvío de acceso' }));
  expect(screen.getByRole('combobox', { name: /Entidad/ }).textContent).toContain('Desvío de acceso');
  expect(screen.getByRole('combobox', { name: 'Operaciones' }).textContent).toContain('Seleccionar operaciones');
  selectPolicyOperation('Asignar acceso');
  await user.click(screen.getByRole('button', { name: 'Guardar' }));
  await confirmSave('Guardar');
  await waitFor(() => expect(save).toHaveBeenCalledWith(expect.objectContaining({
    entityType: 'AccessDeviation', operationType: 'Grant',
  }), expect.objectContaining({ rowVersion: 'original-version' })));
  expect(actions).toEqual(originalActions);
});

it('ordena las operaciones por su etiqueta sin reemplazar la operación que se está editando', async () => {
  const user = userEvent.setup();
  const actions: ActionExecutionPolicy[] = [
    attributes,
    { ...attributes, operationType: 'Delete', operationLabel: 'Eliminar' },
    creation,
    { ...attributes, operationType: 'Deactivate', operationLabel: 'Desactivar' },
    { ...attributes, operationType: 'Activate', operationLabel: 'Activar' },
  ];
  const originalActions = structuredClone(actions);
  render(<ApprovalPolicyForm generalReasonMode="Optional" actionPolicies={actions} initialPolicy={policy} isEditing busy={false} onSavePolicy={vi.fn()} />);

  await user.click(screen.getByRole('combobox', { name: 'Operaciones' }));
  expect(within(screen.getByRole('listbox')).getAllByRole('option').map(option => option.textContent)).toEqual([
    'Activar', 'Crear', 'Desactivar', 'Eliminar', 'Modificar atributos',
  ]);
  await user.keyboard('{Escape}');
  expect(screen.getByRole('combobox', { name: 'Operaciones' }).textContent).toContain('Modificar atributos');
  expect(actions).toEqual(originalActions);
});

it.each([
  ['MatrixGroup', 'Grupo de Matriz'],
  ['MatrixTemplate', 'Plantilla de Matriz'],
])('permite definir la eliminación de %s cuando el backend la ofrece', async (entityType, label) => {
  const user = userEvent.setup();
  const save = vi.fn().mockResolvedValue(false);
  const deletion: ActionExecutionPolicy = { ...attributes, entityType, operationType: 'Delete', operationLabel: 'Eliminar', allowedModes: ['Governed'] };
  render(<ApprovalPolicyForm generalReasonMode="Optional" actionPolicies={[attributes, deletion]} busy={false} onSavePolicy={save} />);
  await user.type(screen.getByLabelText(/Código/), 'BAJA');
  await user.type(screen.getByLabelText(/Nombre/), 'Baja gobernada');
  await user.click(screen.getByRole('combobox', { name: /Entidad/ }));
  await user.click(screen.getByRole('option', { name: label }));
  selectPolicyOperation('Eliminar');
  await user.click(screen.getByRole('button', { name: 'Crear' }));
  await confirmSave('Crear');
  await waitFor(() => expect(save).toHaveBeenCalledWith(expect.objectContaining({
    entityType, operationType: 'Delete', name: 'Baja gobernada',
  }), undefined));
  expect(save.mock.calls[0][0]).not.toHaveProperty('executionMode');
  expect((screen.getByLabelText(/Nombre/) as HTMLInputElement).value).toBe('Baja gobernada');
});

it('selecciona todas las operaciones sin ofrecer ni enviar un modo de ejecución', async () => {
  const user = userEvent.setup();
  const save = vi.fn().mockResolvedValue(false);
  render(<ApprovalPolicyForm generalReasonMode="Optional" actionPolicies={[attributes, creation]} initialPolicy={policy} isEditing busy={false} onSavePolicy={save} />);
  await user.click(screen.getByRole('combobox', { name: 'Operaciones' }));
  await user.click(screen.getByRole('checkbox', { name: 'Seleccionar todo' }));
  expect(within(screen.getByRole('listbox')).getAllByRole('option', { selected: true })).toHaveLength(2);
  await user.keyboard('{Escape}');
  expect(screen.queryByLabelText('Modo de ejecución')).toBeNull();
  await user.click(screen.getByRole('button', { name: 'Guardar' }));
  await confirmSave('Guardar');
  await waitFor(() => expect(save).toHaveBeenCalledWith(expect.objectContaining({
    operationTypes: ['Create', 'UpdateAttributes'],
  }), expect.objectContaining({ rowVersion: 'original-version' })));
  expect(save.mock.calls[0][0]).not.toHaveProperty('executionMode');
});

it('muestra Aprobación sólo cuando hay operaciones seleccionadas', async () => {
  render(<ApprovalPolicyForm
    generalReasonMode="Optional"
    actionPolicies={[attributes, creation]}
    initialPolicy={{
      ...policy,
      operationType: '',
      operationTypes: [],
      executionMode: 'Governed',
      requiredApprovalCount: 1,
    }}
    isEditing
    busy={false}
    onSavePolicy={vi.fn()}
  />);

  expect(screen.queryByRole('tab', { name: 'Aprobación' })).toBeNull();
  selectPolicyOperation(actionGovernanceOperationLabel(
    attributes.entityType,
    attributes.operationType,
    attributes.operationLabel,
  ));
  expect(screen.getByRole('tab', { name: 'Aprobación' })).toBeTruthy();
});

it('un refresco de capacidades conserva el borrador y la versión de una política histórica', async () => {
  const save = vi.fn().mockResolvedValue(false);
  const form = render(<ApprovalPolicyForm generalReasonMode="Optional" actionPolicies={[attributes]} initialPolicy={policy} isEditing busy={false} onSavePolicy={save} />);
  fireEvent.change(screen.getByLabelText(/Nombre/), { target: { value: 'Mi borrador' } });
  form.rerender(<ApprovalPolicyForm generalReasonMode="Optional" actionPolicies={[{ ...attributes, allowedModes: ['Governed'] }]} initialPolicy={{ ...policy, rowVersion: 'new-version' }} isEditing busy={false} onSavePolicy={save} />);
  expect((screen.getByLabelText(/Nombre/) as HTMLInputElement).value).toBe('Mi borrador');
  const user = userEvent.setup();
  await user.click(screen.getByRole('button', { name: 'Guardar' }));
  await confirmSave('Guardar');
  await waitFor(() => expect(save).toHaveBeenCalledWith(expect.objectContaining({ name: 'Mi borrador' }), expect.objectContaining({ rowVersion: 'original-version' })));
});

it('no envía una operación que desapareció del catálogo', () => {
  const save = vi.fn();
  render(<ApprovalPolicyForm generalReasonMode="Optional" actionPolicies={[creation]} initialPolicy={policy} isEditing busy={false} onSavePolicy={save} />);
  fireEvent.click(screen.getByRole('button', { name: 'Guardar' }));
  expect(save).not.toHaveBeenCalled();
  expect(screen.getAllByText('Debe seleccionar una entidad y al menos una operación.').length).toBeGreaterThan(0);
});

it('el modo general exige Motivo al editar una política y conserva el modo que ésta define para su operación', async () => {
  const save = vi.fn().mockResolvedValue(false);
  const action = { ...attributes, entityType: 'OrganizationUnitType' };
  const original = { ...policy, entityType: 'OrganizationUnitType', operationReasonMode: 'Hidden' as const };
  render(<ApprovalPolicyForm generalReasonMode="Required" actionPolicies={[action]} initialPolicy={original}
    isEditing busy={false} onSavePolicy={save} />);
  fireEvent.change(screen.getByLabelText(/Nombre/), { target: { value: 'Cambio revisado' } });
  fireEvent.click(screen.getByRole('button', { name: 'Guardar' }));
  expect(save).not.toHaveBeenCalled();
  const confirmation = await screen.findByRole('dialog', { name: 'Confirmar cambios' });
  expect((within(confirmation).getByRole('button', { name: 'Guardar' }) as HTMLButtonElement).disabled).toBe(true);
  fireEvent.change(within(confirmation).getByRole('textbox', { name: /^Motivo/ }), { target: { value: 'Revisar política del área' } });
  fireEvent.click(within(confirmation).getByRole('button', { name: 'Guardar' }));
  await waitFor(() => expect(save).toHaveBeenCalledWith(expect.objectContaining({
    operationReasonMode: 'Hidden',
    operationReason: 'Revisar política del área',
  }), expect.objectContaining({ rowVersion: 'original-version' })));
});

it('permite quitar la aprobación de una política con un nivel incompleto', async () => {
  const save = vi.fn().mockResolvedValue(false);
  render(<ApprovalPolicyForm generalReasonMode="Optional" actionPolicies={[attributes]} initialPolicy={{ ...policy, executionMode: 'Governed', requiredApprovalCount: 1, approvalLevels: [{ userId: null, groupId: null, label: '' }] }} isEditing busy={false} onSavePolicy={save} />);
  const user = userEvent.setup();
  await user.click(screen.getByRole('switch', { name: 'Requiere aprobación' }));
  await user.click(screen.getByRole('button', { name: 'Guardar' }));
  await confirmSave('Guardar');
  await waitFor(() => expect(save).toHaveBeenCalledWith(expect.objectContaining({
    requiredApprovalCount: 0, approvalLevels: [],
  }), expect.anything()));
});
