// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import { EntityOperationContext } from '@/shared/governed-operations/EntityOperationContext';
import { governedOperationSummarySchema } from '@/shared/governed-operations/governedOperationSchema';
import type { Account, AccountViewDetail } from '../api/accountContracts';
import { AccountDetailView } from './AccountDetailView';
import { AccountApplicationAccordionItem } from './AccountApplicationAccordionItem';
import type { ReactNode } from 'react';

const task = governedOperationSummarySchema.parse({ taskId: '11111111-1111-4111-8111-111111111111',
  entityType: 'AccountTechnicalConnection', entityId: '22222222-2222-4222-8222-222222222222',
  operationType: 'Reconcile', jobType: 'AccessModelReconciliation', status: 'Paused', presentationState: 'PendingApproval',
  summary: 'Pendiente de aprobación', requestedAt: '2026-11-05T00:00:00Z', availableAt: '2026-11-05T00:00:00Z',
  isPending: true, isTerminal: false, applied: false, effectiveState: 'Pending',
  childSummary: { total: 0, active: 0, failed: 0, completed: 0, cancelled: 0 } });
const second = { ...task, taskId: '33333333-3333-4333-8333-333333333333', summary: 'Segunda tarea relacionada' };
const account: Account = {
  id: '44444444-4444-4444-8444-444444444444', personId: '55555555-5555-4555-8555-555555555555',
  technicalPlatformId: '66666666-6666-4666-8666-666666666666', technicalPlatformName: 'SQL', technicalPlatformCode: 'SQL',
  personName: 'Identidad de prueba', personEmployeeNumber: 'QA', username: 'cuenta-qa', domain: null,
  accountType: 'Personal', status: 'Active', lastLoginAt: null, createdOnPlatformAt: null, expiresAt: null,
  isPrivileged: false, isTechnical: false, isOrphan: false, source: '', notes: '',
  createdAt: '', createdBy: null, updatedAt: null, updatedBy: null, deletedAt: null, deletedBy: null,
  isDeleted: false, deletionPending: false, deletionTaskId: null, ownershipChangePending: false,
  ownershipChangeTaskId: null, governedOperations: [], pendingOperations: [task, second], rowVersion: 'AQ==',
};

afterEach(() => { cleanup(); vi.restoreAllMocks(); vi.unstubAllGlobals(); });

function setup(children: ReactNode) {
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
  vi.spyOn(api, 'raw').mockResolvedValue({ ianaId: 'America/Buenos_Aires', windowsId: 'Argentina Standard Time' });
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  const open = vi.fn();
  render(<MemoryRouter><QueryClientProvider client={client}><EntityOperationContext.Provider value={{ open }}>
    {children}
  </EntityOperationContext.Provider></QueryClientProvider></MemoryRouter>);
  return open;
}

it('anticipa hasta dos tareas relacionadas de la Cuenta y abre la solicitud original sin un tab duplicado', () => {
  const view: AccountViewDetail = { detail: { account, technicalConnections: [] }, hasPerson: true, groups: [], items: [] };
  const open = setup(<AccountDetailView view={view} />);
  expect(screen.getByText('Estado').closest('.grid')?.querySelector('.governedOperationStatusCell')).toBeNull();
  expect(screen.queryByRole('tab', { name: /Tareas pendientes/ })).toBeNull();
  expect(screen.getByText('Pendiente de aprobación')).toBeTruthy();
  expect(screen.getByText('Segunda tarea relacionada')).toBeTruthy();
  fireEvent.click(screen.getAllByText('Ver acciones')[0]);
  expect(open).toHaveBeenCalledWith(expect.objectContaining({ operation: expect.objectContaining({ taskId: task.taskId,
    canManageFromContext: true }) }));
});

it('conserva la restricción contextual de una tarea relacionada en el detalle de Cuenta', () => {
  const view: AccountViewDetail = { detail: { account: { ...account, pendingOperations: [{ ...task, canManageFromContext: false }] },
    technicalConnections: [] }, hasPerson: true, groups: [], items: [] };
  const open = setup(<AccountDetailView view={view} />);
  fireEvent.click(screen.getByText('Ver estado'));
  expect(open).toHaveBeenCalledWith(expect.objectContaining({ operation: expect.objectContaining({ taskId: task.taskId,
    canManageFromContext: false }) }));
});

it('no reduce a la primera tarea las operaciones de una Aplicación dentro de Cuenta', () => {
  setup(<AccountApplicationAccordionItem item={{ accountId: account.id, businessApplicationId: '77777777-7777-4777-8777-777777777777',
    applicationName: 'Aplicación de prueba', connectorId: '88888888-8888-4888-8888-888888888888', connectorName: 'Conector',
    accountDeletionPending: false, status: 'Active', governedOperations: [task, second] }} />);
  expect(screen.getByRole('button', { name: '+1 tarea' })).toBeTruthy();
});

it('permite solicitar la sincronización sin habilitar la desvinculación bloqueada', () => {
  const synchronize = vi.fn();
  setup(<AccountApplicationAccordionItem defaultOpen onSynchronizeRecipient={synchronize} onUnlinkRecipient={vi.fn()}
    item={{ accountId: account.id, businessApplicationId: '77777777-7777-4777-8777-777777777777',
      applicationName: 'Aplicación de prueba', connectorId: '88888888-8888-4888-8888-888888888888', connectorName: 'Conector',
      accountDeletionPending: false, status: 'Active', governedOperations: [task] }} />);
  const syncButton = screen.getByRole('button', { name: 'Sincronizar acceso' });
  expect(syncButton.hasAttribute('disabled')).toBe(false);
  expect(screen.getByRole('button', { name: 'Desvincular' }).hasAttribute('disabled')).toBe(true);
  fireEvent.click(syncButton);
  expect(synchronize).toHaveBeenCalledOnce();
});
