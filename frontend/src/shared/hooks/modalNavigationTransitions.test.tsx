// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { useEffect, useRef } from 'react';
import { createMemoryRouter, RouterProvider, useLocation, useNavigate } from 'react-router-dom';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { SidebarProvider } from '@/components/ui/sidebar';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { useAgileModalManager } from '@/features/agile-governance/shared/hooks/useAgileModalManager';
import type { AgileEntityNavigationKey } from '@/features/agile-governance/shared/hooks/useAgileEntityNavigation';
import { useFunctionalAccessModalManager } from '@/features/functional-access/hooks/useFunctionalAccessModalManager';
import type { FunctionalAccessNavigationKey } from '@/features/functional-access/hooks/useFunctionalAccessNavigation';
import { BreadcrumbActionsProvider } from '@/shared/ui/Breadcrumbs/Breadcrumbs';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { useModalManager } from '@/shared/ui/SplitLayout/useModalManager';
import type { SplitLayoutManager } from '@/shared/ui/SplitLayout/types';
import { CATALOG_ENTITY_ID_KEYS, type CatalogEntityNavigationKey } from './useCatalogEntityNavigation';
import { useCatalogModalNavigation } from './useCatalogModalNavigation';
import { useEditableForm } from './useEditableForm';

type NavigationCase =
  | { family: 'catalog'; key: CatalogEntityNavigationKey }
  | { family: 'agile'; key: AgileEntityNavigationKey }
  | { family: 'technical'; key: FunctionalAccessNavigationKey };
type Item = { id: string; name: string };
const items: Item[] = [{ id: 'first', name: 'Primera ficha' }, { id: 'second', name: 'Segunda ficha' }];
const agileKeys: AgileEntityNavigationKey[] = ['tribeId', 'squadId', 'chapterId', 'guildId', 'agileRoleId', 'roleConfigurationId', 'agileNodeId'];
const technicalKeys: FunctionalAccessNavigationKey[] = ['technicalRoleId', 'technicalPermissionId'];
const cases: NavigationCase[] = [
  ...CATALOG_ENTITY_ID_KEYS.map(key => ({ family: 'catalog' as const, key })),
  ...agileKeys.map(key => ({ family: 'agile' as const, key })),
  ...technicalKeys.map(key => ({ family: 'technical' as const, key })),
];
const representatives: NavigationCase[] = [
  { family: 'catalog', key: 'organizationUnitId' },
  { family: 'agile', key: 'tribeId' },
  { family: 'technical', key: 'technicalRoleId' },
];
const mounts = vi.fn();
const routers: ReturnType<typeof createMemoryRouter>[] = [];

function Draft({ item, editing, onEditingChange }: {
  item: Item; editing: boolean; onEditingChange: (value: boolean) => void;
}) {
  const form = useEditableForm({
    initialValues: { name: item.name },
    isEditing: editing,
    onIsEditingChange: onEditingChange,
    onSubmit: async () => {},
  });
  useEffect(() => { mounts(item.id); }, [item.id]);
  return <>
    <input aria-label="Nombre de ficha" value={form.formData.name} readOnly={!editing}
      onChange={event => form.setFormData({ name: event.target.value })} />
    <button onClick={() => form.setIsEditing(true)}>Editar ficha</button>
    <button onClick={() => form.setIsEditing(false)}>Consultar ficha</button>
  </>;
}

function Surface({ navigationKey, manager, onEditingChange }: {
  navigationKey: NavigationCase['key']; manager: SplitLayoutManager<Item>; onEditingChange: (value: boolean) => void;
}) {
  const navigate = useNavigate();
  const location = useLocation();
  const oldSetter = useRef<((value: boolean) => void) | null>(null);
  useEffect(() => {
    if (manager.selectedId === 'first' && !oldSetter.current) oldSetter.current = onEditingChange;
  }, [manager.selectedId, onEditingChange]);
  return <>
    <output aria-label="Destino">{location.state?.[navigationKey] ?? 'cerrado'}</output>
    <output aria-label="Modo">{location.state?.mode ?? 'cerrado'}</output>
    <button onClick={() => void manager.openView(items[0])}>Abrir primera ficha</button>
    <button onClick={() => navigate('/catalog', { state: { [navigationKey]: 'second', mode: 'view' } })}>Ver relacionada</button>
    <button onClick={() => { if (manager.selectedItem) manager.setSelectedItem?.({ ...manager.selectedItem }); }}>Refrescar ficha</button>
    <button onClick={() => oldSetter.current?.(false)}>Completar acción anterior</button>
    <button onClick={() => void manager.closeModal()}>Cerrar ficha</button>
    <SplitLayout rows={items} columns={[]} getRowId={item => item.id} manager={manager}
      selected={items.find(item => item.id === manager.selectedId) ?? null} layoutMode="split"
      editSlot={item => <Draft key={item.id} item={item} editing={Boolean(manager.isEditing)} onEditingChange={onEditingChange} />} />
    <SataxisDialogHost />
  </>;
}

