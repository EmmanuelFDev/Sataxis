// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { useModalManager } from '@/shared/ui/SplitLayout/useModalManager';
import * as roles from '../api/agileRolesRepository';
import type { AgileRoleDetail } from '../domain/agileRole.types';
import { AgileRoleEdit } from './AgileRoleEdit';

vi.mock('@/shared/hooks/useMediaQuery', () => ({ useMediaQuery: () => false }));
const grants = ['AgileRole.Read', 'AgileRole.UpdateAttributes'];
vi.mock('@/features/auth/AuthContext', async importOriginal => ({
  ...await importOriginal<typeof import('@/features/auth/AuthContext')>(),
  useAuth: () => ({ currentSysUser: null }),
  useGrantedResourcePermissions: () => grants,
  useResourcePermission: (key: string) => grants.includes(key),
}));
vi.mock('@/features/access-approval-policy/hooks/useActionExecutionPolicy', () => ({
  useActionExecutionPolicy: () => ({ mode: 'Immediate', requiredApprovalCount: 0,
    operationReasonMode: 'Required', operationReasonRequiredByApproval: false,
    isReady: true, isLoading: false, error: null }),
}));

afterEach(() => { cleanup(); vi.restoreAllMocks(); vi.unstubAllGlobals(); });

it('espera el Rol Agile actual y conserva el borrador frente a un refresco', async () => {
  const previous: AgileRoleDetail = { id: '11111111-1111-4111-8111-111111111111', rowVersion: 'anterior',
    code: 'ROL', name: 'Nombre anterior', description: '', status: 'Activo', validFrom: null, validTo: null,
    assignmentCount: 0, technicalRoles: [], technicalPermissions: [], governedOperations: [], pendingOperations: [] };
  const current = { ...previous, name: 'Nombre actual', rowVersion: 'actual' };
  let resolve!: (item: AgileRoleDetail) => void;
  vi.spyOn(roles, 'getAgileRole').mockReturnValue(new Promise<AgileRoleDetail>(done => { resolve = done; }));
  vi.stubGlobal('matchMedia', () => ({ matches: false, addEventListener() {}, removeEventListener() {} }));
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  client.setQueryData(DOMAIN_QUERIES.agileRoles.keys.item(previous.id), previous);
  function Harness() {
    const manager = useModalManager<AgileRoleDetail>('edit', previous);
    return <><SplitLayout<AgileRoleDetail> rows={[previous]} columns={[]} getRowId={row => row.id} manager={manager}
      layoutMode="split" createSlot={null} editSlot={() => <AgileRoleEdit id={previous.id}
        isEditing={manager.isEditing} onIsEditingChange={manager.setIsEditing} />} /><SataxisDialogHost /></>;
  }
  render(<MemoryRouter><QueryClientProvider client={client}><Harness /></QueryClientProvider></MemoryRouter>);
  expect(screen.queryByRole('textbox', { name: /^Nombre/ })).toBeNull();
  await act(async () => resolve(current));
  const name = await screen.findByRole('textbox', { name: /^Nombre/ }) as HTMLInputElement;
  expect(name.value).toBe('Nombre actual');
  fireEvent.change(name, { target: { value: 'Borrador' } });
  act(() => client.setQueryData(DOMAIN_QUERIES.agileRoles.keys.item(previous.id), { ...current, name: 'Refresco', rowVersion: 'posterior' }));
  expect(name.value).toBe('Borrador');
  client.clear();
});

it('la navegación externa edita lo mostrado sin una segunda lectura', async () => {
  const previous: AgileRoleDetail = { id: '11111111-1111-4111-8111-111111111111', rowVersion: 'anterior',
    code: 'ROL', name: 'Nombre anterior', description: '', status: 'Activo', validFrom: null, validTo: null,
    assignmentCount: 0, technicalRoles: [], technicalPermissions: [], governedOperations: [], pendingOperations: [] };
  const read = vi.spyOn(roles, 'getAgileRole').mockResolvedValue(previous);
  vi.stubGlobal('matchMedia', () => ({ matches: false, addEventListener() {}, removeEventListener() {} }));
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  function Harness() {
    const manager = useModalManager<AgileRoleDetail>('view', previous);
    return <><button onClick={() => { void manager.openEditById(previous.id); }}>Edición externa</button>
      <SplitLayout<AgileRoleDetail> rows={[previous]} columns={[]} getRowId={row => row.id} manager={manager}
        layoutMode="split" createSlot={null} editSlot={() => <AgileRoleEdit id={previous.id}
          isEditing={manager.isEditing} onIsEditingChange={manager.setIsEditing} />} /><SataxisDialogHost /></>;
  }
  render(<MemoryRouter><QueryClientProvider client={client}><Harness /></QueryClientProvider></MemoryRouter>);
  await screen.findByRole('textbox', { name: /^Nombre/ });
  fireEvent.click(screen.getByRole('button', { name: 'Edición externa' }));
  await screen.findByRole('button', { name: 'Guardar cambios' });
  expect(read).toHaveBeenCalledTimes(1);
  expect((screen.getByRole('textbox', { name: /^Nombre/ }) as HTMLInputElement).value).toBe(previous.name);
  client.clear();
});
