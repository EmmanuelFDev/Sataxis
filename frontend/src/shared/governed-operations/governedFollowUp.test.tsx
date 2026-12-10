// @vitest-environment jsdom
import { cleanup, render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, expect, it } from 'vitest';
import { governedOperationSummarySchema } from './governedOperationSchema';
import { GOVERNED_REALTIME_ENTITY_TYPES } from './governedResourceState.types';
import { visibleEntityOperations } from './governedEntityState';
import { GovernedOperationStatusCell } from '@/shared/ui/GovernedOperationStatusPill/GovernedOperationStatusCell';
import { GovernedOperationStatusPill, governedOperationStatusLabel } from '@/shared/ui/GovernedOperationStatusPill/GovernedOperationStatusPill';
import { OperationalAlerts } from '@/shared/ui/OperationalAlerts/OperationalAlerts';

const operation = governedOperationSummarySchema.parse({
  taskId: '11111111-1111-4111-8111-111111111111', entityType: 'Person', operationType: 'Deactivate',
  jobType: 'AccessModelReconciliation', status: 'Failed', presentationState: 'RequiresAttention', summary: 'Fallo original',
  requestedAt: '2026-11-25T19:00:00Z', availableAt: '2026-11-25T19:00:00Z',
  isPending: false, isTerminal: true, applied: false, effectiveState: 'Failed',
  childSummary: { total: 2, active: 0, failed: 2, completed: 0, cancelled: 0 },
  administrativeClosure: { version: 1, executionQueueItemId: '11111111-1111-4111-8111-111111111111',
    closedBySysUserId: '22222222-2222-4222-8222-222222222222', closedAt: '2026-11-25T20:00:00Z',
    reason: 'Seguimiento revisado', scopeVersion: 'version-del-alcance', failedJobs: 2 },
});
afterEach(cleanup);

it.each(['Sincronizar accesos', 'Sincronizar modelo de acceso'])('identifica %s al mostrar fallos de un seguimiento recuperado', name => {
  const recovered = { ...operation, operationLabel: name, actionLabel: null, administrativeClosure: null,
    operationalRecovery: { version: 1, executionQueueItemId: operation.taskId,
      recoveredBySysUserId: '22222222-2222-4222-8222-222222222222', recoveredAt: '2026-11-25T19:30:00Z',
      reason: 'Operabilidad revisada', previousStatus: 'Completed', incidentsRemainOpen: true } };
  expect(governedOperationStatusLabel(recovered)).toBe(`${name} · Fallos pendientes`);
});

it.each(GOVERNED_REALTIME_ENTITY_TYPES)('retira del contador, celda y ficha un seguimiento cerrado de %s', entityType => {
  const closed = { ...operation, entityType };
  expect(visibleEntityOperations({ pendingOperations: [closed] })).toEqual([]);
  expect(visibleEntityOperations({ governedOperations: [closed] })).toEqual([]);
  render(<MemoryRouter>
    <GovernedOperationStatusCell operations={[closed]} />
    <GovernedOperationStatusPill operation={closed} />
    <OperationalAlerts governedOperations={[closed]} />
  </MemoryRouter>);
  expect(screen.queryAllByRole('link')).toHaveLength(0);
});

it('conserva el fallo cerrado en una superficie explícita de historial', () => {
  render(<MemoryRouter><GovernedOperationStatusCell operations={[operation]} purpose="history" /></MemoryRouter>);
  expect(screen.getByRole('link')).toBeTruthy();
});

it('vuelve a mostrar el seguimiento cuando el servidor invalida el cierre por un intento nuevo', () => {
  const reopened = { ...operation, administrativeClosure: null };
  expect(visibleEntityOperations({ pendingOperations: [reopened] })).toEqual([reopened]);
  render(<MemoryRouter><GovernedOperationStatusCell operations={[reopened]} /></MemoryRouter>);
  expect(screen.getByRole('link')).toBeTruthy();
});
