// @vitest-environment jsdom

import { render, screen } from '@testing-library/react';
import { createMemoryRouter, RouterProvider } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { describe, expect, it, vi } from 'vitest';
import { SidebarProvider } from '@/components/ui/sidebar';
import { BreadcrumbActionsProvider, Breadcrumbs } from '@/shared/ui/Breadcrumbs/Breadcrumbs';
import { UnsavedChangesNavigationProvider } from '@/shared/hooks/UnsavedChangesNavigationProvider';
import { AgileOverviewPage } from './AgileOverviewPage';

vi.mock('../hooks/useAgileOverview', () => ({
  useAgileOverview: () => ({
    data: {
      nodes: [
        {
          key: 'Tribe:1',
          id: '1',
          kind: 'Tribe',
          code: 'TRB-1',
          name: 'Pagos',
          parentKey: '',
          ownerName: 'Ana',
          status: 'Activo',
          members: 5,
          structureRoleConfigurationCount: 2,
          pendingChanges: 0,
          governedOperations: [],
          pendingOperations: [],
        },
      ],
      page: 1,
      pageSize: 10,
      total: 1,
      activeStructures: 1,
      assignedPeople: 5,
      structureRoleConfigurationCount: 2,
      pendingChanges: 0,
      unexpectedPermissions: 0,
      sodConflicts: 0,
    },
    isLoading: false,
    isFetching: false,
    loading: false,
    search: '',
    setSearch: vi.fn(),
    statusFilter: 'all',
    setStatusFilter: vi.fn(),
    kindFilter: '',
    setKindFilter: vi.fn(),
    sort: { field: 'kind', direction: 'asc' },
    changeSort: vi.fn(),
    tree: [
      {
        key: 'Tribe:1',
        id: '1',
        kind: 'Tribe',
        code: 'TRB-1',
        name: 'Pagos',
        parentKey: '',
        ownerName: 'Ana',
        status: 'Activo',
        members: 5,
        structureRoleConfigurationCount: 2,
        pendingChanges: 0,
        governedOperations: [],
        pendingOperations: [],
      },
    ],
    page: 1,
    pageSize: 10,
    total: 1,
    setPage: vi.fn(),
    refetch: vi.fn(),
    reportContext: { search: '', status: '', kind: '', sortBy: 'kind', sortDir: 'asc' },
  }),
}));

describe('AgileOverviewPage export action', () => {
  it('proyecta el botón Exportar en la barra de breadcrumbs', () => {
    Object.defineProperty(window, 'matchMedia', {
      writable: true,
      value: vi.fn().mockImplementation((query: string) => ({
        matches: false,
        media: query,
        onchange: null,
        addListener: vi.fn(),
        removeListener: vi.fn(),
        addEventListener: vi.fn(),
        removeEventListener: vi.fn(),
        dispatchEvent: vi.fn(),
      })),
    });
    const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    const router = createMemoryRouter([{
      path: '/agile-governance',
      element: (
        <QueryClientProvider client={client}>
          <UnsavedChangesNavigationProvider>
            <SidebarProvider>
              <BreadcrumbActionsProvider>
                <Breadcrumbs items={[{ label: 'Organización Agile' }, { label: 'Vista Agile' }]} />
                <AgileOverviewPage />
              </BreadcrumbActionsProvider>
            </SidebarProvider>
          </UnsavedChangesNavigationProvider>
        </QueryClientProvider>
      ),
    }], { initialEntries: ['/agile-governance'] });
    render(<RouterProvider router={router} />);

    const exportButton = screen.getByRole('button', { name: 'Exportar reporte' });
    expect(exportButton).toBeTruthy();
    expect(exportButton.closest('span.hidden')).toBeNull();
  });
});