function Catalog({ navigationKey }: { navigationKey: CatalogEntityNavigationKey }) {
  const base = useModalManager<Item>();
  const { manager, setEditing } = useCatalogModalNavigation(navigationKey, base);
  return <Surface navigationKey={navigationKey} manager={manager} onEditingChange={setEditing} />;
}
function Agile({ navigationKey }: { navigationKey: AgileEntityNavigationKey }) {
  const { manager } = useAgileModalManager<Item>(navigationKey, { items });
  return <Surface navigationKey={navigationKey} manager={manager} onEditingChange={manager.setIsEditing} />;
}
const resolveItem = async (id: string) => items.find(item => item.id === id) ?? null;
function Technical({ navigationKey }: { navigationKey: FunctionalAccessNavigationKey }) {
  const { manager } = useFunctionalAccessModalManager<Item>(navigationKey, { resolveItem });
  return <Surface navigationKey={navigationKey} manager={manager} onEditingChange={manager.setIsEditing} />;
}
function open(testCase: NavigationCase) {
  const page = testCase.family === 'catalog' ? <Catalog navigationKey={testCase.key} />
    : testCase.family === 'agile' ? <Agile navigationKey={testCase.key} />
    : <Technical navigationKey={testCase.key} />;
  const router = createMemoryRouter([{
    path: '/catalog', element: <SidebarProvider><BreadcrumbActionsProvider>{page}</BreadcrumbActionsProvider></SidebarProvider>,
  }], { initialEntries: ['/catalog'] });
  routers.push(router);
  render(<RouterProvider router={router} />);
  fireEvent.click(screen.getByRole('button', { name: 'Abrir primera ficha' }));
  return router;
}
async function expectSelection(id: 'first' | 'second', mode = 'view') {
  await waitFor(() => {
    expect(screen.getByLabelText('Destino').textContent).toBe(id);
    expect(screen.getByLabelText('Modo').textContent).toBe(mode);
    expect((screen.getByRole('textbox', { name: 'Nombre de ficha' }) as HTMLInputElement).value)
      .toBe(items.find(item => item.id === id)?.name);
  });
}
beforeEach(() => {
  mounts.mockClear();
  vi.stubGlobal('matchMedia', vi.fn(() => ({ matches: false, addEventListener() {}, removeEventListener() {} })));
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
  HTMLElement.prototype.scrollIntoView = vi.fn();
});
afterEach(() => { cleanup(); routers.splice(0).forEach(router => router.dispose()); vi.unstubAllGlobals(); });

it.each(cases)('mantiene una única apertura al consultar otra ficha ($family/$key)', async testCase => {
  open(testCase);
  await expectSelection('first');
  fireEvent.click(screen.getByRole('button', { name: 'Ver relacionada' }));
  await expectSelection('second');
  await act(async () => { await new Promise(resolve => setTimeout(resolve, 0)); });
  expect(screen.getByLabelText('Destino').textContent).toBe('second');
  expect(mounts.mock.calls.map(([id]) => id)).toEqual(['first', 'second']);
  expect(screen.queryByRole('dialog', { name: 'Cambios sin guardar' })).toBeNull();
});

it.each(representatives)('ignora un callback tardío de la ficha anterior ($family)', async testCase => {
  open(testCase);
  await expectSelection('first');
  fireEvent.click(screen.getByRole('button', { name: 'Ver relacionada' }));
  await expectSelection('second');
  fireEvent.click(screen.getByRole('button', { name: 'Editar ficha' }));
  await expectSelection('second', 'edit');
  fireEvent.click(screen.getByRole('button', { name: 'Completar acción anterior' }));
  await expectSelection('second', 'edit');
});

it.each(representatives)('conserva el borrador al rechazar y permite abrir el destino al descartar ($family)', async testCase => {
  open(testCase);
  await expectSelection('first');
  fireEvent.click(screen.getByRole('button', { name: 'Editar ficha' }));
  const field = screen.getByRole('textbox', { name: 'Nombre de ficha' }) as HTMLInputElement;
  fireEvent.change(field, { target: { value: 'Borrador conservado' } });
  fireEvent.click(screen.getByRole('button', { name: 'Ver relacionada' }));
  await screen.findByRole('dialog', { name: 'Cambios sin guardar' });
  fireEvent.click(screen.getByRole('button', { name: 'Refrescar ficha' }));
  fireEvent.click(screen.getByRole('button', { name: 'Seguir editando' }));
  await waitFor(() => expect(screen.getByLabelText('Destino').textContent).toBe('first'));
  expect(field.value).toBe('Borrador conservado');
  expect(screen.getByLabelText('Modo').textContent).toBe('edit');
  fireEvent.click(screen.getByRole('button', { name: 'Ver relacionada' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Descartar' }));
  await expectSelection('second');
  expect(screen.queryByRole('dialog', { name: 'Cambios sin guardar' })).toBeNull();
});

it.each(representatives)('Atrás rechaza el cierre sin perder borrador y lo permite al confirmar ($family)', async testCase => {
  const router = open(testCase);
  await expectSelection('first');
  fireEvent.click(screen.getByRole('button', { name: 'Editar ficha' }));
  const field = screen.getByRole('textbox', { name: 'Nombre de ficha' }) as HTMLInputElement;
  fireEvent.change(field, { target: { value: 'Borrador de historial' } });
  await act(async () => { await router.navigate(-1); });
  fireEvent.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  await waitFor(() => expect(screen.getByLabelText('Destino').textContent).toBe('first'));
  expect(field.value).toBe('Borrador de historial');
  await act(async () => { await router.navigate(-1); });
  fireEvent.click(await screen.findByRole('button', { name: 'Descartar' }));
  await waitFor(() => expect(screen.getByLabelText('Destino').textContent).toBe('cerrado'));
  expect(screen.queryByRole('textbox', { name: 'Nombre de ficha' })).toBeNull();
});
