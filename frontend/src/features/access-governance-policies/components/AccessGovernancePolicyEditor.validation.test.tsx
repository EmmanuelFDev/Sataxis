// @vitest-environment jsdom
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { useModalManager } from '@/shared/ui/SplitLayout/useModalManager';
import { api } from '@/services/api';
import type { AccessGovernancePolicy, AccessGovernancePolicyDraft } from '../domain/accessGovernancePolicyModel';
import { AccessGovernancePolicyEditor } from './AccessGovernancePolicyEditor';

const confirmDiscard = vi.hoisted(() => vi.fn());
vi.mock('@/features/dialogs/SataxisDialogs', () => ({ sataxisConfirm: confirmDiscard,
  sataxisPrompt: vi.fn().mockResolvedValue('') }));
vi.mock('@/shared/governed-operations/useModelReasonPolicies', () => ({
  useModelReasonPolicies: () => () => ({ mode: 'Optional', requiredByApproval: false }),
}));
vi.mock('@/shared/hooks/useMediaQuery', () => ({ useMediaQuery: () => false }));
vi.mock('@/services/api', async importOriginal => {
  const original = await importOriginal<typeof import('@/services/api')>();
  return { ...original, api: { ...original.api, raw: vi.fn() } };
});
vi.mock('@/shared/hooks/useToastNotification', () => ({
  default: () => ({ notifyError: vi.fn() }),
}));

vi.mock('../hooks/useAccessGovernancePolicyCatalogs', () => ({
  useAccessGovernancePolicyCatalogs: () => ({
    platforms: [],
    applications: [],
    connectors: [],
    platformMap: new Map(),
    applicationMap: new Map(),
    connectorMap: new Map(),
    availableApplications: [],
    availableConnectors: [],
    scopes: [],
    connectorTypes: [],
    technicalActions: [],
    isLoading: false,
  }),
}));

afterEach(() => {
  cleanup();
  vi.clearAllMocks();
  vi.unstubAllGlobals();
});

function UnsavedChangesHarness() {
  const manager = useModalManager<AccessGovernancePolicy>('create');
  return <SplitLayout<AccessGovernancePolicy>
    rows={[]}
    columns={[]}
    getRowId={policy => policy.id}
    manager={manager}
    layoutMode="modal"
    createSlot={() => <AccessGovernancePolicyEditor
      policyId={null}
      onSubmit={vi.fn().mockResolvedValue(undefined)}
      onClose={() => manager.closeModal()}
    />}
  />;
}

