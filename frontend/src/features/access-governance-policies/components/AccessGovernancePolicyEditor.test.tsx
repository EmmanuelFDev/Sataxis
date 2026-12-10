// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { useModalManager } from '@/shared/ui/SplitLayout/useModalManager';
import { AccessGovernancePolicyEditor } from './AccessGovernancePolicyEditor';
import { accessGovernancePolicyDraftFrom, emptyAccessGovernancePolicyDraft, type AccessGovernancePolicy, type AccessGovernancePolicyDraft } from '../domain/accessGovernancePolicyModel';

const queryState = vi.hoisted(() => ({ isError: false, governed: false, reasonOperations: vi.fn(), refetch: vi.fn() }));
vi.mock('@/shared/hooks/useMediaQuery', () => ({ useMediaQuery: () => false }));
vi.mock('@/shared/governed-operations/useModelReasonPolicies', () => ({
  useModelReasonPolicies: () => (operations: string[]) => {
    queryState.reasonOperations(operations);
    return { mode: 'Optional', requiredByApproval: false, governed: queryState.governed };
  },
}));
vi.mock('../hooks/useAccessGovernancePolicyQuery', () => ({
  useAccessGovernancePolicyQuery: (_id: string, placeholder?: AccessGovernancePolicy) => ({
    data: placeholder, isPending: false, isError: queryState.isError,
    isFetchedAfterMount: true, isSuccess: !queryState.isError, isRefetchError: queryState.isError,
    refetch: async () => { queryState.refetch(); return { isSuccess: true, isRefetchError: false, data: placeholder }; },
  }),
}));
vi.mock('../hooks/useAccessGovernancePolicyCatalogs', () => ({
  useAccessGovernancePolicyCatalogs: () => ({
    platforms: [], applications: [], connectors: [], availableApplications: [], availableConnectors: [], scopes: [],
    connectorTypes: [], technicalActions: [], platformMap: new Map(), applicationMap: new Map(), connectorMap: new Map(), isLoading: false,
  }),
}));

afterEach(() => { cleanup(); queryState.isError = false; queryState.governed = false; queryState.reasonOperations.mockClear(); queryState.refetch.mockClear(); vi.restoreAllMocks(); });
beforeEach(() => {
  vi.spyOn(api, 'raw').mockImplementation(async <T,>(path: string) => (
    path.endsWith('/structure-locks') ? [] : { entityId: '11111111-1111-4111-8111-111111111111',
      isDeleted: false, governedOperations: [], creationPending: false }
  ) as T);
});
const policy: AccessGovernancePolicy = { ...emptyAccessGovernancePolicyDraft,
  id: '11111111-1111-4111-8111-111111111111', code: 'ACCESO', name: 'Operaciones de acceso', rowVersion: 'AAAAAAAAAAE=' };
type Save = (draft: AccessGovernancePolicyDraft, original?: AccessGovernancePolicy) => Promise<AccessGovernancePolicy>;

function Harness({ item, save, initialMode = 'edit' }: { item?: AccessGovernancePolicy; save: Save; initialMode?: 'view' | 'edit' }) {
  const manager = useModalManager<AccessGovernancePolicy>(item ? initialMode : 'create', item ?? null);
  const editor = () => <AccessGovernancePolicyEditor
    policyId={item?.id}
    placeholder={item}
    isEditing={item ? manager.isEditing : undefined}
    onIsEditingChange={item ? manager.setIsEditing : undefined}
    onSubmit={save}
    onClose={() => manager.closeModal()}
  />;
  return <>
    <button onClick={() => { void manager.closeModal(); }}>Cerrar ficha</button>
    {manager.isOpen ? <SplitLayout<AccessGovernancePolicy>
      rows={item ? [item] : []}
      columns={[]}
      getRowId={row => row.id}
      manager={manager}
      layoutMode="split"
      createSlot={editor}
      editSlot={editor}
    /> : <p>Ficha cerrada</p>}
    <SataxisDialogHost />
  </>;
}

