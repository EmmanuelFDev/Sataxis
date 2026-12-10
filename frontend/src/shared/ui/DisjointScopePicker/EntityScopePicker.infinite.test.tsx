// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, renderHook, screen, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider, focusManager, onlineManager } from '@tanstack/react-query';
import { useState, type PropsWithChildren } from 'react';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import type { EnterpriseLookupItem } from '@/features/catalog/enterpriseLookupModel';
import { certificationProcessApi } from '@/features/certification-process/services/certificationProcessApi';
import { EntityScopePicker } from './EntityScopePicker';
import { useEntityScopeOptions, type DimensionType } from './useEntityScopeOptions';

const dimensions: DimensionType[] = ['Company','OrganizationUnit','Position','LaborRole','Person',
  'TechnicalPlatform','Application','Connector','TechnicalRole','TechnicalPermission','Tribe','Squad','Chapter','Guild','AgileRole'];
const rows: EnterpriseLookupItem[] = Array.from({ length: 33 }, (_, index) => ({
  id: `00000000-0000-4000-8000-${String(index + 1).padStart(12, '0')}`,
  code: `POS${index + 1}`,
  name: index < 30 ? `Posición ${String(index + 1).padStart(2,'0')}` : ['Operador Bancario','Responsable','Supervisor Operativo'][index - 30],
  kind: 'Position', status: 'Active',
}));
const clients: QueryClient[] = [];
function wrapper() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  clients.push(client);
  return { client, Wrapper: ({ children }: PropsWithChildren) => <QueryClientProvider client={client}>{children}</QueryClientProvider> };
}
beforeEach(() => {
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
  vi.stubGlobal('matchMedia', vi.fn(() => ({matches:false,addEventListener() {},removeEventListener() {}})));
  vi.spyOn(certificationProcessApi,'fetchScopeOptions').mockImplementation(async request => {
    const filtered = rows.filter(row => !request.search || row.name.includes(request.search));
    return { items: filtered.slice((request.page-1)*request.pageSize,request.page*request.pageSize), total: filtered.length,
      page: request.page, pageSize: request.pageSize };
  });
});
afterEach(() => {
  cleanup(); clients.splice(0).forEach(client => client.clear()); vi.restoreAllMocks(); vi.unstubAllGlobals();
  focusManager.setFocused(undefined); onlineManager.setOnline(true);
});

it.each(dimensions)('recorre todas las páginas de %s bajo demanda, sin precargar el catálogo', async dimensionType => {
  const { Wrapper } = wrapper();
  const { result } = renderHook(() => useEntityScopeOptions({ dimensionType, isOpen:true }), { wrapper:Wrapper });
  await waitFor(() => expect(result.current.items).toHaveLength(30));
  expect(certificationProcessApi.fetchScopeOptions).toHaveBeenCalledTimes(1);
  expect(result.current.hasNextPage).toBe(true);
  expect(result.current.options[0].badge).toBe('Activo');
  await act(async () => { await Promise.all([result.current.fetchNextPage(),result.current.fetchNextPage()]); });
  await waitFor(() => expect(result.current.items).toHaveLength(33));
  expect(result.current.options.at(-1)?.label).toBe('Supervisor Operativo');
  expect(result.current.hasNextPage).toBe(false);
  expect(certificationProcessApi.fetchScopeOptions).toHaveBeenCalledTimes(2);
  expect(vi.mocked(certificationProcessApi.fetchScopeOptions).mock.calls.map(([request]) => [request.type,request.page])).toEqual([[dimensionType,1],[dimensionType,2]]);
});

function Picker({ exclude = false, hideFirstPage = false }: { exclude?: boolean; hideFirstPage?: boolean }) {
  const [included,setIncluded] = useState<EnterpriseLookupItem[]>([]);
  const [excluded,setExcluded] = useState<EnterpriseLookupItem[]>(hideFirstPage ? rows.slice(0,30) : []);
  return <>
    <EntityScopePicker dimensionType="Position" included={included.map(row => row.id)} excluded={excluded.map(row => row.id)}
      onIncludedChange={() => {}} onExcludedChange={() => {}}
      onIncludedItemsChange={setIncluded} onExcludedItemsChange={setExcluded}
      currentIncludedItems={included} currentExcludedItems={excluded} hideInclusion={exclude} allowExclusions={false} />
    <output data-testid="included">{included.map(row => row.name).join(',')}</output>
    <output data-testid="excluded">{excluded.map(row => row.name).join(',')}</output>
  </>;
}

it.each([false,true])('el combo alcanza y conserva una selección de la segunda página (exclusión=%s)', async exclude => {
  const { Wrapper } = wrapper();
  render(<Wrapper><Picker exclude={exclude} /></Wrapper>);
  fireEvent.click(screen.getByRole('combobox'));
  await screen.findByRole('option',{name:/Posición 30/});
  fireEvent.scroll(screen.getByRole('listbox'));
  const option = await screen.findByRole('button',{name:'Seleccionar Supervisor Operativo'});
  fireEvent.click(option);
  expect(screen.getByTestId(exclude ? 'excluded' : 'included').textContent).toBe('Supervisor Operativo');
  fireEvent.keyDown(screen.getByRole('combobox'),{key:'Escape'});
  fireEvent.click(screen.getByRole('combobox'));
  await screen.findByRole('button',{name:'Deseleccionar Supervisor Operativo'});
  expect(screen.getByTestId(exclude ? 'excluded' : 'included').textContent).toBe('Supervisor Operativo');
}, 15_000);

