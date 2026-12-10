// @vitest-environment jsdom
import { act, cleanup, renderHook, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { afterEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import * as repository from '../api/sodRulesRepository';
import type { SoDRuleTableRow } from '../api/sodRuleContracts';
import { useSoDRulesTableQuery } from './useSoDRulesTableQuery';
import { reconcileGovernedOperationsDelta } from '@/shared/governed-operations/governedOperationsRealtimeReconciler';
import { isGovernedOperationQuery } from '@/shared/governed-operations/governedOperationQuery';

vi.mock('@/services/displayTimeZone', () => ({ useDisplayTimeZone: () => 'America/Argentina/Buenos_Aires' }));
afterEach(() => { cleanup(); vi.restoreAllMocks(); });

it.each(['RowChanged', 'recovery'] as const)('actualiza los atributos del listado conservando el alcance del aviso (%s)', async change => {
  const rule: SoDRuleTableRow = {
    id: '11111111-1111-4111-8111-111111111111', code: 'QA', name: 'Regla QA', description: 'Anterior',
    technicalPlatformId: null, businessApplicationId: null, firstTechnicalRoleId: null, secondTechnicalRoleId: null,
    firstTechnicalPermissionId: null, secondTechnicalPermissionId: null, incompatibilityType: 'TechnicalRolePair',
    definitionSource: 'Manual', suggestedBySecurityMatrixVersionId: null, severity: 'High', requiresAccessException: false,
    validFrom: null, validTo: null, status: 'Inactive', createdAt: '2026-11-10T15:00:00Z', createdBy: null,
    updatedAt: null, updatedBy: null, deletedAt: null, deletedBy: null, isDeleted: false, deletionPending: false,
    deletionTaskId: null, governedOperations: [], rowVersion: 'original', businessApplication: null,
    technicalPlatform: null, firstTechnicalRole: null, firstTechnicalPermission: null, secondTechnicalRole: null,
    secondTechnicalPermission: null,
  };
  const read = vi.spyOn(repository, 'listSoDRules').mockResolvedValue({ items: [rule], total: 1, page: 1, pageSize: 20 });
  const states = vi.spyOn(repository, 'getSoDRuleGovernedStates').mockResolvedValue([]);
  const stateRead = vi.spyOn(api, 'raw').mockResolvedValue([]);
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const wrapper = ({ children }: { children: ReactNode }) => <QueryClientProvider client={client}>{children}</QueryClientProvider>;
  const view = renderHook(() => useSoDRulesTableQuery(), { wrapper });
  await waitFor(() => expect(view.result.current.items[0]?.description).toBe('Anterior'));
  await waitFor(() => expect(view.result.current.isFetching).toBe(false));
  read.mockResolvedValue({ items: [{ ...rule, description: 'Aplicada por Worker', rowVersion: 'posterior' }], total: 1, page: 1, pageSize: 20 });
  await act(async () => {
    if (change === 'recovery') await client.invalidateQueries({ predicate: isGovernedOperationQuery });
    else await reconcileGovernedOperationsDelta(client, { cursor: 1, changes: [
      { entityType: 'SoDRule', entityId: rule.id, operationId: null, changeKind: change },
    ] });
  });
  await waitFor(() => expect(view.result.current.items[0]?.description).toBe('Aplicada por Worker'));
  expect(read).toHaveBeenCalledTimes(2);
  expect(states).toHaveBeenCalledTimes(2);
  // La página completa conserva filtros, orden y total, también ante un cambio de fila.
  expect(read.mock.calls[1][0].ids).toBeUndefined();
  // La lectura de página ya obtiene su estado: no duplicar el lector puntual.
  expect(stateRead).not.toHaveBeenCalled();
  expect(view.result.current.total).toBe(1);
  view.unmount(); client.clear();
});