function mount(item: AccessGovernancePolicy | undefined, save: Save, initialMode: 'view' | 'edit' = 'edit') {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const content = (current: AccessGovernancePolicy | undefined) => <MemoryRouter><QueryClientProvider client={client}>
    <Harness item={current} save={save} initialMode={initialMode} />
  </QueryClientProvider></MemoryRouter>;
  const result = render(content(item));
  return { ...result, refresh: (current: AccessGovernancePolicy) => result.rerender(content(current)) };
}

it('pasar de consulta a edición no relee la PA ni su gobierno y conserva rowVersion ante un conflicto', async () => {
  const save = vi.fn<Save>().mockRejectedValue(new Error('Conflicto de versión'));
  mount(policy, save, 'view');
  const name = await screen.findByRole('textbox', { name: /Nombre/ });
  const initialCalls = vi.mocked(api.raw).mock.calls.length;
  fireEvent.click(screen.getByRole('button', { name: 'Editar (E)' }));
  await screen.findByRole('button', { name: 'Guardar' });
  expect(queryState.refetch).not.toHaveBeenCalled();
  expect(api.raw).toHaveBeenCalledTimes(initialCalls);
  fireEvent.change(name, { target: { value: 'Borrador protegido' } });
  fireEvent.click(screen.getByRole('button', { name: 'Guardar' }));
  fireEvent.click(within(await screen.findByRole('dialog')).getByRole('button', { name: 'Guardar' }));
  await waitFor(() => expect(save).toHaveBeenCalledWith(expect.objectContaining({ name: 'Borrador protegido' }),
    expect.objectContaining({ rowVersion: policy.rowVersion })));
  expect((name as HTMLInputElement).value).toBe('Borrador protegido');
});

it.each([false, true])('consulta Motivo sólo para las operaciones que el guardado va a solicitar (edición gobernada: %s)', async governed => {
  queryState.governed = governed;
  const save = vi.fn<Save>().mockResolvedValue({ ...policy, governedTask: { id: 'propuesta' } });
  mount({ ...policy, status: 'Active' }, save);
  const name = await screen.findByRole('textbox', { name: /Nombre/ });
  fireEvent.change(name, { target: { value: 'Definición revisada' } });
  fireEvent.click(screen.getByRole('button', { name: 'Guardar' }));
  const confirmation = await screen.findByRole('dialog');
  expect(queryState.reasonOperations).toHaveBeenLastCalledWith(governed ? ['UpdateAttributes'] : ['UpdateAttributes', 'Activate']);
  expect(save).not.toHaveBeenCalled();
  fireEvent.change(within(confirmation).getByRole('textbox', { name: /^Motivo/ }), { target: { value: 'Revisión humana' } });
  fireEvent.click(within(confirmation).getByRole('button', { name: 'Guardar' }));
  await waitFor(() => expect(save).toHaveBeenCalledTimes(1));
});

