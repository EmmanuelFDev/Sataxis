// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider, useQuery } from '@tanstack/react-query';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { DataGrid } from '../DataGrid/DataGrid';
import { DataTable } from './DataTable';
import type { DataTableColDef } from './DataTable.types';

type TableKind = 'table' | 'mui';
type Row = { id: string; name: string; canEdit: boolean };
const original: Row = { id: 'unidad', name: 'Unidad original', canEdit: true };
const key = ['table-refresh'];
let client: QueryClient;

function Harness({ kind, load, onAction, initial = [original] }: {
  kind: TableKind;
  load: () => Promise<Row[]>;
  onAction: (row: Row) => void;
  initial?: Row[];
}) {
  const query = useQuery({ queryKey: key, queryFn: load, initialData: initial, refetchOnMount: false });
  const columns: DataTableColDef<Row>[] = [
    { field: 'name', headerName: 'Nombre', width: 250 },
    { field: 'actions', headerName: 'Acciones', width: 120, renderCell: ({ row }) => (
      <TableButtonDropdown buttons={[
        <button key="view" disabled={!row.canEdit} onClick={() => onAction(row)}>Ver {row.name}</button>,
      ]} />
    ) },
  ];
  return <>
    <output>{query.isFetching ? 'Actualizando consulta' : 'Consulta en reposo'}</output>
    <div style={{ height: 400, width: 900 }}>
      {kind === 'table'
        ? <DataTable rows={query.data} columns={columns} loading={query.isFetching} loadingVariant="spinner" virtualization="off" animated={false} />
        : <DataGrid rows={query.data} columns={columns} loading={query.isFetching} loadingVariant="spinner" disableVirtualization />}
    </div>
  </>;
}

beforeEach(() => {
  client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: Infinity } } });
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
  vi.stubGlobal('matchMedia', (query: string) => ({
    matches: false, media: query, addListener: vi.fn(), removeListener: vi.fn(),
    addEventListener: vi.fn(), removeEventListener: vi.fn(), dispatchEvent: vi.fn(),
  }));
});

afterEach(() => { cleanup(); client.clear(); vi.restoreAllMocks(); vi.unstubAllGlobals(); });

async function openMenu() {
  const trigger = await screen.findByRole('button', { name: 'Acciones' });
  fireEvent.keyDown(trigger, { key: 'Enter' });
  const action = await screen.findByRole('button', { name: 'Ver Unidad original' });
  action.focus();
  return action;
}

it.each<TableKind>(['table', 'mui'])('conserva menú y foco durante el refetch y aplica los valores nuevos (%s)', async kind => {
  let resolve!: (rows: Row[]) => void;
  const response = new Promise<Row[]>(done => { resolve = done; });
  const load = vi.fn(() => response);
  const onAction = vi.fn();
  render(<QueryClientProvider client={client}><Harness kind={kind} load={load} onAction={onAction} /></QueryClientProvider>);
  const action = await openMenu();
  let request!: Promise<void>;
  await act(async () => { request = client.invalidateQueries({ queryKey: key }); });
  await screen.findByText('Actualizando consulta');
  if (kind === 'table') await screen.findByRole('status', { name: 'Cargando datos', hidden: true });
  else await screen.findByRole('progressbar', { hidden: true });
  expect(screen.getByRole('button', { name: 'Ver Unidad original' })).toBe(action);
  expect(document.activeElement).toBe(action);
  const updated = { ...original, name: 'Unidad actualizada' };
  await act(async () => { resolve([updated]); await request; });
  await screen.findByText('Consulta en reposo');
  expect(screen.getByRole('button', { name: 'Ver Unidad actualizada' })).toBe(action);
  fireEvent.click(action);
  expect(onAction).toHaveBeenCalledWith(updated);
});

