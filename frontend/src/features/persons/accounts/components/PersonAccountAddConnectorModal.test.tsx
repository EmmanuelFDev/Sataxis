// @vitest-environment jsdom
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { useState, type ReactNode } from 'react';
import { createMemoryRouter, RouterProvider } from 'react-router-dom';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { UnsavedChangesNavigationProvider } from '@/shared/hooks/UnsavedChangesNavigationProvider';
import type { AccountConnectorRow, PersonAccountItem } from '../domain/personAccountRecipientTypes';
import type { PersonAccountDraft } from '../domain/accountEditorTypes';
import { PersonAccountAddConnectorModal } from './PersonAccountAddConnectorModal';
import { CreateAccountModal } from './editor/CreateAccountModal';

vi.mock('@/features/access-approval-policy/api/accessApprovalPolicyRepository', () => ({
  getAccessApprovalPolicy: async () => ({
    actionPolicies: ['Create', 'UpdateConnectors'].map(operationType => ({
      entityType: 'Account', operationType, mode: 'Immediate', operationReasonMode: 'Hidden', requiredApprovalCount: 0,
    })),
  }),
}));

const account: PersonAccountItem = {
  id: 'cuenta', username: 'cuenta', technicalPlatformId: 'plataforma', technicalPlatform: 'Plataforma',
  accountType: 'Named', status: 'Active', isPrivileged: false, isTechnical: false, isOrphan: false,
};

const connector: AccountConnectorRow = {
  connectorId: 'conector', connectorName: 'Conector de prueba', connectorCode: 'TEST',
  platformId: 'plataforma', platformName: 'Plataforma', targets: ['Créditos', 'Comercial'].map((applicationName, index) => ({
    businessApplicationId: String(index), applicationName, technicalPlatformId: 'plataforma',
    technicalPlatformName: 'Plataforma', connectorId: 'conector', connectorCode: 'TEST', connectorName: 'Conector de prueba',
    access: [],
  })),
};

function renderEditor(editor: ReactNode) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const router = createMemoryRouter([{ path: '/', element: <QueryClientProvider client={client}>
    <UnsavedChangesNavigationProvider>{editor}<SataxisDialogHost /></UnsavedChangesNavigationProvider>
  </QueryClientProvider> }]);
  render(<RouterProvider router={router} />);
}

function setup(save: (reason: string, applications?: string[]) => boolean) {
  function Harness() {
    const [open, setOpen] = useState(true);
    const [connectorId, setConnectorId] = useState('');
    const [reason, setReason] = useState('');
    return open ? <PersonAccountAddConnectorModal
        open account={account} onClose={() => setOpen(false)}
        selectedConnectorId={connectorId} onConnectorChange={setConnectorId}
        reason={reason} onReasonChange={setReason} preparationConnectors={[connector]}
        onPreviewApprovals={async () => { throw new Error('La política no exige aprobación.'); }}
        onConfirm={(value, applications) => { if (save(value, applications)) setOpen(false); }}
      /> : <p>Ficha cerrada</p>;
  }
  renderEditor(<Harness />);
}

beforeEach(() => {
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
  vi.stubGlobal('matchMedia', vi.fn((query: string) => ({
    matches: false, media: query, onchange: null, addEventListener() {}, removeEventListener() {}, dispatchEvent: () => false,
  })));
});
afterEach(() => { cleanup(); vi.unstubAllGlobals(); });

