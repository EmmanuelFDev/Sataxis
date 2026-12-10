// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import { EntityOperationContext } from '@/shared/governed-operations/EntityOperationContext';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import { GovernedOperationStatusCell, type GovernedOperationHistoryControl } from './GovernedOperationStatusCell';

afterEach(cleanup);
function operation(id: string, label: string): GovernedOperationSummary {
  return { taskId: id, entityType: 'PersonOrganizationalAssignment', entityId: null,
    operationType: 'UpdateAttributes', operationLabel: label, canManageFromContext: true,
    operationalRecovery: null, jobType: 'FormalOrganizationLifecycle', status: 'Completed',
    presentationState: 'Completed', summary: label, entitySequence: 1, predecessorTaskId: null,
    waitingReason: '', requestedAt: '2026-11-29T12:00:00Z', availableAt: '2026-11-29T12:00:00Z',
    startedAt: null, finishedAt: '2026-11-29T12:00:01Z', isPending: false, isTerminal: true, applied: true,
    effectiveState: 'Completed', errorMessage: '',
    workerDispatch: { group: 'ModelChange', mode: 'Automatic', status: 'Completed', blockReason: '', policy: 'Immediate',
      approvalCount: 0, requiredApprovalCount: 0, decidedAt: null, canRetry: false },
    childSummary: { total: 0, active: 0, failed: 0, completed: 0, cancelled: 0, rejected: 0, verificationPending: 0 } };
}

it('conserva representante y total global al cambiar la página del menú histórico', async () => {
  const representative = operation('11111111-1111-4111-8111-111111111111', 'Movimiento relevante');
  const later = operation('22222222-2222-4222-8222-222222222222', 'Movimiento antiguo');
  const open = vi.fn(); const change = vi.fn(); const request = vi.fn();
  const history: GovernedOperationHistoryControl = { representative, total: 133, page: 1, pageSize: 20,
    loading: false, error: false, onOpen: request, onRetry: vi.fn(), onPageChange: change };
  const view = (items: GovernedOperationSummary[], page: number) => <MemoryRouter>
    <EntityOperationContext.Provider value={{ open, menuTaskId: null }}>
      <GovernedOperationStatusCell purpose="history" operations={items} historyPage={{ ...history, page }} />
    </EntityOperationContext.Provider>
  </MemoryRouter>;
  const result = render(view([representative], 1));
  fireEvent.pointerDown(screen.getByRole('button', { name: '+132 tareas' }), { button: 0, ctrlKey: false });
  expect(request).toHaveBeenCalledOnce();
  fireEvent.click(await screen.findByRole('button', { name: 'Ir a la página siguiente' }));
  expect(change).toHaveBeenCalledWith(2, 20);
  result.rerender(view([later], 2));
  // Radix oculta al árbol accesible lo exterior al menú modal abierto.
  expect(result.container.querySelector('button[aria-label="+132 tareas"]')).toBeTruthy();
  expect(result.container.querySelector('a[data-operation-trigger]')?.getAttribute('data-operation-trigger')).toBe(representative.taskId);
  fireEvent.click(screen.getByRole('menuitem'));
  expect(open).toHaveBeenCalledWith(expect.objectContaining({ operation: later }));
});

it('presenta carga y reintento sin confundir una consulta fallida con historial vacío', () => {
  const retry = vi.fn();
  const history: GovernedOperationHistoryControl = { representative: null, total: 0, page: 1, pageSize: 1,
    loading: true, error: false, onOpen: vi.fn(), onRetry: retry, onPageChange: vi.fn() };
  const result = render(<MemoryRouter><GovernedOperationStatusCell purpose="history" historyPage={history} /></MemoryRouter>);
  expect(screen.getByText('Cargando tareas…')).toBeTruthy();
  result.rerender(<MemoryRouter><GovernedOperationStatusCell purpose="history" historyPage={{ ...history, loading: false, error: true }} /></MemoryRouter>);
  fireEvent.click(screen.getByRole('button', { name: 'Reintentar tareas' }));
  expect(retry).toHaveBeenCalledOnce();
});
