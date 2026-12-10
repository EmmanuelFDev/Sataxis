// @vitest-environment jsdom
import { cleanup, render, screen } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, expect, it } from 'vitest';
import { OrganizationUnitOperationalAlerts } from '@/features/organization-units/components/OrganizationUnitOperationalAlerts';
import { PositionMetrics } from '@/features/positions/components/PositionMetrics';
import type { OrganizationUnit } from '@/features/organization-units/api/organizationUnitContracts';
import { governedOperationSummarySchema, hasActiveGovernedOperationWork, type GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import { governedOperationFallbackInterval } from '@/shared/governed-operations/governedOperationFallback';

type Kind = 'unit' | 'position';
const historical: Pick<OrganizationUnit, 'reconciliationTaskId'> = {
  reconciliationTaskId: '11111111-1111-4111-8111-111111111111',
};
const client = new QueryClient();

function operation(state: 'pending' | 'children' | 'failed' | 'completed'): GovernedOperationSummary {
  return governedOperationSummarySchema.parse({
    taskId: historical.reconciliationTaskId, entityType: 'OrganizationUnit', entityId: historical.reconciliationTaskId,
    operationType: 'Reconcile', jobType: 'AccessModelReconciliation',
    status: state === 'pending' ? 'Queued' : 'Completed',
    presentationState: state === 'pending' ? 'Queued' : state === 'children' ? 'AppliedWithChildren' : state === 'failed' ? 'RequiresAttention' : 'Applied',
    summary: 'Cambio del modelo de acceso', errorMessage: state === 'failed' ? 'Falló un trabajo derivado' : '',
    isPending: state === 'pending', isTerminal: state !== 'pending', applied: state !== 'pending', effectiveState: 'Applied',
    requestedAt: '2026-10-31T08:00:00Z', availableAt: '2026-10-31T08:00:00Z',
    childSummary: { total: 1, active: state === 'children' ? 1 : 0, failed: state === 'failed' ? 1 : 0,
      completed: state === 'completed' ? 1 : 0, cancelled: 0 },
  });
}

function view(kind: Kind, operations: GovernedOperationSummary[], deletionPending = false) {
  return <MemoryRouter><QueryClientProvider client={client}>
    {kind === 'unit'
      ? <OrganizationUnitOperationalAlerts {...historical} governedOperations={operations} deletionPending={deletionPending} />
      : <PositionMetrics {...historical} governedOperations={operations} deletionPending={deletionPending} />}
  </QueryClientProvider></MemoryRouter>;
}

afterEach(() => { cleanup(); client.clear(); });

it.each<Kind>(['unit', 'position'])('permite operar después de recuperar y conserva la incidencia (%s)', kind => {
  const recovered = governedOperationSummarySchema.parse({ ...operation('failed'),
    blocksEntityOperations: false,
    summary: 'Operabilidad recuperada. Las incidencias siguen abiertas.',
    childSummary: { ...operation('failed').childSummary, active: 1 },
    operationalRecovery: { version: 1, executionQueueItemId: historical.reconciliationTaskId,
      recoveredBySysUserId: historical.reconciliationTaskId, recoveredAt: '2026-10-31T15:00:00Z',
      reason: 'Continuar con incidencia abierta', previousStatus: 'Completed', incidentsRemainOpen: true },
  });
  expect(hasActiveGovernedOperationWork(recovered)).toBe(false);
  expect(governedOperationFallbackInterval([recovered])).toBe(15_000);
  expect(governedOperationFallbackInterval([{ ...recovered, childSummary: { ...recovered.childSummary, active: 0 } }])).toBe(false);
  render(view(kind, [recovered]));
  expect(screen.getByText('Actividad operativa')).toBeTruthy();
  expect(screen.getByText('Operabilidad recuperada. Las incidencias siguen abiertas.')).toBeTruthy();
  expect(screen.getByText('1 trabajo derivado con error')).toBeTruthy();
});

it.each<Kind>(['unit', 'position'])('no convierte un enlace histórico en una alerta pendiente (%s)', kind => {
  render(view(kind, []));
  expect(screen.queryByText('Actividad operativa')).toBeNull();
  expect(screen.queryByText('Reconciliación de accesos en curso')).toBeNull();
});

it.each<Kind>(['unit', 'position'])('retira la alerta al finalizar sin perder el enlace histórico del DTO (%s)', kind => {
  const rendered = render(view(kind, [operation('pending')]));
  expect(screen.getByText('Actividad operativa')).toBeTruthy();
  // El backend retira de la proyección operativa las tareas completadas sin pendientes.
  rendered.rerender(view(kind, []));
  expect(screen.queryByText('Actividad operativa')).toBeNull();
  expect(historical.reconciliationTaskId).toBe('11111111-1111-4111-8111-111111111111');
});

it.each<Kind>(['unit', 'position'])('mantiene avisos de descendientes activos y de resultado con errores (%s)', kind => {
  const rendered = render(view(kind, [operation('children')]));
  expect(screen.getByText('Actividad operativa')).toBeTruthy();
  rendered.rerender(view(kind, [operation('failed')]));
  expect(screen.getByText('Actividad operativa')).toBeTruthy();
  expect(screen.getByText('Falló un trabajo derivado')).toBeTruthy();
});

it.each<Kind>(['unit', 'position'])('muestra el pendiente no bloqueante con el ID de la tarea original (%s)', kind => {
  const related = { ...operation('pending'), blocksEntityOperations: false };
  const rendered = render(view(kind, [related]));
  const link = screen.getByRole('link', { name: /Ir a tarea gobernada/ });
  expect(link.getAttribute('data-operation-trigger')).toBe(related.taskId);
  expect(hasActiveGovernedOperationWork(related)).toBe(false);
  rendered.rerender(view(kind, []));
  expect(screen.queryByRole('link', { name: /Ir a tarea gobernada/ })).toBeNull();
});

it.each<Kind>(['unit', 'position'])('mantiene la alerta de eliminación pendiente aunque finalice la reconciliación (%s)', kind => {
  render(view(kind, [operation('completed')], true));
  expect(screen.getByText('Actividad operativa')).toBeTruthy();
  expect(screen.getByText('Eliminación pendiente')).toBeTruthy();
});