it.each(['rueda','teclado'])('permite continuar por %s cuando las 30 opciones iniciales ya están excluidas', async action => {
  const { Wrapper } = wrapper();
  render(<Wrapper><Picker hideFirstPage /></Wrapper>);
  fireEvent.click(screen.getByRole('combobox'));
  await waitFor(() => expect(certificationProcessApi.fetchScopeOptions).toHaveBeenCalledTimes(1));
  await screen.findByText('No hay opciones disponibles');
  expect(screen.queryAllByRole('option')).toHaveLength(0);
  if(action==='rueda')fireEvent.wheel(screen.getByRole('listbox'),{deltaY:100});
  else fireEvent.keyDown(screen.getByPlaceholderText('Buscar puestos de trabajo...'),{key:'PageDown'});
  await screen.findByRole('option',{name:/Supervisor Operativo/});
  expect(screen.getAllByRole('option')).toHaveLength(3);
});

it('el explorador conserva el borrador entre páginas y búsquedas hasta Guardar', async () => {
  const { Wrapper } = wrapper();
  render(<Wrapper><Picker /></Wrapper>);
  fireEvent.click(screen.getByRole('button',{name:'Explorar catálogo completo de puestos de trabajo'}));
  fireEvent.click(await screen.findByText('Posición 01'));
  const last=await screen.findByText('Posición 30');
  const viewport=last.closest('[data-index]')?.parentElement?.parentElement;
  if(!viewport)throw new Error('No se encontró el listado del explorador.');
  fireEvent.scroll(viewport);
  fireEvent.click(await screen.findByText('Supervisor Operativo'));
  expect(screen.getByTestId('included').textContent).toBe('');
  fireEvent.change(screen.getByPlaceholderText('Buscar...'),{target:{value:'Responsable'}});
  await waitFor(() => expect(vi.mocked(certificationProcessApi.fetchScopeOptions).mock.calls.at(-1)?.[0].search).toBe('Responsable'),{timeout:2500});
  await screen.findByText('Responsable');
  fireEvent.click(screen.getByRole('button',{name:'Guardar Cambios'}));
  expect(screen.getByTestId('included').textContent).toBe('Posición 01,Supervisor Operativo');
});

it('reabre desde primera página, recupera cambios y conserva las selecciones confirmadas', async () => {
  const { Wrapper } = wrapper();
  const { result,rerender } = renderHook(({isOpen}) => useEntityScopeOptions({dimensionType:'Position',isOpen}),
    {wrapper:Wrapper,initialProps:{isOpen:true}});
  await waitFor(() => expect(result.current.items).toHaveLength(30));
  await act(async () => { await result.current.fetchNextPage(); });
  rerender({isOpen:false});
  const calls = vi.mocked(certificationProcessApi.fetchScopeOptions).mock.calls.length;
  rerender({isOpen:true});
  await waitFor(() => expect(certificationProcessApi.fetchScopeOptions).toHaveBeenCalledTimes(calls+1));
  await waitFor(() => expect(result.current.items).toHaveLength(30));
  expect(vi.mocked(certificationProcessApi.fetchScopeOptions).mock.calls.at(-1)?.[0].page).toBe(1);
});

it('no mezcla páginas tardías de otra dimensión y reinicia la búsqueda remota', async () => {
  let finishPage: ((value: {items:EnterpriseLookupItem[];total:number;page:number;pageSize:number}) => void) | undefined;
  const original = vi.mocked(certificationProcessApi.fetchScopeOptions).getMockImplementation()!;
  vi.mocked(certificationProcessApi.fetchScopeOptions).mockImplementation(request => request.type==='Position' && request.page===2
    ? new Promise(resolve => {finishPage=resolve;}) : original(request));
  const { Wrapper } = wrapper();
  const { result,rerender } = renderHook(({dimensionType}:{dimensionType:DimensionType}) => useEntityScopeOptions({dimensionType,isOpen:true}),
    {wrapper:Wrapper,initialProps:{dimensionType:'Position'}});
  await waitFor(() => expect(result.current.items).toHaveLength(30));
  let pending: Promise<void> | undefined;
  act(() => {pending=result.current.fetchNextPage();});
  await waitFor(() => expect(finishPage).toBeDefined());
  rerender({dimensionType:'LaborRole'});
  await waitFor(() => expect(vi.mocked(certificationProcessApi.fetchScopeOptions).mock.calls.at(-1)?.[0].type).toBe('LaborRole'));
  await act(async () => { finishPage!({items:rows.slice(30),total:33,page:2,pageSize:30}); await pending; });
  await waitFor(() => expect(result.current.items).toHaveLength(30));
  act(() => result.current.setSearch('Supervisor'));
  await waitFor(() => expect(result.current.items).toHaveLength(1));
  expect(result.current.items[0].name).toBe('Supervisor Operativo');
});
