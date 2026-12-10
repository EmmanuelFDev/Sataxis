// @vitest-environment jsdom
import { act, renderHook } from '@testing-library/react';
import { beforeEach, expect, it, vi } from 'vitest';
import type { SysGroup } from '../sysGroupTypes';
import { useSysGroupDelete } from './useSysGroupDelete';

const mocks = vi.hoisted(() => ({
  confirm: vi.fn(),
  deleteGroup: vi.fn(),
  invalidate: vi.fn(),
  runTrackedOperation: vi.fn(),
}));

vi.mock('@/shared/governed-operations/confirmOperationReason', () => ({ confirmOperationReason: mocks.confirm }));
vi.mock('../api/sysGroupsRepository', () => ({ deleteSysGroup: mocks.deleteGroup }));
vi.mock('@/features/access-approval-policy/hooks/useActionExecutionPolicy', () => ({
  useActionExecutionPolicy: () => ({ isReady: true, operationReasonMode: 'Required', operationReasonRequiredByApproval: false }),
}));
vi.mock('@tanstack/react-query', () => ({ useQueryClient: () => ({ invalidateQueries: mocks.invalidate }) }));
vi.mock('@/shared/governed-operations/GovernedOperationToastProvider', async importOriginal => ({
  ...await importOriginal<typeof import('@/shared/governed-operations/GovernedOperationToastProvider')>(),
  useGovernedOperationToast: () => ({ runTrackedOperation: mocks.runTrackedOperation }),
}));

const group: SysGroup = {
  id: 'grupo-1', rowVersion: 'AA==', code: 'GRUPO_PRUEBA', name: 'Grupo de prueba', description: '',
  groupSource: 'Internal', externalAccountName: '', isActive: true, isSystemGroup: false,
  sysRoleIds: [], sysUserIds: [], sysRoleCollectionVersion: 'AA==', sysUserCollectionVersion: 'AA==',
  assignedRoles: [], assignedUsers: [], deletionPending: false, deletionTaskId: null,
};

beforeEach(() => {
  vi.clearAllMocks();
  mocks.invalidate.mockResolvedValue(undefined);
  mocks.deleteGroup.mockResolvedValue({ deleted: true });
  mocks.runTrackedOperation.mockImplementation((request: Promise<unknown>) => request);
});

it('pide el Motivo en la confirmación y lo envía en la baja', async () => {
  mocks.confirm.mockResolvedValue('Retiro por cambio de administración');
  const { result } = renderHook(() => useSysGroupDelete('Governed'));

  await act(async () => { expect(await result.current.handleDelete(group)).toBe(true); });

  expect(mocks.confirm).toHaveBeenCalledOnce();
  expect(mocks.deleteGroup).toHaveBeenCalledWith(group.id, 'Retiro por cambio de administración');
  expect(mocks.runTrackedOperation).toHaveBeenCalledWith(expect.any(Promise), expect.objectContaining({
    kind: 'sysGroup', action: 'delete', entityId: group.id,
  }));
});

it('conserva el grupo cuando se cancela el diálogo', async () => {
  mocks.confirm.mockResolvedValue(null);
  const { result } = renderHook(() => useSysGroupDelete('Governed'));

  await act(async () => { expect(await result.current.handleDelete(group)).toBe(false); });

  expect(mocks.deleteGroup).not.toHaveBeenCalled();
});
