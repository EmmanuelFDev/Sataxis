// @vitest-environment jsdom
import { cleanup, fireEvent, render as rtlRender, screen, waitFor, within } from '@testing-library/react';
import { cloneElement, type ComponentProps, type ReactElement, type ReactNode } from 'react';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { api } from '@/services/api';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { ApprovalPolicyForm } from './ApprovalPolicyForm';
import { selectPolicyOperation, withPolicyAdministrationPolicies } from './approvalPolicyTestCatalog';
import type { ActionExecutionPolicy, ActionGovernancePolicy } from '../domain/accessApprovalPolicyTypes';

const notifyError = vi.fn();
vi.mock('@/shared/hooks/useToastNotification', () => ({
  default: () => ({ notifyError }),
}));

beforeEach(() => { vi.spyOn(api, 'raw').mockResolvedValue([]); });
afterEach(() => { cleanup(); vi.clearAllMocks(); vi.restoreAllMocks(); });
function render(element: ReactElement) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  function Wrapper({ children }: { children: ReactNode }) {
    const root = children as ReactElement<{ children: ReactElement<ComponentProps<typeof ApprovalPolicyForm>> }>;
    const form = (root.type === ApprovalPolicyForm ? root : root.props.children) as ReactElement<ComponentProps<typeof ApprovalPolicyForm>>;
    const prepared = cloneElement(form, { actionPolicies: withPolicyAdministrationPolicies(form.props.actionPolicies, form.props.generalReasonMode) });
    return <QueryClientProvider client={client}>
      {root.type === ApprovalPolicyForm ? prepared : cloneElement(root, {}, prepared)}
      <SataxisDialogHost />
    </QueryClientProvider>;
  }
  return rtlRender(element, { wrapper: Wrapper });
}
async function confirmSave(label: 'Crear' | 'Guardar') {
  const dialog = await screen.findByRole('dialog', { name: label === 'Crear' ? 'Confirmar alta' : 'Confirmar cambios' });
  fireEvent.click(within(dialog).getByRole('button', { name: label }));
}

it.each([false, true])('guardar sin cambios sale limpio sin error ni escritura (nombre restaurado: %s)', async restoreName => {
  const original: ActionGovernancePolicy = { id: 'policy-1', rowVersion: 'version-original', code: 'ORIGINAL', name: 'Original', entityType: 'Person', operationType: 'Delete', executionMode: 'Governed', requiredApprovalCount: 0, approvalLevels: [], status: 'Inactive', createdAt: '2026-10-20', updatedAt: null };
  const save = vi.fn();
  const onIsEditingChange = vi.fn();
  render(<ApprovalPolicyForm generalReasonMode="Optional" actionPolicies={[{ entityType: 'Person', operationType: 'Delete', mode: 'Governed', requiredApprovalCount: 0, status: 'Default', policyId: null, allowedModes: ['Immediate', 'Governed'] }]} busy={false} initialPolicy={original}
    isEditing onIsEditingChange={onIsEditingChange} onSavePolicy={save} />);
  if (restoreName) {
    const name = screen.getByLabelText(/Nombre/);
    fireEvent.change(name, { target: { value: 'Originalx' } });
    expect(window.dispatchEvent(new Event('beforeunload', { cancelable: true }))).toBe(false);
    fireEvent.change(name, { target: { value: 'Original' } });
  }
  expect(window.dispatchEvent(new Event('beforeunload', { cancelable: true }))).toBe(true);
  fireEvent.click(screen.getByRole('button', { name: 'Guardar' }));
  await waitFor(() => expect(onIsEditingChange).toHaveBeenCalledWith(false));
  expect(save).not.toHaveBeenCalled();
  expect(notifyError).not.toHaveBeenCalled();
  expect(screen.queryByRole('dialog')).toBeNull();
});

