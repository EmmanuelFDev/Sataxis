// @vitest-environment jsdom
import type { PropsWithChildren } from 'react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, renderHook, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import { useTechnicalAccessScopeSelectCatalog } from './useTechnicalAccessScopeSelectCatalog';

const scopeMocks = vi.hoisted(() => ({ canRead: true, search: vi.fn() }));
vi.mock('@/features/auth/AuthContext', () => ({ useResourcePermission: () => scopeMocks.canRead }));
vi.mock('../technicalAccessRepository', () => ({ searchTechnicalAccessScopes: scopeMocks.search }));
beforeEach(() => {
  scopeMocks.canRead = true;
  scopeMocks.search.mockReset().mockResolvedValue({ items: [], total: 0, page: 1, pageSize: 20 });
});
afterEach(() => { cleanup(); vi.restoreAllMocks(); });
const selectedId = '11111111-1111-4111-8111-111111111111';

function mount(kind: 'applications' | 'connectors') {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  const wrapper = ({ children }: PropsWithChildren) => <QueryClientProvider client={client}>{children}</QueryClientProvider>;
  return { client, ...renderHook(() => useTechnicalAccessScopeSelectCatalog(kind, selectedId), { wrapper }) };
}

it.each(['applications', 'connectors'] as const)('recupera por id el %s seleccionado aunque no esté en la página', async kind => {
  vi.spyOn(api, 'get').mockResolvedValue({ id: selectedId, code: 'SELECCIONADO', name: 'Elemento seleccionado', secondary: null, description: null });
  const { result, client } = mount(kind);
  await waitFor(() => expect(result.current.options).toContainEqual({ value: selectedId, label: 'Elemento seleccionado', description: 'SELECCIONADO' }));
  expect(result.current.error).toBeNull();
  client.clear();
});

it('omite la búsqueda y la consulta por id cuando falta el permiso del catálogo', () => {
  scopeMocks.canRead = false;
  const get = vi.spyOn(api, 'get');
  const { result } = mount('applications');
  expect(result.current.options).toEqual([]);
  expect(result.current.error).toBeNull();
  expect(scopeMocks.search).not.toHaveBeenCalled();
  expect(get).not.toHaveBeenCalled();
});

it.each([
  { id: '22222222-2222-4222-8222-222222222222', code: 'AJENO', name: 'Otro elemento' },
  { publicId: selectedId, code: 'LEGACY', name: 'Respuesta sin id canónico' },
])('no inventa el id seleccionado cuando la respuesta tiene otro contrato (%j)', async response => {
  vi.spyOn(api, 'get').mockResolvedValue(response);
  const { result, client } = mount('applications');
  await waitFor(() => expect(result.current.error).toBeInstanceOf(Error));
  expect(result.current.options).toEqual([]);
  client.clear();
});
