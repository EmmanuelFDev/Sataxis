// @vitest-environment jsdom
import type { PropsWithChildren } from 'react';
import { act, cleanup, renderHook, waitFor } from '@testing-library/react';
import { focusManager, onlineManager, QueryClientProvider } from '@tanstack/react-query';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import { createSataxisQueryClient } from '@/shared/query/queryClient';
import { configureBrowserQueryFocus } from '@/shared/query/browserQueryFocus';
import { useActionExecutionPolicy } from './useActionExecutionPolicy';
import { useGeneralOperationReasonMode } from './useGeneralOperationReasonMode';

const hasPermission = vi.hoisted(() => vi.fn<(key: string) => boolean>());
vi.mock('@/features/auth/AuthContext', () => ({ useResourcePermission: hasPermission }));

beforeEach(() => {
  hasPermission.mockImplementation(key => key === 'Position.Read' || key === 'Position.UpdateAttributes');
  configureBrowserQueryFocus();
});

afterEach(() => {
  cleanup(); vi.restoreAllMocks(); focusManager.setFocused(undefined); onlineManager.setOnline(true);
});

const response = (operationReasonMode: 'Optional' | 'Required') => ({
  actionPolicies: [{ entityType: 'Position', operationType: 'UpdateAttributes', mode: 'Immediate',
    requiredApprovalCount: 0, operationReasonMode, operationReasonRequiredByApproval: false }],
});

it('consulta sólo el modo general al habilitar una acción que requiere Motivo', async () => {
  const raw = vi.spyOn(api, 'raw').mockResolvedValue({ mode: 'Required' });
  const client = createSataxisQueryClient();
  const wrapper = ({ children }: PropsWithChildren) => <QueryClientProvider client={client}>{children}</QueryClientProvider>;
  const { result, rerender } = renderHook(({ enabled }) => useGeneralOperationReasonMode(enabled), {
    wrapper, initialProps: { enabled: false },
  });
  expect(result.current.isReady).toBe(false);
  expect(raw).not.toHaveBeenCalled();

  rerender({ enabled: true });
  await waitFor(() => expect(result.current).toEqual({ mode: 'Required', isReady: true }));
  expect(raw).toHaveBeenCalledExactlyOnceWith('/api/resource-operation-policies/reason-mode', { signal: expect.any(AbortSignal) });
  client.clear();
});

it.each([
  ['SoDRule', 'Delete', 'SoDRule.Delete'],
  ['CertificationCampaign', 'Delete', 'CertificationCampaign.Delete'],
  ['SysGroup', 'UpdateSystemAssignments', 'SysUser.UpdateSystemAssignments'],
  ['SysRole', 'UpdateSystemGroups', 'SysGroup.UpdateSystemRoles'],
])('consulta la política de %s/%s sólo con permiso para operar', async (entityType, operationType, permission) => {
  hasPermission.mockImplementation(key => key === `${entityType}.Read`);
  const raw = vi.spyOn(api, 'raw').mockResolvedValue({
    actionPolicies: [{ entityType, operationType, mode: 'Immediate',
      requiredApprovalCount: 0, operationReasonMode: 'Required', operationReasonRequiredByApproval: false }],
  });
  const client = createSataxisQueryClient();
  const wrapper = ({ children }: PropsWithChildren) => <QueryClientProvider client={client}>{children}</QueryClientProvider>;
  const { result, rerender } = renderHook(() => useActionExecutionPolicy({ entityType, operationType }), { wrapper });
  expect(result.current.isReady).toBe(false);
  expect(raw).not.toHaveBeenCalled();

  hasPermission.mockImplementation(key => key === `${entityType}.Read` || key === permission);
  rerender();
  await waitFor(() => expect(result.current.isReady).toBe(true));
  expect(raw).toHaveBeenCalledWith(`/api/resource-operation-policies/${entityType}`, { signal: expect.any(AbortSignal) });
  client.clear();
});

it.each(['foco', 'conexión'] as const)('relee políticas al recuperar %s y bloquea confirmar hasta recibir la respuesta', async event => {
  let finishRefresh!: (value: ReturnType<typeof response>) => void;
  const refresh = new Promise<ReturnType<typeof response>>(resolve => { finishRefresh = resolve; });
  const raw = vi.spyOn(api, 'raw').mockResolvedValueOnce(response('Optional')).mockReturnValueOnce(refresh);
  const client = createSataxisQueryClient();
  client.setDefaultOptions({ queries: { retry: false } });
  const wrapper = ({ children }: PropsWithChildren) => <QueryClientProvider client={client}>{children}</QueryClientProvider>;
  const { result } = renderHook(() => useActionExecutionPolicy({ entityType: 'Position', operationType: 'UpdateAttributes' }), { wrapper });
  await waitFor(() => expect(result.current.isReady).toBe(true));
  expect(result.current.operationReasonMode).toBe('Optional');
  if (event === 'foco') vi.spyOn(Date, 'now').mockReturnValue(Date.now() + 15_001);
  await act(async () => {
    if (event === 'foco') { window.dispatchEvent(new Event('blur')); window.dispatchEvent(new Event('focus')); }
    else { onlineManager.setOnline(false); onlineManager.setOnline(true); }
  });
  await waitFor(() => expect(raw).toHaveBeenCalledTimes(2));
  expect(result.current.isReady).toBe(false);
  await act(async () => { finishRefresh(response('Required')); });
  await waitFor(() => expect(result.current.isReady).toBe(true));
  expect(result.current.operationReasonMode).toBe('Required');
  client.clear();
});

it('un fallo de refresco mantiene la política anterior como dato pero no habilita la confirmación', async () => {
  vi.spyOn(api, 'raw').mockResolvedValueOnce(response('Optional')).mockRejectedValueOnce(new Error('Servidor no disponible'));
  const client = createSataxisQueryClient();
  client.setDefaultOptions({ queries: { retry: false } });
  const wrapper = ({ children }: PropsWithChildren) => <QueryClientProvider client={client}>{children}</QueryClientProvider>;
  const { result } = renderHook(() => useActionExecutionPolicy({ entityType: 'Position', operationType: 'UpdateAttributes' }), { wrapper });
  await waitFor(() => expect(result.current.isReady).toBe(true));
  vi.spyOn(Date, 'now').mockReturnValue(Date.now() + 15_001);
  await act(async () => { window.dispatchEvent(new Event('blur')); window.dispatchEvent(new Event('focus')); });
  await waitFor(() => expect(result.current.error?.message).toBe('Servidor no disponible'));
  expect(result.current.isReady).toBe(false);
  expect(result.current.operationReasonMode).toBe('Optional');
  client.clear();
});

it('no vuelve a descargar la política al alternar el foco dentro del intervalo', async () => {
  const raw = vi.spyOn(api, 'raw').mockResolvedValue(response('Optional'));
  const client = createSataxisQueryClient();
  const wrapper = ({ children }: PropsWithChildren) => <QueryClientProvider client={client}>{children}</QueryClientProvider>;
  const { result } = renderHook(() => useActionExecutionPolicy({ entityType: 'Position', operationType: 'UpdateAttributes' }), { wrapper });
  await waitFor(() => expect(result.current.isReady).toBe(true));
  await act(async () => { window.dispatchEvent(new Event('blur')); window.dispatchEvent(new Event('focus')); });
  expect(raw).toHaveBeenCalledTimes(1);
  client.clear();
});