describe('AccessGovernancePolicyEditor', () => {
  it('crea una política con el mismo grupo seleccionado en dos niveles', async () => {
    confirmDiscard.mockResolvedValue(true);
    vi.stubGlobal('ResizeObserver', class {
      observe() {} unobserve() {} disconnect() {}
    });
    const group = { userId: null, groupId: 'b8e64fd7-988d-45f6-9405-96fc81bcb6bb', label: 'Aprobadores' };
    const groupWithDefaultMode = { ...group, decisionMode: 'Any' };
    vi.mocked(api.raw).mockResolvedValue({
      items: [{ id: group.groupId, type: 'Group', name: group.label, description: 'Grupo de prueba', isActive: true }],
      total: 1, page: 1, pageSize: 20,
    });
    const onSubmit = vi.fn(async (draft: AccessGovernancePolicyDraft): Promise<AccessGovernancePolicy> => ({
      ...draft, id: '11111111-1111-4111-8111-111111111111', rowVersion: 'AAAAAAAAAAE=',
    }));
    render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <AccessGovernancePolicyEditor policyId={null} onSubmit={onSubmit} onClose={vi.fn().mockResolvedValue(true)} />
    </QueryClientProvider>);
    fireEvent.change(screen.getByLabelText(/Código/), { target: { value: 'GRUPOS' } });
    fireEvent.change(screen.getByLabelText(/Nombre/), { target: { value: 'Aprobadores por nivel' } });
    fireEvent.click(screen.getByRole('tab', { name: 'Gobierno' }));
    fireEvent.click(screen.getByRole('switch', { name: 'Requiere aprobación' }));
    fireEvent.click(screen.getByRole('tab', { name: 'Aprobación' }));
    for (let level = 0; level < 2; level++) {
      if (level) fireEvent.click(screen.getByRole('button', { name: 'Agregar nivel' }));
      fireEvent.click(screen.getByText('Seleccionar aprobador'));
      fireEvent.click(await within(screen.getByRole('dialog')).findByText('Aprobadores'));
      fireEvent.click(screen.getByRole('button', { name: 'Aceptar' }));
      await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
    }
    fireEvent.click(screen.getByRole('button', { name: 'Crear' }));

    await waitFor(() => expect(onSubmit).toHaveBeenCalledTimes(1));
    const selectedGroup = expect.objectContaining(groupWithDefaultMode);
    expect(onSubmit.mock.calls[0][0]).toEqual(expect.objectContaining({
      requiredApprovalCount: 2, approvalLevels: [selectedGroup, selectedGroup],
    }));
  }, 15_000);

  it('lleva el error de guardado hasta la tarjeta vacía del nivel', async () => {
    const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    const onSubmit = vi.fn().mockResolvedValue(undefined);
    render(
      <QueryClientProvider client={client}>
        <AccessGovernancePolicyEditor
          policyId={null}
          onSubmit={onSubmit}
          onClose={vi.fn().mockResolvedValue(true)}
        />
      </QueryClientProvider>,
    );

    fireEvent.change(screen.getByLabelText(/Código/), { target: { value: 'POLITICA-PRUEBA' } });
    fireEvent.change(screen.getByLabelText(/Nombre/), { target: { value: 'Política de prueba' } });
    fireEvent.click(screen.getByRole('tab', { name: 'Gobierno' }));
    fireEvent.click(screen.getByRole('switch', { name: 'Requiere aprobación' }));
    fireEvent.click(screen.getByRole('button', { name: 'Crear' }));

    await waitFor(() => expect(document.querySelectorAll('[aria-invalid="true"]')).toHaveLength(1));
    expect(document.querySelector('[aria-invalid="true"]')?.className).toContain('border-red-500');
    expect(screen.getByText('Seleccionar aprobador')).toBeTruthy();
    expect(screen.getByText('Seleccioná un Usuario, Grupo o Responsable para este nivel.')).toBeTruthy();
    expect(onSubmit).not.toHaveBeenCalled();
    fireEvent.click(screen.getByRole('tab', { name: 'Datos generales' }));
    fireEvent.click(screen.getByRole('button', { name: 'Crear' }));
    await waitFor(() => expect(screen.getByRole('tab', { name: 'Aprobación', selected: true })).toBeTruthy());
    expect(screen.getByText('Seleccionar aprobador')).toBeTruthy();
    expect(onSubmit).not.toHaveBeenCalled();
  });

  it('exige al menos una operación y muestra el error en Alcance al guardar desde otra pestaña', async () => {
    const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    const onSubmit = vi.fn();
    render(<QueryClientProvider client={client}>
      <AccessGovernancePolicyEditor policyId={null} onSubmit={onSubmit} onClose={vi.fn()} />
    </QueryClientProvider>);

    fireEvent.change(screen.getByLabelText(/Código/), { target: { value: 'ALCANCE' } });
    fireEvent.change(screen.getByLabelText(/Nombre/), { target: { value: 'Política de prueba' } });
    fireEvent.click(screen.getByRole('tab', { name: 'Alcance' }));
    fireEvent.click(screen.getByRole('switch', { name: 'Otorgamiento de acceso' }));
    fireEvent.click(screen.getByRole('switch', { name: 'Revocación de acceso' }));
    fireEvent.click(screen.getByRole('tab', { name: 'Gobierno' }));
    fireEvent.click(screen.getByRole('button', { name: 'Crear' }));

    expect(await screen.findByText('La política debe aplicar al otorgamiento, a la revocación o a ambas operaciones.')).toBeTruthy();
    expect(screen.getByRole('tab', { name: 'Alcance', selected: true })).toBeTruthy();
    expect(onSubmit).not.toHaveBeenCalled();
  });

  it('consulta los cambios sin guardar antes de cerrar mediante el backdrop', async () => {
    confirmDiscard.mockResolvedValue(false);
    const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    render(
      <QueryClientProvider client={client}>
        <UnsavedChangesHarness />
      </QueryClientProvider>,
    );

    fireEvent.change(screen.getByLabelText(/Nombre/), { target: { value: 'Borrador sin guardar' } });
    const backdrop = document.querySelector('.fixed.inset-0.z-40');
    expect(backdrop).toBeTruthy();

    await act(async () => { fireEvent.click(backdrop!); });

    expect(confirmDiscard).toHaveBeenCalledWith(
      'Tiene cambios sin guardar. ¿Quiere descartar los cambios?',
      expect.objectContaining({ title: 'Cambios sin guardar' }),
    );
    expect(screen.getByRole('dialog')).toBeTruthy();

    confirmDiscard.mockResolvedValue(true);
    await act(async () => { fireEvent.click(backdrop!); });
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
  });
});