it('un refresco durante la edición no reemplaza el borrador ni su versión', async () => {
  const actions: ActionExecutionPolicy[] = [{ entityType: 'Person', operationType: 'Delete', mode: 'Governed', requiredApprovalCount: 0, status: 'Default', policyId: null, allowedModes: ['Immediate', 'Governed'] }];
  const original: ActionGovernancePolicy = { id: 'policy-1', rowVersion: 'version-original', code: 'ORIGINAL', name: 'Original', entityType: 'Person', operationType: 'Delete', executionMode: 'Governed', requiredApprovalCount: 0, approvalLevels: [], status: 'Inactive', createdAt: '2026-10-20', updatedAt: null };
  const save = vi.fn().mockResolvedValue(false);
  const form = render(<ApprovalPolicyForm generalReasonMode="Optional" actionPolicies={actions} busy={false} initialPolicy={original} isEditing onSavePolicy={save} />);
  fireEvent.change(screen.getByLabelText(/Nombre/), { target: { value: 'Mi borrador' } });
  form.rerender(<ApprovalPolicyForm generalReasonMode="Optional" actionPolicies={actions} busy={false} initialPolicy={{ ...original, name: 'Cambio de otra sesión', rowVersion: 'version-nueva' }} isEditing onSavePolicy={save} />);
  expect((screen.getByLabelText(/Nombre/) as HTMLInputElement).value).toBe('Mi borrador');
  fireEvent.click(screen.getByRole('button', { name: 'Guardar' }));
  await confirmSave('Guardar');
  await waitFor(() => expect(save).toHaveBeenCalledTimes(1));
  expect(save.mock.calls[0][1].rowVersion).toBe('version-original');
});
it('conserva el borrador cuando el guardado falla', async () => {
  const onSavePolicy = vi.fn().mockResolvedValue(false);
  render(
    <ApprovalPolicyForm generalReasonMode="Optional"
      actionPolicies={[{
        entityType: 'Person',
        operationType: 'Delete',
        mode: 'Governed',
        requiredApprovalCount: 1,
        status: 'Default',
        policyId: null,
        allowedModes: ['Immediate', 'Governed'],
      }]}
      busy={false}
      onSavePolicy={onSavePolicy}
    />,
  );

  fireEvent.change(screen.getByLabelText(/Código/), { target: { value: 'BORRADOR' } });
  fireEvent.change(screen.getByLabelText(/Nombre/), { target: { value: 'Borrador' } });
  selectPolicyOperation('Eliminar');
  fireEvent.click(screen.getByRole('button', { name: 'Crear' }));
  await confirmSave('Crear');

  await waitFor(() => expect(onSavePolicy).toHaveBeenCalledTimes(1));
  expect((screen.getByLabelText(/Código/) as HTMLInputElement).value).toBe('BORRADOR');
  expect((screen.getByLabelText(/Nombre/) as HTMLInputElement).value).toBe('Borrador');
});

it('abre el alta activa y sin una operación preseleccionada', () => {
  const save = vi.fn();
  render(
    <ApprovalPolicyForm generalReasonMode="Optional"
      actionPolicies={[{
        entityType: 'Person',
        operationType: 'Activate',
        mode: 'Governed',
        requiredApprovalCount: 0,
        status: 'Default',
        policyId: null,
        allowedModes: ['Immediate', 'Governed'],
      }]}
      busy={false}
      onSavePolicy={save}
    />,
  );

  const statusSelect = screen.getByRole('combobox', { name: 'Estado' });
  expect(statusSelect.textContent).toContain('Activa');
  expect(screen.getByRole('combobox', { name: 'Operaciones' }).textContent).toBe('Seleccionar operaciones');
  const canUnload = () => window.dispatchEvent(new Event('beforeunload', { cancelable: true }));
  expect(canUnload()).toBe(true);
  selectPolicyOperation('Activar');
  expect(canUnload()).toBe(false);
  fireEvent.click(screen.getByRole('button', { name: 'Eliminar Activar' }));
  expect(canUnload()).toBe(true);
  fireEvent.change(screen.getByLabelText(/Código/), { target: { value: 'SIN_OPERACION' } });
  fireEvent.change(screen.getByLabelText(/Nombre/), { target: { value: 'Sin operación' } });
  fireEvent.click(screen.getByRole('button', { name: 'Crear' }));
  expect(screen.getByText('Debe seleccionar una entidad y al menos una operación.')).toBeTruthy();
  expect(save).not.toHaveBeenCalled();
});