it.each<TableKind>(['table', 'mui'])('retira el menú cuando la fila deja de estar en el resultado (%s)', async kind => {
  let resolve!: (rows: Row[]) => void;
  const response = new Promise<Row[]>(done => { resolve = done; });
  render(<QueryClientProvider client={client}><Harness kind={kind} load={() => response} onAction={vi.fn()} /></QueryClientProvider>);
  await openMenu();
  let request!: Promise<void>;
  await act(async () => { request = client.invalidateQueries({ queryKey: key }); });
  await screen.findByText('Actualizando consulta');
  await act(async () => { resolve([]); await request; });
  await screen.findByText('Consulta en reposo');
  await waitFor(() => expect(screen.queryByRole('button', { name: 'Ver Unidad original' })).toBeNull());
  expect(screen.queryByRole('button', { name: 'Acciones' })).toBeNull();
});

it.each<TableKind>(['table', 'mui'])('conserva el menú y los datos si falla el refresco (%s)', async kind => {
  let reject!: (reason: Error) => void;
  const response = new Promise<Row[]>((_, fail) => { reject = fail; });
  render(<QueryClientProvider client={client}><Harness kind={kind} load={() => response} onAction={vi.fn()} /></QueryClientProvider>);
  const action = await openMenu();
  let request!: Promise<void>;
  await act(async () => { request = client.invalidateQueries({ queryKey: key }); });
  await screen.findByText('Actualizando consulta');
  await act(async () => { reject(new Error('Fallo transitorio de consulta')); await request; });
  await screen.findByText('Consulta en reposo');
  expect(screen.getByRole('button', { name: 'Ver Unidad original' })).toBe(action);
});

it.each<TableKind>(['table', 'mui'])('aplica la nueva habilitación de la acción sin conservar permisos anteriores (%s)', async kind => {
  let resolve!: (rows: Row[]) => void;
  const response = new Promise<Row[]>(done => { resolve = done; });
  const onAction = vi.fn();
  render(<QueryClientProvider client={client}><Harness kind={kind} load={() => response} onAction={onAction} /></QueryClientProvider>);
  const action = await openMenu();
  let request!: Promise<void>;
  await act(async () => { request = client.invalidateQueries({ queryKey: key }); });
  await screen.findByText('Actualizando consulta');
  await act(async () => { resolve([{ ...original, canEdit: false }]); await request; });
  await screen.findByText('Consulta en reposo');
  expect(screen.getByRole('button', { name: 'Ver Unidad original' })).toBe(action);
  expect(action.hasAttribute('disabled')).toBe(true);
  fireEvent.click(action);
  expect(onAction).not.toHaveBeenCalled();
});

it.each<TableKind>(['table', 'mui'])('mantiene el indicador inicial cuando todavía no hay filas (%s)', async kind => {
  let resolve!: (rows: Row[]) => void;
  const response = new Promise<Row[]>(done => { resolve = done; });
  render(<QueryClientProvider client={client}><Harness kind={kind} load={() => response} onAction={vi.fn()} initial={[]} /></QueryClientProvider>);
  let request!: Promise<void>;
  await act(async () => { request = client.invalidateQueries({ queryKey: key }); });
  await screen.findByText('Actualizando consulta');
  if (kind === 'table') await screen.findByRole('status', { name: 'Cargando datos' });
  else await screen.findByRole('progressbar');
  expect(screen.queryByRole('button', { name: 'Acciones' })).toBeNull();
  await act(async () => { resolve([original]); await request; });
  await screen.findByRole('button', { name: 'Acciones' });
});

it.each<TableKind>(['table', 'mui'])('conserva el encabezado y muestra título y subtítulo cuando no hay filas (%s)', kind => {
  render(<QueryClientProvider client={client}><Harness kind={kind} load={async () => []} onAction={vi.fn()} initial={[]} /></QueryClientProvider>);

  expect(screen.getByText('No hay elementos para mostrar')).toBeTruthy();
  expect(screen.getByText('Todavía no hay elementos disponibles en esta pantalla.')).toBeTruthy();
  expect(screen.getByText('Nombre')).toBeTruthy();
});
