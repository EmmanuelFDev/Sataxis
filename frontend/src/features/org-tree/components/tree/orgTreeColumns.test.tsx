// @vitest-environment jsdom
import { cleanup, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import userEvent from '@testing-library/user-event';
import { afterEach, expect, it, vi } from 'vitest';
import { OrgTreeRowActionsCell, getOrgTreeColumns, getOrgTreeExpandedColumns } from './orgTreeColumns';
import { DataGrid } from '@/shared/ui/DataGrid/DataGrid';
import { governedOperationSummarySchema } from '@/shared/governed-operations/governedOperationSchema';
import type { OrgTreeNode } from '../../domain/orgTreeTypes';

const node: OrgTreeNode = { key: 'unit:11', id: '11111111-1111-4111-8111-111111111111', parentKey: null, sourceType: 'organizationUnit',
  type: 'Sucursal', typeCode: null, code: 'SUCURSAL1', name: 'Sucursal 1', label: 'Sucursal 1',
  status: 'Active', governedOperations: [], personCount: 15, childCount: 0, children: [] };
afterEach(() => { cleanup(); vi.unstubAllGlobals(); });

it.each(['click', 'keyboard'])('abre la ficha y cierra el menú mediante %s, sin activar la fila', async method => {
  const user = userEvent.setup(); const onOpen = vi.fn(); const onRow = vi.fn();
  render(<div onClick={onRow}><OrgTreeRowActionsCell node={node} onOpen={onOpen} /></div>);
  await user.click(screen.getByTitle('Acciones'));
  const action = await screen.findByRole('menuitem', { name: 'Abrir ficha' });
  if (method === 'click') await user.click(action);
  else { action.focus(); await user.keyboard('{Enter}'); }
  expect(onOpen).toHaveBeenCalledExactlyOnceWith(node);
  await waitFor(() => expect(screen.queryByRole('menuitem', { name: 'Abrir ficha' })).toBeNull());
  expect(onRow).not.toHaveBeenCalled();
});

it.each(['compacto', 'ampliado'])('el árbol %s mantiene el pendiente en su fila y no lo agrega al padre', async mode => {
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
  vi.stubGlobal('matchMedia', vi.fn((query: string) => ({ matches: false, media: query, onchange: null,
    addEventListener() {}, removeEventListener() {}, addListener() {}, removeListener() {}, dispatchEvent: () => false })));
  const task = governedOperationSummarySchema.parse({ taskId: node.id, entityType: 'Person', operationType: 'Deactivate',
    jobType: 'AgilePersonLifecycle', actionLabel: 'Desactivación y edición', status: 'Paused', presentationState: 'PendingApproval',
    summary: '', isPending: true, isTerminal: false, blocksEntityOperations: false, applied: false, effectiveState: 'Pending',
    requestedAt: '2026-11-04T04:00:00Z', availableAt: '2026-11-04T04:00:00Z',
    childSummary: { total: 0, active: 0, failed: 0, completed: 0, cancelled: 0 } });
  const child: OrgTreeNode = { ...node, key: 'unit:12', parentKey: node.key, name: 'Sucursal hija', label: 'Sucursal hija', pendingOperations: [task] };
  const parent = { ...node, pendingOperations: [], children: [child] };
  const columns = mode === 'compacto' ? getOrgTreeColumns() : getOrgTreeExpandedColumns();
  const view = (rows: OrgTreeNode[]) => <MemoryRouter><DataGrid rows={rows} columns={columns} getRowId={row => row.key} autoHeight hideFooter /></MemoryRouter>;
  const rendered = render(view([parent, child]));
  const parentRow = await screen.findByRole('row', { name: /Sucursal 1/ });
  expect(within(parentRow).queryByRole('link')).toBeNull();
  const childRow = screen.getByRole('row', { name: /Sucursal hija/ });
  expect(within(childRow).getByRole('link', { name: /Desactivación y edición/ }).getAttribute('data-operation-trigger')).toBe(task.taskId);
  rendered.rerender(view([parent, { ...child, pendingOperations: [] }]));
  expect(screen.queryByRole('link', { name: /Desactivación y edición/ })).toBeNull();
});