it('conserva el catálogo de matrices sin exponer el modo al cambiar de entidad', async () => {
  const onSavePolicy = vi.fn().mockResolvedValue(true);
  const action = { mode: 'Governed', requiredApprovalCount: 0, status: 'Default', policyId: null } as const;
  render(<ApprovalPolicyForm generalReasonMode="Optional"
    actionPolicies={[
      { ...action, entityType: 'Person', operationType: 'Delete', allowedModes: ['Immediate', 'Governed'] },
      { ...action, entityType: 'MatrixGroup', operationType: 'Delete', allowedModes: ['Governed'] },
      { ...action, entityType: 'MatrixTemplate', operationType: 'Delete', allowedModes: ['Governed'] },
    ]}
    busy={false}
    onSavePolicy={onSavePolicy}
  />);
  fireEvent.change(screen.getByLabelText(/Código/), { target: { value: 'MATRIZ' } });
  fireEvent.change(screen.getByLabelText(/Nombre/), { target: { value: 'Gobierno de matriz' } });
  selectPolicyOperation('Eliminar');
  fireEvent.click(screen.getByRole('combobox', { name: /^Entidad/ }));
  expect(screen.getByRole('option', { name: 'Plantilla de Matriz' })).toBeTruthy();
  fireEvent.click(screen.getByRole('option', { name: 'Grupo de Matriz' }));
  expect(screen.getByRole('combobox', { name: 'Operaciones' }).textContent).toBe('Seleccionar operaciones');
  selectPolicyOperation('Eliminar');
  expect(screen.queryByLabelText('Modo de ejecución')).toBeNull();
  fireEvent.click(screen.getByRole('button', { name: 'Crear' }));
  await confirmSave('Crear');
  await waitFor(() => expect(onSavePolicy).toHaveBeenCalledWith(expect.objectContaining({
    entityType: 'MatrixGroup', requiredApprovalCount: 0, approvalLevels: [], status: 'Active',
  }), undefined));
});

it('marca la tarjeta vacía, omite el mensaje inline y notifica el error', async () => {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(
    <QueryClientProvider client={client}>
      <ApprovalPolicyForm generalReasonMode="Optional"
        actionPolicies={[{
          entityType: 'Person',
          operationType: 'Delete',
          mode: 'Governed',
          requiredApprovalCount: 0,
          status: 'Default',
          policyId: null,
          allowedModes: ['Immediate', 'Governed'],
        }]}
        busy={false}
        onSavePolicy={vi.fn().mockResolvedValue(true)}
      />
    </QueryClientProvider>,
  );

  fireEvent.change(screen.getByLabelText(/Código/), { target: { value: 'POLITICA-PRUEBA' } });
  fireEvent.change(screen.getByLabelText(/Nombre/), { target: { value: 'Política de prueba' } });
  selectPolicyOperation('Eliminar');
  fireEvent.click(screen.getByRole('switch', { name: 'Requiere aprobación' }));
  fireEvent.click(screen.getByRole('button', { name: 'Crear' }));

  await waitFor(() => expect(document.querySelectorAll('[aria-invalid="true"]')).toHaveLength(1));
  expect(document.querySelector('[aria-invalid="true"]')?.className).toContain('border-red-500');
  expect(screen.getByText('Seleccionar aprobador')).toBeTruthy();
  expect(screen.queryByText('Debe asignar un aprobador en cada nivel.')).toBeNull();
  expect(notifyError).toHaveBeenCalledWith('Debe asignar un aprobador en cada nivel.');
});

it('rechaza un borrador que supera los diez niveles aunque haya sido cargado externamente', async () => {
  const approvalLevels = Array.from({ length: 11 }, (_, index) => ({
    userId: `user-${index}`,
    groupId: null,
    label: `Aprobador ${index + 1}`,
  }));
  const policy: ActionGovernancePolicy = {
    id: 'policy-with-too-many-levels',
    rowVersion: 'version-original',
    code: 'POLITICA-PRUEBA',
    name: 'Política de prueba',
    entityType: 'Person',
    operationType: 'Delete',
    executionMode: 'Governed',
    requiredApprovalCount: approvalLevels.length,
    approvalLevels,
    status: 'Inactive',
    createdAt: '2026-10-21',
    updatedAt: null,
  };
  const onSavePolicy = vi.fn().mockResolvedValue(true);

  render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <ApprovalPolicyForm generalReasonMode="Optional"
        actionPolicies={[{
          entityType: 'Person',
          operationType: 'Delete',
          mode: 'Governed',
          requiredApprovalCount: 0,
          status: 'Default',
          policyId: null,
          allowedModes: ['Immediate', 'Governed'],
        }]}
        busy={false}
        initialPolicy={policy}
        isEditing
        onSavePolicy={onSavePolicy}
      />
    </QueryClientProvider>,
  );

  fireEvent.click(screen.getByRole('button', { name: 'Guardar' }));

  await waitFor(() => expect(screen.getByText('Se pueden configurar hasta 10 niveles de aprobación.')).toBeTruthy());
  expect(notifyError).toHaveBeenCalledWith('Se pueden configurar hasta 10 niveles de aprobación.');
  expect(onSavePolicy).not.toHaveBeenCalled();
});
