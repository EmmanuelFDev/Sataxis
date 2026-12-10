// @vitest-environment jsdom
import type { PropsWithChildren } from 'react';
import { act, cleanup, renderHook } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { afterEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import type { RunTrackedOperationOptions } from '@/shared/governed-operations/GovernedOperationToastProvider';
import { useAccessGovernancePolicySave } from './useAccessGovernancePolicySave';
import { emptyAccessGovernancePolicyDraft, type AccessGovernancePolicy } from '../domain/accessGovernancePolicyModel';

const { runTrackedOperation } = vi.hoisted(() => ({
  runTrackedOperation: vi.fn(async <T,>(
    promise: Promise<T>,
    _options: RunTrackedOperationOptions<T>,
  ): Promise<T | false> => promise),
}));
vi.mock('@/shared/governed-operations/GovernedOperationToastProvider', async importOriginal => ({
  ...await importOriginal<typeof import('@/shared/governed-operations/GovernedOperationToastProvider')>(),
  useGovernedOperationToast: () => ({ runTrackedOperation }),
}));
afterEach(() => { cleanup(); vi.restoreAllMocks(); runTrackedOperation.mockClear(); });

const task = { id: '22222222-2222-4222-8222-222222222222', snapshot: { status: 'PendingApproval' as const } };
const original: AccessGovernancePolicy = { ...emptyAccessGovernancePolicyDraft,
  id: '11111111-1111-4111-8111-111111111111', code: 'PA', name: 'Original', status: 'Active', rowVersion: 'AAAAAAAAAAE=' };

it.each(['crear', 'editar'] as const)('una propuesta pendiente al %s evita activar otra vez y registra su seguimiento', async operation => {
  const saved = { ...original, creationPending: operation === 'crear', governedTask: task,
    status: operation === 'crear' ? 'Inactive' as const : 'Active' as const };
  const create = vi.spyOn(api, 'create').mockResolvedValue(saved);
  const raw = vi.spyOn(api, 'raw').mockResolvedValue(saved);
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const wrapper = ({ children }: PropsWithChildren) => <QueryClientProvider client={client}>{children}</QueryClientProvider>;
  const { result } = renderHook(() => useAccessGovernancePolicySave(), { wrapper });
  await act(async () => {
    const value = await result.current.savePolicy({ ...emptyAccessGovernancePolicyDraft, code: 'PA', name: 'Revisada',
      status: 'Active', operationReason: 'Revisión humana' }, operation === 'editar' ? original : undefined);
    expect(value.governedTask?.id).toBe(task.id);
  });
  expect(create).toHaveBeenCalledTimes(operation === 'crear' ? 1 : 0);
  expect(raw).toHaveBeenCalledTimes(operation === 'crear' ? 0 : 1);
  expect(runTrackedOperation).toHaveBeenCalledOnce();
  const tracking = runTrackedOperation.mock.calls[0][1];
  expect(tracking).toEqual(expect.objectContaining({
    kind: 'accessGovernancePolicy',
    action: operation === 'crear' ? 'create' : 'update',
  }));
  expect(tracking.resolveResult).toBeTypeOf('function');
  expect(tracking.resolveResult!({ policy: saved, changed: true })).toEqual(expect.objectContaining({ taskId: task.id }));
  if (operation === 'editar') {
    const body = JSON.parse(raw.mock.calls[0][1]!.body as string);
    expect(body.operationReason).toBe('Revisión humana');
    expect(body.changes).toEqual(expect.objectContaining({ name: 'Revisada' }));
    expect(body.changes).not.toHaveProperty('status');
    expect(body.changes).not.toHaveProperty('operationReason');
  }
  client.clear();
});
