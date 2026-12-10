// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { useModalManager } from '@/shared/ui/SplitLayout/useModalManager';
import * as repository from '../api/accessApprovalPolicyRepository';
import type { ActionExecutionPolicy, ActionGovernancePolicy } from '../domain/accessApprovalPolicyTypes';
import { ApprovalPolicyEditor } from './ApprovalPolicyEditor';
import { withPolicyAdministrationPolicies } from './approvalPolicyTestCatalog';

const original: ActionGovernancePolicy = {
  id: '11111111-1111-4111-8111-111111111111', rowVersion: 'anterior',
  code: 'PRUEBA', name: 'Antes de activar', entityType: 'CostCenter', operationType: 'Create',
  executionMode: 'Governed', requiredApprovalCount: 0, approvalLevels: [], status: 'Inactive',
  createdAt: '2026-11-07', updatedAt: null,
};
const current: ActionGovernancePolicy = { ...original, name: 'Después de activar', status: 'Active', rowVersion: 'actual' };
const actions: ActionExecutionPolicy[] = withPolicyAdministrationPolicies([{
  entityType: 'CostCenter', operationType: 'Create', mode: 'Governed', requiredApprovalCount: 0,
  status: 'Active', policyId: original.id, allowedModes: ['Immediate', 'Governed'],
}]);

afterEach(() => { cleanup(); vi.restoreAllMocks(); vi.unstubAllGlobals(); });
beforeEach(() => { vi.spyOn(api, 'raw').mockResolvedValue({ entityId: original.id, isDeleted: false, governedOperations: [], creationPending: false }); });

it('al abrir edición ignora la versión anterior de la tabla y guarda con la lectura nueva', async () => {
  let finishRead!: (value: ActionGovernancePolicy) => void;
  vi.spyOn(repository, 'getActionGovernancePolicy').mockReturnValue(new Promise(resolve => { finishRead = resolve; }));
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  client.setQueryData(DOMAIN_QUERIES.actionGovernancePolicies.keys.item(original.id), original);
  const save = vi.fn().mockResolvedValue(false);
  render(<MemoryRouter><QueryClientProvider client={client}>
    <ApprovalPolicyEditor id={original.id} placeholder={original} actionPolicies={actions}
      generalReasonMode="Optional" busy={false} isEditing onCancel={() => {}} onSavePolicy={save} />
    <SataxisDialogHost />
  </QueryClientProvider></MemoryRouter>);
  expect(screen.queryByRole('textbox', { name: /Nombre/ })).toBeNull();
  await act(async () => finishRead(current));
  const name = await screen.findByRole('textbox', { name: /Nombre/ }) as HTMLInputElement;
  expect(name.value).toBe(current.name);
  fireEvent.change(name, { target: { value: 'Cambio humano' } });
  fireEvent.click(screen.getByRole('button', { name: 'Guardar' }));
  const dialog = await screen.findByRole('dialog', { name: 'Confirmar cambios' });
  fireEvent.click(within(dialog).getByRole('button', { name: 'Guardar' }));
  await waitFor(() => expect(save).toHaveBeenCalledWith(expect.anything(), expect.objectContaining({ rowVersion: 'actual' })));
  client.clear();
});

it('al pasar de consulta a edición reutiliza la ficha y su versión sin releer detalle ni gobierno', async () => {
  vi.stubGlobal('matchMedia', () => ({ matches: false, addEventListener() {}, removeEventListener() {} }));
  const read = vi.spyOn(repository, 'getActionGovernancePolicy').mockResolvedValue(original);
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const save = vi.fn().mockResolvedValue(false);
  function Harness() {
    const manager = useModalManager<ActionGovernancePolicy>('view', original);
    return <><button onClick={() => { void manager.openEditById(original.id); }}>Editar desde tabla</button>
      <SplitLayout<ActionGovernancePolicy> rows={[original]} columns={[]} getRowId={row => row.id}
        manager={manager} layoutMode="split" createSlot={null}
        editSlot={() => <ApprovalPolicyEditor id={original.id} placeholder={original}
          actionPolicies={actions} generalReasonMode="Optional" busy={false}
          onCancel={() => {}} onSavePolicy={save} isEditing={manager.isEditing}
          onIsEditingChange={manager.setIsEditing} />} />
      <SataxisDialogHost /></>;
  }
  render(<MemoryRouter><QueryClientProvider client={client}><Harness /></QueryClientProvider></MemoryRouter>);
  await screen.findByRole('textbox', { name: /Nombre/ });
  const initialResourceReads = vi.mocked(api.raw).mock.calls.length;
  fireEvent.click(screen.getByRole('button', { name: 'Editar desde tabla' }));
  await screen.findByRole('button', { name: 'Guardar' });
  expect(read).toHaveBeenCalledTimes(1);
  expect(api.raw).toHaveBeenCalledTimes(initialResourceReads);
  const name = await screen.findByRole('textbox', { name: /Nombre/ }) as HTMLInputElement;
  expect(name.value).toBe(original.name);
  fireEvent.change(name, { target: { value: 'Cambio autorizado' } });
  fireEvent.click(screen.getByRole('button', { name: 'Guardar' }));
  const dialog = await screen.findByRole('dialog', { name: 'Confirmar cambios' });
  fireEvent.click(within(dialog).getByRole('button', { name: 'Guardar' }));
  await waitFor(() => expect(save).toHaveBeenCalledWith(expect.anything(), expect.objectContaining({ rowVersion: original.rowVersion })));
  client.clear();
});
