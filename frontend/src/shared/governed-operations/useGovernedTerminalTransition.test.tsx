// @vitest-environment jsdom
import { cleanup, renderHook } from '@testing-library/react';
import { afterEach, expect, it, vi } from 'vitest';
import { governedOperationSummarySchema } from './governedOperationSchema';
import { useGovernedTerminalTransition } from './useGovernedTerminalTransition';

afterEach(cleanup);
const running = governedOperationSummarySchema.parse({ taskId: '11111111-1111-4111-8111-111111111111',
  entityType: 'Person', operationType: 'Update', jobType: 'ModelChange',
  status: 'Running', presentationState: 'Running', summary: 'Cambio de Identidad',
  requestedAt: '2026-11-18T12:00:00Z', availableAt: '2026-11-18T12:00:00Z',
  isPending: true, isTerminal: false, applied: false, effectiveState: 'Pending',
  childSummary: { total: 0, active: 0, failed: 0, completed: 0, cancelled: 0 } });

it('refresca una sola vez cuando el servidor retira la operación de los pendientes', () => {
  const refresh = vi.fn();
  const view = renderHook(({ operations }) => useGovernedTerminalTransition(operations, refresh),
    { initialProps: { operations: [running] } });
  expect(refresh).not.toHaveBeenCalled();
  view.rerender({ operations: [] });
  expect(refresh).toHaveBeenCalledTimes(1);
  view.rerender({ operations: [] });
  expect(refresh).toHaveBeenCalledTimes(1);
  view.rerender({ operations: [running] });
  view.rerender({ operations: [] });
  expect(refresh).toHaveBeenCalledTimes(2);
});
