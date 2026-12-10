// @vitest-environment jsdom
import { act, cleanup, render, renderHook, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { PropsWithChildren } from 'react';
import { createMemoryRouter, RouterProvider } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import type { Person } from '../domain/types/personTypes';
import * as peopleRepository from '../api/peopleRepository';
import { usePersonsQuery } from './usePersonsQuery';

const person: Person = {
  id: '11111111-1111-4111-8111-111111111111',
  employeeNumber: '1',
  firstName: 'Ana',
  lastName: 'Acosta',
  visibleName: 'Ana Acosta',
  fullName: 'Ana Acosta',
  email: 'ana@example.test',
  documentNumber: null,
  employmentType: 'Internal',
  employmentStatus: 'Active',
  hireDate: null,
  terminationDate: null,
  companyId: null,
  costCenterId: null,
  notes: '',
  primaryPosition: null,
  createdAt: '2026-01-01T00:00:00Z',
  createdBy: null,
  updatedAt: null,
  updatedBy: null,
  deletedAt: null,
  deletedBy: null,
  isDeleted: false,
  deletionPending: false,
  deletionTaskId: null,
  governedOperations: [],
  pendingOperations: [],
  rowVersion: 'AA==',
};

afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
});

it('reutiliza la página fresca al salir y volver a Personas', async () => {
  const listPeople = vi.spyOn(peopleRepository, 'listPeople').mockResolvedValue({
    items: [person],
    total: 1,
    page: 1,
    pageSize: 10,
  });
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const Wrapper = ({ children }: PropsWithChildren) => (
    <QueryClientProvider client={client}>{children}</QueryClientProvider>
  );

  const first = renderHook(() => usePersonsQuery(), { wrapper: Wrapper });
  await waitFor(() => expect(first.result.current.items).toHaveLength(1));
  expect(first.result.current.reportContext).toEqual({
    search: '',
    employmentStatus: '',
    primaryPositionId: '',
    sortBy: 'visibleName',
    sortDir: 'asc',
  });
  first.unmount();

  const second = renderHook(() => usePersonsQuery(), { wrapper: Wrapper });
  await waitFor(() => expect(second.result.current.items).toHaveLength(1));

  expect(listPeople).toHaveBeenCalledTimes(1);
  second.unmount();
  client.clear();
});

it('mantiene operativos los filtros cuando cambia la entrada de historial del detalle', async () => {
  const listPeople = vi.spyOn(peopleRepository, 'listPeople').mockResolvedValue({
    items: [person],
    total: 1,
    page: 1,
    pageSize: 10,
  });
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  let current: ReturnType<typeof usePersonsQuery> | undefined;
  function Probe() {
    current = usePersonsQuery();
    return null;
  }
  const router = createMemoryRouter([
    { path: '/persons', element: <Probe /> },
  ], { initialEntries: ['/persons'] });

  render(
    <QueryClientProvider client={client}>
      <RouterProvider router={router} />
    </QueryClientProvider>,
  );
  await waitFor(() => expect(current?.items).toHaveLength(1));

  await act(async () => {
    await router.navigate('/persons?personId=11111111-1111-4111-8111-111111111111&mode=view', { replace: true });
  });
  act(() => current?.setSearch('Ana'));

  await waitFor(() => expect(current?.search).toBe('Ana'));
  await waitFor(() => expect(listPeople).toHaveBeenLastCalledWith(
    1,
    10,
    'Ana',
    'all',
    '',
    { field: 'visibleName', direction: 'asc' },
    '',
    undefined,
    expect.any(AbortSignal),
  ));

  act(() => current?.setStatusFilter('Inactive'));
  await waitFor(() => expect(current?.statusFilter).toBe('Inactive'));
  await waitFor(() => expect(listPeople).toHaveBeenLastCalledWith(
    1,
    10,
    'Ana',
    'Inactive',
    '',
    { field: 'visibleName', direction: 'asc' },
    '',
    undefined,
    expect.any(AbortSignal),
  ));

  client.clear();
});
