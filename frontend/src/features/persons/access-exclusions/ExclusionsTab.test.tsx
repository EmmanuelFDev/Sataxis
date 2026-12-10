// @vitest-environment jsdom
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import { ExclusionsTab } from './ExclusionsTab';
import { endpoint, listKey, type ExclusionPage } from './exclusions';

afterEach(() => { cleanup(); vi.restoreAllMocks(); });

it('renueva una lista vacía al volver después del alta gobernada y al invalidar la Persona', async () => {
  const client = new QueryClient({ defaultOptions: { queries: { staleTime: Infinity, retry: false } } });
  const empty: ExclusionPage = { items: [], count: 0, total: 0, incidents: 0, origins: [], kinds: [], states: [], contexts: [], page: 1 };
  const response: ExclusionPage = { ...empty, count: 1, total: 1, items: [{
    id: 'rule', origin: 'Squad', context: 'Pagos / Analista', kind: 'TechnicalPermission', targetId: 'perm',
    name: 'Consultar', code: 'P1', state: 'Programada', author: 'Operador', reason: 'Control',
    createdAt: '2026-12-05T15:00:00Z', withdraws: false, otherSources: [],
  }] };
  const raw = vi.spyOn(api, 'raw').mockResolvedValueOnce(empty).mockResolvedValueOnce(response).mockResolvedValue(empty);
  const view = () => render(<QueryClientProvider client={client}>
    <ExclusionsTab person="persona" enabled editable search="" />
  </QueryClientProvider>);
  const tab = view();
  await screen.findByText('Sin exclusiones.');
  tab.unmount();
  view();
  await screen.findByText('Programada');
  expect(listKey('persona')).toEqual(['persons', 'persona', 'access-exclusions']);
  await client.invalidateQueries({ queryKey: ['persons', 'persona'] });
  await screen.findByText('Sin exclusiones.');
  expect(raw).toHaveBeenCalledTimes(3);
  client.clear();
});

it('conserva el borrador y el motivo si otro operador retira la última regla', async () => {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const query = setup(true, client);
  vi.spyOn(api, 'post').mockResolvedValue({ version: 'v1', grants: 1, revokes: 0, retained: 0, options: [{
    kind: 'LaborRole', id: 'rol', code: 'R', name: 'Operador', selected: true, available: true, sources: ['General'], otherSources: [],
  }] });
  fireEvent.click((await screen.findAllByRole('button', { name: 'Administrar exclusiones' }))[0]);
  fireEvent.click(await screen.findByRole('checkbox'));
  fireEvent.change(await screen.findByLabelText('Motivo de las exclusiones'), { target: { value: 'Restituir permisos' } });
  query.mockResolvedValue({ items: [], count: 0, total: 0, incidents: 0, origins: [], kinds: [], states: [], contexts: [], page: 1 });
  await client.invalidateQueries({ queryKey: listKey('persona') });
  await screen.findByText('Sin exclusiones.');
  expect(screen.getByDisplayValue('Restituir permisos')).toBeTruthy();
  expect((screen.getByRole('checkbox') as HTMLInputElement).checked).toBe(false);
});

function setup(editable = false, client = new QueryClient()) {
  const query = vi.spyOn(api, 'raw').mockImplementation(async path => {
    const params = new URL(path, 'https://localhost').searchParams;
    const second = params.get('page') === '2';
    const agile = params.get('origin') === 'Squad';
    const result: ExclusionPage = {
      count: 9, total: agile ? 1 : 9, page: second ? 2 : 1, incidents: 0,
      kinds: ['TechnicalPermission'], origins: ['Position', 'Squad'], states: ['Aplicada', 'Retiro programado'],
      contexts: ['Norte / Analista', 'Sur / Consultor'],
      items: [{
        id: second ? 'second' : 'rule', origin: agile ? 'Squad' : 'Position', context: second ? 'Sur / Consultor' : 'Norte / Analista',
        kind: 'TechnicalPermission', targetId: 'target', name: second ? 'Autorizar' : 'Consultar', code: 'A',
        state: 'Aplicada', author: 'Operador', reason: 'Separación de funciones', createdAt: '2026-12-05T10:00:00Z',
        withdraws: agile, otherSources: ['Rol Adicional'],
      }],
    };
    if (!second && !agile) for (let i = 1; i < 8; i++) {
      result.items.push({ ...result.items[0], id: 'rule-' + i, name: 'Regla ' + i, otherSources: [] });
    }
    return result;
  });
  render(<QueryClientProvider client={client}>
    <ExclusionsTab person="persona" enabled editable={editable} search="crédito" />
  </QueryClientProvider>);
  return query;
}

it('pagina por Identidad, filtra todos los orígenes y separa la consulta del permiso de edición', async () => {
  const query = setup();
  await screen.findByText('Consultar · A');
  expect(screen.queryByText('Administrar exclusiones')).toBeNull();
  expect(screen.getByText(/Se conserva por Rol Adicional/)).toBeTruthy();
  expect(query).toHaveBeenCalledTimes(1);
  fireEvent.scroll(screen.getByRole('region', { name: 'Lista de exclusiones' }));
  await screen.findByText('Autorizar · A');
  fireEvent.change(screen.getByRole('combobox', { name: 'Origen' }), { target: { value: 'Squad' } });
  await screen.findByText('Retiro programado', { selector: ':not(option)' });
  expect(screen.queryByText('Autorizar · A')).toBeNull();
  expect(screen.getByText('1 de 9')).toBeTruthy();
  const last = query.mock.calls.at(-1)![0];
  expect(last.startsWith(endpoint + '?')).toBe(true);
  const params = new URL(last, 'https://localhost').searchParams;
  expect([params.get('personId'), params.get('origin'), params.get('search'), params.get('page')])
    .toEqual(['persona', 'Squad', 'crédito', '1']);
});