it('conserva las acciones y la versión al refrescar o fallar y permite rechazar o aceptar el descarte', async () => {
  const save = vi.fn<Save>().mockRejectedValue(new Error('Conflicto de versión'));
  const view = mount(policy, save);
  fireEvent.click(await screen.findByRole('tab', { name: 'Alcance' }));
  fireEvent.click(screen.getByRole('switch', { name: 'Otorgamiento de acceso' }));
  expect(screen.getByRole('switch', { name: 'Revocación de acceso' }).getAttribute('aria-checked')).toBe('true');
  view.refresh({ ...policy, name: 'Modificada remotamente', rowVersion: 'AAAAAAAAAAI=' });
  expect(screen.getByRole('switch', { name: 'Otorgamiento de acceso' }).getAttribute('aria-checked')).toBe('false');
  fireEvent.click(screen.getByRole('button', { name: 'Guardar' }));
  const confirmation = await screen.findByRole('dialog');
  fireEvent.change(within(confirmation).getByRole('textbox', { name: /^Motivo/ }), { target: { value: 'Revisar alcance sin perder el borrador' } });
  fireEvent.click(within(confirmation).getByRole('button', { name: 'Guardar' }));
  await waitFor(() => expect(save).toHaveBeenCalledWith(expect.objectContaining({ appliesToGrant: false, appliesToRevoke: true,
    operationReason: 'Revisar alcance sin perder el borrador' }),
    expect.objectContaining({ rowVersion: policy.rowVersion, name: policy.name })));
  await waitFor(() => expect(screen.getByRole('button', { name: 'Guardar' }).hasAttribute('disabled')).toBe(false));
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar ficha' }));
  expect(await screen.findByRole('button', { name: 'Seguir editando' })).toBeTruthy();
  expect(screen.getAllByRole('dialog')).toHaveLength(1);
  fireEvent.click(screen.getByRole('button', { name: 'Seguir editando' }));
  await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
  expect(screen.getByRole('switch', { name: 'Otorgamiento de acceso' }).getAttribute('aria-checked')).toBe('false');
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar ficha' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Descartar' }));
  expect(await screen.findByText('Ficha cerrada')).toBeTruthy();
});

it('un alta con sólo una operación modificada se protege y volver al valor inicial permite cerrar sin aviso', async () => {
  const save = vi.fn<Save>();
  mount(undefined, save);
  fireEvent.click(await screen.findByRole('tab', { name: 'Gobierno' }));
  fireEvent.click(screen.getByRole('switch', { name: 'Requiere evidencia' }));
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar ficha' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
  fireEvent.click(screen.getByRole('switch', { name: 'Requiere evidencia' }));
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar ficha' }));
  expect(await screen.findByText('Ficha cerrada')).toBeTruthy();
  expect(screen.queryByRole('dialog')).toBeNull();
  expect(save).not.toHaveBeenCalled();
});

it('un error al refrescar conserva el editor, el borrador y su protección de cierre', async () => {
  const view = mount(policy, vi.fn<Save>());
  fireEvent.click(await screen.findByRole('tab', { name: 'Gobierno' }));
  fireEvent.click(screen.getByRole('switch', { name: 'Requiere evidencia' }));
  queryState.isError = true;
  view.refresh(policy);
  expect(screen.getByRole('switch', { name: 'Requiere evidencia' }).getAttribute('aria-checked')).toBe('true');
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar ficha' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
  expect(screen.getByRole('switch', { name: 'Requiere evidencia' }).getAttribute('aria-checked')).toBe('true');
});

it('bloquea el cierre durante el guardado y lo permite sin descarte después de la respuesta confirmada', async () => {
  let finish!: (value: AccessGovernancePolicy) => void;
  const save = vi.fn<Save>().mockImplementation(() => new Promise(resolve => { finish = resolve; }));
  const existing = { ...policy, requiresEvidence: true };
  mount(existing, save);
  fireEvent.click(await screen.findByRole('tab', { name: 'Gobierno' }));
  expect(screen.getByRole('switch', { name: 'Requiere evidencia' }).getAttribute('aria-checked')).toBe('true');
  fireEvent.click(screen.getByRole('tab', { name: 'Alcance' }));
  fireEvent.click(screen.getByRole('switch', { name: 'Otorgamiento de acceso' }));
  fireEvent.click(screen.getByRole('button', { name: 'Guardar' }));
  fireEvent.click(within(await screen.findByRole('dialog')).getByRole('button', { name: 'Guardar' }));
  await waitFor(() => expect(save).toHaveBeenCalledExactlyOnceWith(
    expect.objectContaining({ appliesToGrant: false, requiresEvidence: true }),
    expect.objectContaining({ id: existing.id, rowVersion: existing.rowVersion, requiresEvidence: true })));
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar ficha' }));
  expect(screen.queryByText('Ficha cerrada')).toBeNull();
  await act(async () => finish({ ...existing, appliesToGrant: false, rowVersion: 'AAAAAAAAAAI=' }));
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar ficha' }));
  expect(await screen.findByText('Ficha cerrada')).toBeTruthy();
  expect(screen.queryByRole('dialog')).toBeNull();
});