it('conserva las Aplicaciones al rechazar el descarte o fallar el guardado y permite volver a intentar', async () => {
  const save = vi.fn<(reason: string, applications?: string[]) => boolean>()
    .mockReturnValueOnce(false).mockReturnValueOnce(true);
  setup(save);
  const user = userEvent.setup();
  await user.click(screen.getByText('Seleccionar Conector'));
  await user.click(await screen.findByRole('option', { name: /Conector de prueba/ }));
  await user.click(screen.getByRole('checkbox', { name: 'Créditos' }));
  await user.click(screen.getByRole('button', { name: 'Cancelar' }));
  const discard = await screen.findByRole('dialog', { name: 'Cambios sin guardar' });
  expect(screen.getAllByRole('dialog', { name: 'Cambios sin guardar' })).toHaveLength(1);
  await user.click(within(discard).getByRole('button', { name: 'Seguir editando' }));
  expect(screen.getByRole('checkbox', { name: 'Créditos' }).getAttribute('aria-checked')).toBe('true');
  expect(screen.getByRole('checkbox', { name: 'Comercial' }).getAttribute('aria-checked')).toBe('false');

  const confirm = async () => {
    await waitFor(() => expect(screen.getByRole('button', { name: 'Agregar' })).toHaveProperty('disabled', false));
    await user.click(screen.getByRole('button', { name: 'Agregar' }));
    const message = await screen.findByText('¿Preparar la Cuenta para las Aplicaciones seleccionadas?');
    const dialog = message.closest<HTMLElement>('[role="dialog"]');
    if (!dialog) throw new Error('No se encontró la confirmación del guardado.');
    await user.click(within(dialog).getByRole('button', { name: 'Agregar' }));
  };
  await confirm();
  await waitFor(() => expect(save).toHaveBeenCalledWith('', ['0']));
  expect(screen.getByRole('checkbox', { name: 'Créditos' }).getAttribute('aria-checked')).toBe('true');
  await confirm();
  await screen.findByText('Ficha cerrada');
  expect(screen.queryByRole('dialog', { name: 'Cambios sin guardar' })).toBeNull();
});

it('cierra un alta de receptores limpia y permite confirmar el descarte de una selección', async () => {
  const save = vi.fn();
  const user = userEvent.setup();
  setup(save);
  await user.click(screen.getByRole('button', { name: 'Cancelar' }));
  await screen.findByText('Ficha cerrada');
  expect(screen.queryByRole('dialog', { name: 'Cambios sin guardar' })).toBeNull();
  cleanup();

  setup(save);
  await user.click(screen.getByText('Seleccionar Conector'));
  await user.click(await screen.findByRole('option', { name: /Conector de prueba/ }));
  await user.click(screen.getByRole('checkbox', { name: 'Comercial' }));
  await user.keyboard('{Escape}');
  const discard = await screen.findByRole('dialog', { name: 'Cambios sin guardar' });
  await user.click(within(discard).getByRole('button', { name: 'Descartar' }));
  await screen.findByText('Ficha cerrada');
  expect(save).not.toHaveBeenCalled();
});

it('pide seleccionar las Aplicaciones exactas al crear una Cuenta preparada', async () => {
  const save = vi.fn();
  function Harness() {
    const [applications, setApplications] = useState<string[] | null>([]);
    const [draft, setDraft] = useState<PersonAccountDraft>({
      username: 'cuenta.nueva', source: 'plataforma', domain: '', isPrivileged: false, notes: '',
    });
    return <CreateAccountModal
      open onClose={() => {}} disabled={false} busy={false} draft={draft}
      onDraftChange={(field, value) => setDraft(previous => ({ ...previous, [field]: value }))}
      mode={{
        type: 'create', reason: '', onReasonChange: () => {}, firstConnectorId: connector.connectorId,
        onFirstConnectorChange: () => {}, platforms: [{ id: 'plataforma', name: 'Plataforma' }],
        firstConnectorOptions: [connector], replicate: false, onReplicateChange: () => {},
        includedRows: [connector], omittedRows: [], orderedRows: [connector], connectorRows: [connector],
        expectedConnectorCount: 0, visibleAccounts: [], decisions: {}, onDecisionChange: () => {},
        allowAccountReuse: false, preparation: { canUseExpected: false, applicationIds: applications, onChange: setApplications },
        onConfirm: (reason) => save(reason, applications),
      }}
    />;
  }
  renderEditor(<Harness />);
  const user = userEvent.setup();
  const create = screen.getByRole('button', { name: 'Crear' });
  expect(create).toHaveProperty('disabled', true);
  await user.click(screen.getByRole('checkbox', { name: 'Comercial' }));
  await waitFor(() => expect(create).toHaveProperty('disabled', false));
  await user.click(create);
  const message = await screen.findByText('¿Crear la Cuenta y preparar sus Aplicaciones?');
  const dialog = message.closest<HTMLElement>('[role="dialog"]');
  if (!dialog) throw new Error('No se encontró la confirmación del alta.');
  await user.click(within(dialog).getByRole('button', { name: 'Crear' }));
  await waitFor(() => expect(save).toHaveBeenCalledExactlyOnceWith('', ['1']));
});
