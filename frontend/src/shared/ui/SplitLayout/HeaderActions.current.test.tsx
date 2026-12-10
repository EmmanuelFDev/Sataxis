// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { StrictMode, useState } from 'react';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { BreadcrumbActions, BreadcrumbActionsProvider, useBreadcrumbActions } from '../Breadcrumbs/Breadcrumbs';
import { SplitLayout } from './SplitLayout';
import { EditableDetailPanel } from './EditableDetailPanel';
import { useModalManager } from './useModalManager';
import { useDetailTitle } from './useDetailTitle';

vi.mock('@/shared/hooks/useMediaQuery', () => ({ useMediaQuery: () => false }));
beforeEach(() => {
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
  vi.stubGlobal('matchMedia', () => ({ matches: false, addListener() {}, removeListener() {}, addEventListener() {}, removeEventListener() {} }));
  vi.spyOn(window, 'scrollTo').mockImplementation(() => {});
});
afterEach(() => { cleanup(); vi.restoreAllMocks(); vi.unstubAllGlobals(); });

function Header() {
  const ctx = useBreadcrumbActions();
  return <nav aria-label="Encabezado registrado">{ctx?.title}{ctx?.actions}<button onClick={() => ctx?.onBack?.()}>Atrás registrado</button></nav>;
}

it('mantiene botones y Atrás vigentes con children y callbacks inline sin realimentar el render', async () => {
  const called = vi.fn();
  function Page() {
    useBreadcrumbActions();
    const [finished, setFinished] = useState(false);
    return <>
      <button onClick={() => setFinished(true)}>Finalizar ejecución</button>
      <BreadcrumbActions title={finished ? 'Resultado final' : 'En ejecución'} onBack={() => called(finished, 'atrás')}>
        {finished && <button onClick={() => called(finished, 'verificar')}>Verificar ejecución</button>}
      </BreadcrumbActions>
    </>;
  }
  render(<StrictMode><MemoryRouter><BreadcrumbActionsProvider><Header /><Page /></BreadcrumbActionsProvider></MemoryRouter></StrictMode>);
  fireEvent.click(screen.getByRole('button', { name: 'Finalizar ejecución' }));
  const header = within(screen.getByRole('navigation', { name: 'Encabezado registrado' }));
  fireEvent.click(await header.findByRole('button', { name: 'Verificar ejecución' }));
  fireEvent.click(header.getByRole('button', { name: 'Atrás registrado' }));
  expect(called.mock.calls).toEqual([[true, 'verificar'], [true, 'atrás']]);
  expect(header.getByText('Resultado final')).toBeTruthy();
});

type Item = { id: string; name: string };
it.each([false, true])('muestra Editar bloqueado sólo con permiso de edición (%s)', async canEdit => {
  const item = { id: 'consulta', name: 'Ficha de consulta' };
  const edit = vi.fn();
  function Page() {
    const manager = useModalManager<Item>('view', item);
    return <SplitLayout<Item> layoutMode="modal" manager={manager} rows={[item]} columns={[]}
      getRowId={row => row.id} getItemTitle={row => row.name} total={1}
      editSlot={() => <EditableDetailPanel item={item} canEdit={canEdit} editDisabled
        editTooltip="Editar ficha" onIsEditingChange={edit}>{() => <p>Detalle disponible</p>}</EditableDetailPanel>} />;
  }
  render(<MemoryRouter><BreadcrumbActionsProvider><Header /><Page /></BreadcrumbActionsProvider></MemoryRouter>);
  await screen.findByText('Detalle disponible');
  const button = screen.queryByRole<HTMLButtonElement>('button', { name: 'Editar ficha' });
  if (canEdit) expect(button?.disabled).toBe(true);
  else expect(button).toBeNull();
  fireEvent.keyDown(document, { key: 'e' });
  expect(edit).not.toHaveBeenCalled();
});

it.each(['modal', 'fullscreen'] as const)('actualiza Eliminar y el título sin remontar la ficha (%s)', async layoutMode => {
  const deleted = vi.fn();
  const original: Item = { id: 'squad', name: 'Nombre anterior' };
  function Detail({ item, ready }: { item: Item; ready: boolean }) {
    useDetailTitle(item.id, item.name);
    return <EditableDetailPanel item={item} onDelete={current => { if (ready) deleted(current.name); }}>
      {() => <p>Ficha leída</p>}
    </EditableDetailPanel>;
  }
  function Page() {
    const manager = useModalManager<Item>('view', original);
    const [ready, setReady] = useState(false);
    const [item, setItem] = useState(original);
    return <>
      <button onClick={() => { setReady(true); setItem({ ...original, name: 'Nombre aplicado por Worker' }); }}>Aplicar resultado remoto</button>
      <SplitLayout<Item> layoutMode={layoutMode} manager={manager} rows={[original]} columns={[]}
        getRowId={row => row.id} getItemTitle={row => row.name} total={1}
        editSlot={() => <Detail item={item} ready={ready} />} />
    </>;
  }
  render(<StrictMode><MemoryRouter><BreadcrumbActionsProvider><Header /><Page /></BreadcrumbActionsProvider></MemoryRouter></StrictMode>);
  await screen.findByText('Ficha leída');
  fireEvent.click(screen.getByRole('button', { name: 'Aplicar resultado remoto' }));
  await waitFor(() => expect(screen.getAllByText('Nombre aplicado por Worker').length).toBeGreaterThan(0));
  fireEvent.click(screen.getByRole('button', { name: 'Eliminar' }));
  expect(deleted).toHaveBeenCalledExactlyOnceWith('Nombre aplicado por Worker');
});

it.each(['modal', 'fullscreen'] as const)('no calcula títulos con la referencia que sólo contiene un ID (%s)', async layoutMode => {
  type Configuration = { id: string; role: string; structure: string };
  const resolved: Configuration = { id: 'remote', role: 'Rol recibido', structure: 'Tribe recibida' };
  const getTitle = vi.fn((row: Configuration) => `${row.role} · ${row.structure}`);
  function Detail({ item }: { item: Configuration | null }) {
    useDetailTitle(item?.id, item ? `${item.role} · ${item.structure}` : undefined);
    return <p>{item ? 'Ficha recibida' : 'Cargando referencia'}</p>;
  }
  function Page() {
    const manager = useModalManager<Configuration>();
    const [item, setItem] = useState<Configuration | null>(null);
    return <>
      <button onClick={() => void manager.openViewById(resolved.id)}>Abrir fuera de página</button>
      <button onClick={() => setItem(resolved)}>Resolver detalle</button>
      <SplitLayout<Configuration> layoutMode={layoutMode} manager={manager} rows={[]} columns={[]}
        getRowId={row => row.id} getItemTitle={getTitle} total={0}
        editSlot={() => <Detail item={item} />} />
    </>;
  }
  render(<StrictMode><MemoryRouter><BreadcrumbActionsProvider><Header /><Page /></BreadcrumbActionsProvider></MemoryRouter></StrictMode>);
  fireEvent.click(screen.getByRole('button', { name: 'Abrir fuera de página' }));
  await screen.findByText('Cargando referencia');
  expect(screen.queryByText(/undefined/)).toBeNull();
  expect(screen.getAllByText('Detalle').length).toBeGreaterThan(0);
  expect(getTitle).not.toHaveBeenCalled();
  fireEvent.click(screen.getByRole('button', { name: 'Resolver detalle' }));
  await waitFor(() => expect(screen.getAllByText('Rol recibido · Tribe recibida').length).toBeGreaterThan(0));
  expect(screen.queryByText(/undefined/)).toBeNull();
  expect(getTitle).not.toHaveBeenCalled();
});
