import { afterEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import { accessGovernancePolicyDraftFrom, emptyAccessGovernancePolicyDraft } from '../domain/accessGovernancePolicyModel';
import { deleteAccessGovernancePolicy, setAccessGovernancePolicyStatus, updateAccessGovernancePolicy } from './accessGovernancePoliciesRepository';

afterEach(() => vi.restoreAllMocks());

const original = {
  ...emptyAccessGovernancePolicyDraft,
  id: '11111111-1111-4111-8111-111111111111',
  code: 'ACCESO', name: 'Acceso', rowVersion: 'AAAAAAAAAAE=',
};

it('PATCH manda sólo el atributo cambiado al administrar la política', async () => {
  const raw = vi.spyOn(api, 'raw').mockResolvedValue({ ...original, name: 'Acceso actualizado' });
  await updateAccessGovernancePolicy(original, {
    ...accessGovernancePolicyDraftFrom(original), name: 'Acceso actualizado', operationReason: 'Revisar alcance',
  });
  expect(JSON.parse(String(raw.mock.calls[0][1]?.body))).toEqual({
    rowVersion: original.rowVersion, operationReason: 'Revisar alcance', changes: { name: 'Acceso actualizado' },
  });
});

it('cambio de estado y baja transportan Motivo como metadata independiente', async () => {
  const raw = vi.spyOn(api, 'raw').mockResolvedValue(original);
  await setAccessGovernancePolicyStatus(original, 'Active', true, 'Activar alcance revisado');
  expect(JSON.parse(String(raw.mock.calls[0][1]?.body))).toEqual({
    rowVersion: original.rowVersion,
    operationReason: 'Activar alcance revisado',
    changes: { status: 'Active', confirmGlobalScope: true },
  });
  await deleteAccessGovernancePolicy(original.id, 'Retirar política obsoleta');
  expect(JSON.parse(String(raw.mock.calls[1][1]?.body))).toEqual({ operationReason: 'Retirar política obsoleta' });
});

it('omite propiedades opcionales indefinidas al guardar aprobadores', async () => {
  const current = {
    ...original,
    requiredApprovalCount: 1,
    approvalLevels: [{ userId: 'anterior', groupId: null, label: 'Anterior' }],
  };
  const raw = vi.spyOn(api, 'raw').mockResolvedValue(current);

  await updateAccessGovernancePolicy(current, {
    ...accessGovernancePolicyDraftFrom(current),
    approvalLevels: [{
      userId: 'nuevo', groupId: null, label: 'Nuevo', levelId: undefined,
      sourceId: undefined, sourcesByStructureType: undefined,
    }],
  });

  expect(JSON.parse(String(raw.mock.calls[0][1]?.body))).toEqual({
    rowVersion: original.rowVersion,
    operationReason: null,
    changes: {
      approvalLevels: [{ userId: 'nuevo', groupId: null, label: 'Nuevo' }],
    },
  });
});
