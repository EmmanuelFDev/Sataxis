// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import { governedOperationSummarySchema } from '@/shared/governed-operations/governedOperationSchema';
import type { OrgTreeNode } from '../../domain/orgTreeTypes';
import { OrgTreeNodeDetail } from './OrgTreeNodeDetail';
const permissions = vi.hoisted(() => ({ visible: null as string[] | null }));
vi.mock('@/features/auth/AuthContext', () => ({
  useResourcePermission: (permission: string) => permissions.visible?.includes(permission) ?? true,
}));

// Sólo se aíslan los catálogos de las pestañas: cabecera, Tabs, navegación y celda son los componentes reales.
vi.mock('./OrgTreePersonsTable', () => ({ OrgTreePersonsTable: () => null }));
vi.mock('./OrgTreeAccountsTable', () => ({ OrgTreeAccountsTable: () => null }));
vi.mock('./OrgTreePositionsTable', () => ({ OrgTreePositionsTable: () => null }));
vi.mock('./OrgTreeLaborRolesTable', () => ({ OrgTreeLaborRolesTable: () => null }));
vi.mock('./OrgTreeTechnicalAccessTable', () => ({
  OrgTreeTechnicalAccessTable: ({ isRole }: { isRole: boolean }) => <div>{isRole ? 'Tabla de roles' : 'Tabla de permisos'}</div>,
}));
vi.mock('./OrgTreeAgileAssignmentsTable', () => ({ OrgTreeAgileAssignmentsTable: () => null }));

afterEach(() => { cleanup(); permissions.visible = null; });
it('la ficha del nodo conserva el ID y las operaciones de la fila, sin sumar los pendientes de sus hijos', () => {
  const id = '11111111-1111-4111-8111-111111111111';
  const task = governedOperationSummarySchema.parse({ taskId: id, entityType: 'Person', operationType: 'Deactivate',
    jobType: 'AgilePersonLifecycle', actionLabel: 'Desactivación y edición', status: 'Paused', presentationState: 'PendingApproval',
    summary: '', isPending: true, isTerminal: false, blocksEntityOperations: false, applied: false, effectiveState: 'Pending',
    requestedAt: '2026-11-04T04:00:00Z', availableAt: '2026-11-04T04:00:00Z',
    childSummary: { total: 0, active: 0, failed: 0, completed: 0, cancelled: 0 } });
  const child: OrgTreeNode = { key: 'child', id, parentKey: 'unit', sourceType: 'organizationUnit', type: 'Unidad',
    typeCode: null, code: 'HIJA', name: 'Unidad hija', label: 'Unidad hija', status: 'Active', governedOperations: [],
    pendingOperations: [task], personCount: 0, childCount: 0, children: [] };
  const node = { ...child, key: 'unit', name: 'Unidad principal', parentKey: null, children: [child] };
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const view = (value: OrgTreeNode) => <MemoryRouter><QueryClientProvider client={client}>
    <OrgTreeNodeDetail node={value} />
  </QueryClientProvider></MemoryRouter>;
  const rendered = render(view(node));
  fireEvent.click(screen.getByRole('button', { name: 'Ver 1 alerta relacionada' }));
  expect(screen.getByRole('link', { name: /Desactivación y edición/ }).getAttribute('data-operation-trigger')).toBe(id);
  rendered.rerender(view({ ...node, pendingOperations: [], governedOperations: [task] }));
  const links = screen.getAllByRole('link', { name: /Desactivación y edición/ });
  expect(links).toHaveLength(1);
  expect(links[0].getAttribute('data-operation-trigger')).toBe(id);
  expect(screen.getByText('Unidad principal')).toBeTruthy();
  expect(screen.getByRole('tab', { name: 'Personas' })).toBeTruthy();
});

it('abre el subtipo técnico autorizado y oculta el otro junto con las asignaciones Agile', () => {
  permissions.visible = ['TechnicalPermission.Read'];
  const node: OrgTreeNode = {
    key: 'unit', id: '11111111-1111-4111-8111-111111111111', parentKey: null,
    sourceType: 'organizationUnit', type: 'Unidad', typeCode: null, code: 'U',
    name: 'Unidad principal', label: 'Unidad principal', status: 'Active', governedOperations: [],
    pendingOperations: [], personCount: 0, childCount: 0, children: [],
  };
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<MemoryRouter><QueryClientProvider client={client}>
    <OrgTreeNodeDetail node={node} />
  </QueryClientProvider></MemoryRouter>);
  expect(screen.getByText('Tabla de permisos')).toBeTruthy();
  expect(screen.queryByText('Tabla de roles')).toBeNull();
  expect(screen.getByText('Permisos técnicos')).toBeTruthy();
  expect(screen.queryByText('Roles técnicos')).toBeNull();
  expect(screen.queryByRole('tab', { name: 'Agile' })).toBeNull();
});
