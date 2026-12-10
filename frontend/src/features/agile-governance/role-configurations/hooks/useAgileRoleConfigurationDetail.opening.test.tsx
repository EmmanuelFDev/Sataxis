// @vitest-environment jsdom
import { cleanup, renderHook, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { PropsWithChildren } from 'react';
import { afterEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import type { AgileRoleConfigurationRecord } from '../domain/agileRoleConfiguration.types';
import { useAgileRoleConfigurationDetail } from './useAgileRoleConfigurationDetail';
import { agileRoleConfigurationFormFromDetail, agileRoleConfigurationOperations, agileRoleConfigurationPatch } from '../domain/agileRoleConfiguration.mappers';

const item: AgileRoleConfigurationRecord = { id: '11111111-1111-4111-8111-111111111111', rowVersion: 'original',
  agileRoleId: '22222222-2222-4222-8222-222222222222', agileRoleCode: 'ROL', agileRoleName: 'Rol',
  structureType: 'Tribe', structureId: '33333333-3333-4333-8333-333333333333', structureName: 'Tribe',
  validFrom: null, validTo: null, status: 'Activo', technicalRoleIds: [], technicalPermissionIds: [], technicalRoleCount: 0, technicalPermissionCount: 0, assignedPeople: 0, governedOperations: [] };
const clients: QueryClient[] = [];
afterEach(() => { cleanup(); clients.splice(0).forEach(client => client.clear()); vi.restoreAllMocks(); });

it.each([true, false])('resuelve la composición una sola vez con referencia conocida=%s', async known => {
  const read = vi.spyOn(api, 'raw').mockResolvedValue(item);
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  clients.push(client);
  const { result } = renderHook(() => useAgileRoleConfigurationDetail(known ? item : null, item.id), {
    wrapper: ({ children }: PropsWithChildren) => <QueryClientProvider client={client}>{children}</QueryClientProvider>,
  });
  await waitFor(() => expect(result.current.isSuccess).toBe(true));
  expect(result.current.data?.id).toBe(item.id);
  expect(read).toHaveBeenCalledTimes(1);
  expect(read).toHaveBeenCalledWith(`/api/agile/structureroleconfigurations/${item.id}`, {
    signal: expect.any(AbortSignal),
  });
});

it('un perfil de vigencia puede consultar y guardar sin cargar ni reemplazar vinculaciones técnicas', async () => {
  const read = vi.spyOn(api, 'raw').mockResolvedValue({ ...item,
    technicalRoleIds: ['44444444-4444-4444-8444-444444444444'], technicalRoleCount: 1,
    technicalPermissionIds: ['55555555-5555-4555-8555-555555555555'], technicalPermissionCount: 1,
  });
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  clients.push(client);
  const { result } = renderHook(() => useAgileRoleConfigurationDetail(item), {
    wrapper: ({ children }: PropsWithChildren) => <QueryClientProvider client={client}>{children}</QueryClientProvider>,
  });
  await waitFor(() => expect(result.current.isSuccess).toBe(true));
  expect(read).toHaveBeenCalledTimes(1);
  const baseline = result.current.data!;
  expect(baseline.technicalRoles).toEqual([]);
  expect(baseline.technicalPermissions).toEqual([]);
  const values = agileRoleConfigurationFormFromDetail(baseline);
  const edited = { ...values, validity: { ...values.validity, validFrom: '2026-12-10T12:00:00Z' } };
  expect(agileRoleConfigurationOperations(baseline, edited)).toEqual(['UpdateStructureRoleValidity']);
  expect(agileRoleConfigurationPatch(baseline, edited)).toEqual({
    rowVersion: 'original', operationReason: '', changes: { validFrom: '2026-12-10T12:00:00Z' },
  });
});
