// @vitest-environment jsdom
import { act, cleanup, renderHook, waitFor } from '@testing-library/react';
import { QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import type { PropsWithChildren } from 'react';
import { afterEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { createSataxisQueryClient } from '@/shared/query/queryClient';
import { useFunctionalAccessCatalog } from './useFunctionalAccessCatalog';

vi.mock('@/features/access-approval-policy/hooks/useActionExecutionPolicy', () => ({
  useActionExecutionPolicy: () => ({ isReady: true, mode: 'Immediate', requiredApprovalCount: 0,
    operationReasonMode: 'Optional', operationReasonRequiredByApproval: false }),
}));

afterEach(() => { cleanup(); vi.restoreAllMocks(); });

function setup(kind: 'technicalroles' | 'technicalpermissions' = 'technicalroles') {
  const client = createSataxisQueryClient();
  const wrapper = ({ children }: PropsWithChildren) => <MemoryRouter><QueryClientProvider client={client}>{children}</QueryClientProvider></MemoryRouter>;
  const hook = renderHook(() => useFunctionalAccessCatalog(kind, { catalogEnabled: false, isEditing: true }), { wrapper });
  act(() => {
    hook.result.current.createNew();
    hook.result.current.setTechnicalRoleDraft(value => ({ ...value, code: 'QA_CANCELACION', name: 'Borrador conservado' }));
  });
  return { ...hook, client };
}

it.each(['technicalroles', 'technicalpermissions'] as const)(
  'la cancelación del refresco de %s no deja vacío el formulario de edición',
  async (kind) => {
    let finishRead!: (value: unknown) => void;
    let openingSignal: AbortSignal | null | undefined;
    const id = 'definicion';
    const item = {
      id, code: 'COD-1', name: 'Definición vigente', rowVersion: 'version-1',
      status: 'Active', description: 'Descripción existente', criticality: 'Medium',
      technicalPermissions: [], includedRoles: [], roleRelations: [], technicalRoleIds: [],
    };
    vi.spyOn(api, 'raw').mockImplementation(async (url, options) => {
      if (!url.endsWith(`/${id}`)) return [];
      if (openingSignal) return item;
      openingSignal = options?.signal;
      return new Promise(resolve => { finishRead = resolve; });
    });
    const view = setup(kind);
    let opening!: Promise<void>;
    act(() => { opening = view.result.current.open({ id }); });
    await waitFor(() => expect(openingSignal).toBeDefined());
    const key = [...DOMAIN_QUERIES[kind === 'technicalroles' ? 'technicalRoles' : 'technicalPermissions'].keys.item(id), 'definition'];
    await act(async () => {
      await view.client.cancelQueries({ queryKey: key });
      finishRead(item);
      await opening;
    });

    expect(openingSignal?.aborted).toBe(false);
    expect(view.result.current.definitionItem?.name).toBe(item.name);
    expect(view.result.current.loadError).toBe('');
    const draft = kind === 'technicalroles'
      ? view.result.current.technicalRoleDraft
      : view.result.current.technicalPermissionDraft;
    expect(draft).toMatchObject({ code: item.code, name: item.name, description: item.description });
    view.unmount();
    view.client.clear();
  },
);

it('reemplazar el Conector cancela su lectura anterior y conserva los campos del borrador', async () => {
  let previousSignal: AbortSignal | null | undefined;
  vi.spyOn(api, 'raw').mockImplementation(async (url, options) => {
    if (url.includes('/anterior/')) {
      previousSignal = options?.signal;
      return await new Promise((_resolve, reject) => previousSignal?.addEventListener('abort', () => reject(previousSignal?.reason), { once: true }));
    }
    return url.endsWith('/technicalcapabilities') ? { connectorType: 'GenericFile', supportedActions: [] } : [];
  });
  const view = setup();
  let previous: Promise<void> | undefined;
  act(() => { previous = view.result.current.updateConnector([{ id: 'anterior', code: 'ANTERIOR', name: 'Anterior' }]); });
  await waitFor(() => expect(previousSignal).toBeDefined());
  await act(async () => {
    await view.result.current.updateConnector([{ id: 'nuevo', code: 'NUEVO', name: 'Nuevo' }]);
    await previous;
  });
  expect(previousSignal?.aborted).toBe(true);
  expect(view.result.current.technicalRoleDraft.connectorId).toBe('nuevo');
  expect(view.result.current.technicalRoleDraft.name).toBe('Borrador conservado');
  expect(view.result.current.error).toBe('');
  view.unmount(); view.client.clear();
});

it('desmontar la ficha interrumpe la lectura imperativa del Conector', async () => {
  let signal: AbortSignal | null | undefined;
  vi.spyOn(api, 'raw').mockImplementation(async (_url, options) => {
    signal = options?.signal;
    return await new Promise((_resolve, reject) => signal?.addEventListener('abort', () => reject(signal?.reason), { once: true }));
  });
  const view = setup();
  let pending: Promise<void> | undefined;
  act(() => { pending = view.result.current.updateConnector([{ id: 'conector', code: 'CONECTOR', name: 'Conector' }]); });
  await waitFor(() => expect(signal).toBeDefined());
  view.unmount();
  await pending;
  expect(signal?.aborted).toBe(true);
  view.client.clear();
});

it('modificar el borrador cancela su vista previa y no presenta un error de conexión', async () => {
  let signal: AbortSignal | null | undefined;
  vi.spyOn(api, 'raw').mockImplementation(async (_url, options) => {
    expect(options?.query).toBe(true);
    signal = options?.signal;
    return await new Promise((_resolve, reject) => signal?.addEventListener('abort', () => reject(signal?.reason), { once: true }));
  });
  const view = setup();
  let pending: Promise<void> | undefined;
  act(() => { pending = view.result.current.previewRole('Query'); });
  await waitFor(() => expect(signal).toBeDefined());
  await act(async () => {
    view.result.current.setTechnicalRoleDraft(value => ({ ...value, name: 'Borrador modificado' }));
  });
  await act(async () => { await pending; });
  expect(signal?.aborted).toBe(true);
  expect(view.result.current.technicalRoleDraft.name).toBe('Borrador modificado');
  expect(view.result.current.technicalRolePreview).toBeNull();
  expect(view.result.current.error).toBe('');
  view.unmount(); view.client.clear();
});
