// @vitest-environment jsdom
import { act, cleanup, renderHook, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { afterEach, expect, it, vi } from 'vitest';
import * as repository from '../../api/personAccessRepository';
import type { PersonAccessSummaryResponse } from '../../api/personAccessRepository';
import { usePersonAccess } from './usePersonAccess';
import { reconcileGovernedOperationsDelta } from '@/shared/governed-operations/governedOperationsRealtimeReconciler';
import type { GovernedRealtimeEntityType } from '@/shared/governed-operations/governedResourceState.types';

vi.mock('@/shared/governed-operations/ExecutionQueueRealtimeProvider', () => ({
  useGovernedOperationsRealtimeConnected: () => true,
}));
const personId = '11111111-1111-4111-8111-111111111111';
const otherId = '22222222-2222-4222-8222-222222222222';
const clients: QueryClient[] = [];
afterEach(() => { cleanup(); clients.splice(0).forEach(client => client.clear()); vi.restoreAllMocks(); });

it.each<GovernedRealtimeEntityType>(['Person', 'Position', 'TechnicalRole', 'AccessRemediationTask', 'CertificationCampaignRun'])(
  'actualiza las dos fuentes de acceso ante %s aunque el resumen previo esté vacío', async entityType => {
    let roleCount = 0;
    const summary = vi.spyOn(repository, 'getPersonAccessSummary').mockImplementation(async (): Promise<PersonAccessSummaryResponse> => ({
      roles: [], directPermissions: [], inheritedPermissions: [], latestCertifiedAccess: [],
      totals: { accounts: 1, roles: roleCount, directPermissions: 0, inheritedPermissions: 0, effectivePermissions: 0,
        expected: 0, observed: 0, ok: 0, missing: 0, excess: 0 },
    }));
    const observed = vi.spyOn(repository, 'getPersonCurrentAccountAccess').mockResolvedValue([]);
    const client = new QueryClient({ defaultOptions: { queries: { retry: false } } }); clients.push(client);
    const wrapper = ({ children }: { children: ReactNode }) => <QueryClientProvider client={client}>{children}</QueryClientProvider>;
    const view = renderHook(() => usePersonAccess(personId), { wrapper });
    await waitFor(() => expect(summary).toHaveBeenCalledTimes(1));
    await waitFor(() => expect(observed).toHaveBeenCalledTimes(1));
    await waitFor(() => expect(view.result.current.isFetching).toBe(false));
    roleCount = 2;
    await act(async () => { await reconcileGovernedOperationsDelta(client, { cursor: 1, changes: [{
      entityType, entityId: entityType === 'Person' ? personId : otherId, changeKind: 'OperationalState',
    }] }); });
    await waitFor(() => expect(view.result.current.totals.roles).toBe(2));
    expect(summary).toHaveBeenCalledTimes(2); expect(observed).toHaveBeenCalledTimes(2);
  },
);
