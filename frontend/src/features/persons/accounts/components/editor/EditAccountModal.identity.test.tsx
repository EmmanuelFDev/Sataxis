// @vitest-environment jsdom
import { useState } from 'react';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter, RouterProvider } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { UnsavedChangesNavigationProvider } from '@/shared/hooks/UnsavedChangesNavigationProvider';
import type { AccountEditMode, PersonAccountDraft } from '../../domain/accountEditorTypes';
import { EditAccountModal } from './EditAccountModal';
vi.mock('@/features/auth/AuthContext', () => ({ useResourcePermission: () => true }));

vi.mock('@/features/access-approval-policy/hooks/useActionExecutionPolicy', () => ({
  useActionExecutionPolicy: () => ({ isReady: true, operationReasonMode: 'Hidden' }),
}));
vi.mock('@/features/connectors/components/ConnectorSelect', () => ({ ConnectorSelect: () => <span>Conector conservado</span> }));
afterEach(cleanup);

function openEditor(canCorrectIdentity: boolean | undefined, save = vi.fn(), bound = true) {
  const account: AccountEditMode['account'] = { id: 'cuenta', username: 'cmartinez', domain: 'nova.com.ar',
    accountType: 'Named', status: 'Active', isPrivileged: false, isTechnical: false, isOrphan: false,
    rowVersion: 'original', technicalPlatformId: 'plataforma', canCorrectIdentity };
  function Harness() {
    const [open, setOpen] = useState(true);
    const [draft, setDraft] = useState<PersonAccountDraft>({ username: account.username, domain: account.domain!,
      source: 'plataforma', notes: '', isPrivileged: false });
    return <><EditAccountModal open={open} onClose={() => setOpen(false)} disabled={false} busy={false}
      draft={draft} onDraftChange={(field, value) => setDraft(current => ({ ...current, [field]: value }))}
      mode={{ type: 'edit', account, platformId: 'plataforma', deletionPending: false, connectorRows: [],
        accountItems: bound ? [{ accountId: 'cuenta', accountName: 'cmartinez', businessApplicationId: 'app', applicationName: 'AD',
          connectorId: 'conector', connectorName: 'AD', connectorCode: 'AD', technicalPlatformId: 'plataforma',
          technicalPlatformName: 'Windows', accountStatus: 'Active', accountDeletionPending: false,
          status: 'Active', selectionSource: 'Manual', pendingTaskCount: 0, connectorIdentities: [], access: [], remediationTasks: [] }] : [],
        onConfirm: save }} /><SataxisDialogHost /></>;
  }
  const router = createMemoryRouter([{ path: '/', element: <UnsavedChangesNavigationProvider><Harness /></UnsavedChangesNavigationProvider> },
    { path: '/otra', element: <p>Otra pantalla</p> }]);
  render(<RouterProvider router={router} />);
  return { router, save };
}

it.each([false, undefined])('protege identidad sin habilitación autoritativa (%s)', canCorrect => {
  openEditor(canCorrect);
  expect((screen.getByLabelText(/^Nombre de cuenta/) as HTMLInputElement).disabled).toBe(true);
  expect((screen.getByLabelText(/^Dominio/) as HTMLInputElement).disabled).toBe(true);
});

it('conserva nombre y dominio al rechazar descarte y sólo cierra al aceptarlo', async () => {
  openEditor(true); const user = userEvent.setup();
  const name = screen.getByLabelText(/^Nombre de cuenta/) as HTMLInputElement;
  const domain = screen.getByLabelText(/^Dominio/) as HTMLInputElement;
  fireEvent.change(name, { target: { value: 'cmartinez_pr2' } });
  fireEvent.change(domain, { target: { value: 'corregido.example' } });
  await user.click(screen.getByRole('button', { name: 'Cancelar' }));
  expect(screen.getAllByRole('button', { name: 'Seguir editando' })).toHaveLength(1);
  await user.click(screen.getByRole('button', { name: 'Seguir editando' }));
  expect(name.value).toBe('cmartinez_pr2'); expect(domain.value).toBe('corregido.example');
  await user.click(screen.getByRole('button', { name: 'Cancelar' }));
  await user.click(screen.getByRole('button', { name: /Descartar/ }));
  await waitFor(() => expect(screen.queryByLabelText(/^Nombre de cuenta/)).toBeNull());
});

it('volver a los valores originales retira el aviso de descarte', async () => {
  openEditor(true); const user = userEvent.setup();
  const name = screen.getByLabelText(/^Nombre de cuenta/);
  fireEvent.change(name, { target: { value: 'cmartinez_pr2' } });
  fireEvent.change(name, { target: { value: 'cmartinez' } });
  await user.click(screen.getByRole('button', { name: 'Cancelar' }));
  await waitFor(() => expect(screen.queryByLabelText(/^Nombre de cuenta/)).toBeNull());
  expect(screen.queryByRole('button', { name: 'Seguir editando' })).toBeNull();
});

it('envía la corrección con su borrador y conserva valores si el guardado no cierra', async () => {
  const { save } = openEditor(true); const user = userEvent.setup();
  fireEvent.change(screen.getByLabelText(/^Nombre de cuenta/), { target: { value: 'cmartinez_pr2' } });
  await user.click(screen.getByRole('button', { name: 'Guardar' }));
  const confirmation = await screen.findByRole('dialog', { name: 'Guardar Cuenta' });
  await user.click(within(confirmation).getByRole('button', { name: 'Guardar' }));
  await waitFor(() => expect(save).toHaveBeenCalledWith(expect.objectContaining({
    draft: expect.objectContaining({ username: 'cmartinez_pr2', domain: 'nova.com.ar' }),
  })));
  expect((screen.getByLabelText(/^Nombre de cuenta/) as HTMLInputElement).value).toBe('cmartinez_pr2');
});

it('permite corregir una Cuenta todavía sin Conectores', async () => {
  const { save } = openEditor(true, vi.fn(), false); const user = userEvent.setup();
  fireEvent.change(screen.getByLabelText(/^Nombre de cuenta/), { target: { value: 'corregida' } });
  await user.click(screen.getByRole('button', { name: 'Guardar' }));
  const confirmation = await screen.findByRole('dialog', { name: 'Guardar Cuenta' });
  await user.click(within(confirmation).getByRole('button', { name: 'Guardar' }));
  await waitFor(() => expect(save).toHaveBeenCalledTimes(1));
});

it('protege la corrección de dominio al navegar con el router real', async () => {
  const { router } = openEditor(true); const user = userEvent.setup();
  fireEvent.change(screen.getByLabelText(/^Dominio/), { target: { value: 'otro.example' } });
  void router.navigate('/otra');
  await user.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  expect(router.state.location.pathname).toBe('/');
  expect((screen.getByLabelText(/^Dominio/) as HTMLInputElement).value).toBe('otro.example');
  void router.navigate('/otra');
  await user.click(await screen.findByRole('button', { name: /Descartar/ }));
  await screen.findByText('Otra pantalla');
  expect(router.state.location.pathname).toBe('/otra');
});