it('la hidratación inicial de las operaciones persistidas no crea cambios pendientes', async () => {
  const saved = { ...policy, appliesToGrant: false, requiresEvidence: true };
  expect(accessGovernancePolicyDraftFrom(saved).appliesToRevoke).toBe(true);
  mount(saved, vi.fn<Save>());
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar ficha' }));
  expect(await screen.findByText('Ficha cerrada')).toBeTruthy();
  expect(screen.queryByRole('dialog')).toBeNull();
});

it.each([false, true])('cierra el alta confirmada sin dejar Crear bloqueado ni pedir descarte (gobernada: %s)', async governed => {
  let finish!: (value: AccessGovernancePolicy) => void;
  const save = vi.fn<Save>().mockImplementation(() => new Promise(resolve => { finish = resolve; }));
  mount(undefined, save);
  fireEvent.change(await screen.findByRole('textbox', { name: /Código/ }), { target: { value: 'PA-QA' } });
  fireEvent.change(screen.getByRole('textbox', { name: /Nombre/ }), { target: { value: 'Política QA' } });
  fireEvent.click(screen.getByRole('button', { name: 'Crear' }));
  const confirmation = await screen.findByRole('dialog');
  fireEvent.change(within(confirmation).getByRole('textbox', { name: /^Motivo/ }), { target: { value: 'Crear política de prueba' } });
  fireEvent.click(within(confirmation).getByRole('button', { name: 'Crear' }));
  await waitFor(() => expect(save).toHaveBeenCalledExactlyOnceWith(
    expect.objectContaining({ requiresEvidence: false }), undefined));
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar ficha' }));
  expect(screen.queryByText('Ficha cerrada')).toBeNull();
  await act(async () => finish({ ...policy, code: 'PA-QA', name: 'Política QA',
    governedTask: governed ? { id: 'propuesta-qa' } : null }));
  expect(await screen.findByText('Ficha cerrada')).toBeTruthy();
  expect(screen.queryByRole('dialog')).toBeNull();
  expect(screen.queryByRole('button', { name: 'Crear' })).toBeNull();
  expect(save).toHaveBeenCalledOnce();
});

it('un alta rechazada conserva el borrador y el Motivo para corregir o reintentar', async () => {
  const save = vi.fn<Save>().mockRejectedValue(new Error('Código duplicado'));
  mount(undefined, save);
  fireEvent.change(await screen.findByRole('textbox', { name: /Código/ }), { target: { value: 'PA-QA' } });
  fireEvent.change(screen.getByRole('textbox', { name: /Nombre/ }), { target: { value: 'Política QA' } });
  fireEvent.click(screen.getByRole('button', { name: 'Crear' }));
  const confirmation = await screen.findByRole('dialog');
  fireEvent.change(within(confirmation).getByRole('textbox', { name: /^Motivo/ }), { target: { value: 'Motivo conservado' } });
  fireEvent.click(within(confirmation).getByRole('button', { name: 'Crear' }));
  await waitFor(() => expect(save).toHaveBeenCalledOnce());
  await waitFor(() => expect(screen.getByRole('button', { name: 'Crear' }).hasAttribute('disabled')).toBe(false));
  expect(screen.queryByText('Ficha cerrada')).toBeNull();
  expect((screen.getByRole('textbox', { name: /Nombre/ }) as HTMLInputElement).value).toBe('Política QA');
  fireEvent.click(screen.getByRole('button', { name: 'Crear' }));
  expect((within(await screen.findByRole('dialog')).getByRole('textbox', { name: /^Motivo/ }) as HTMLTextAreaElement).value).toBe('Motivo conservado');
});
