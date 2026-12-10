import { afterEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import type { ActionGovernancePolicy } from '../domain/accessApprovalPolicyTypes';
import { sharedApprovalFlowId } from '@/features/approvals/approvalTypes';
import { getActionGovernancePolicy, updateActionGovernancePolicy } from './accessApprovalPolicyRepository';

afterEach(() => vi.restoreAllMocks());

const original: ActionGovernancePolicy = {
  id: '11111111-1111-4111-8111-111111111111', rowVersion: 'version',
  code: 'PRUEBA', name: 'Antes', entityType: 'CostCenter', operationType: 'Create',
  executionMode: 'Governed', requiredApprovalCount: 1,
  approvalLevels: [{ userId: 'aprobador', groupId: null, label: 'Aprobador' }],
  status: 'Active', operationReasonMode: 'Required', createdAt: '2026-11-09', updatedAt: null,
};

it('recupera los niveles del flujo compartido al cargar una política anterior', async () => {
  vi.spyOn(api, 'post').mockResolvedValue({
    ...original,
    operations: [{ operationType: original.operationType }],
    approvalLevels: undefined,
    flows: [{ id: sharedApprovalFlowId, name: 'Flujo principal', operations: [], levels: original.approvalLevels }],
  });

  const policy = await getActionGovernancePolicy(original.id);

  expect(policy.approvalLevels).toEqual(original.approvalLevels);
  expect(policy.operationTypes).toEqual([original.operationType]);
  expect(policy.flows).toBeUndefined();
  const raw = vi.spyOn(api, 'raw').mockResolvedValue({ ...original, name: 'Después' });
  await updateActionGovernancePolicy(policy, { ...policy, name: 'Después' });
  expect(JSON.parse(String(raw.mock.calls[0][1]?.body))).toEqual({
    rowVersion: 'version', changes: { name: 'Después' },
  });
});

it('conserva los campos opcionales omitidos al editar la política', async () => {
  const raw = vi.spyOn(api, 'raw').mockResolvedValue({ ...original, name: 'Después' });
  await updateActionGovernancePolicy(original, {
    code: original.code, name: 'Después', entityType: original.entityType,
    operationType: original.operationType,
    requiredApprovalCount: original.requiredApprovalCount,
  });
  expect(JSON.parse(String(raw.mock.calls[0][1]?.body))).toEqual({
    rowVersion: 'version', changes: { name: 'Después' },
  });
});

it('permite vaciar explícitamente los niveles sin alterar el estado ni el modo', async () => {
  const raw = vi.spyOn(api, 'raw').mockResolvedValue({ ...original, approvalLevels: [] });
  await updateActionGovernancePolicy(original, {
    code: original.code, name: original.name, entityType: original.entityType,
    operationType: original.operationType,
    requiredApprovalCount: original.requiredApprovalCount, approvalLevels: [],
  });
  expect(JSON.parse(String(raw.mock.calls[0][1]?.body))).toEqual({
    rowVersion: 'version', changes: { approvalLevels: [] },
  });
});

it('ignora el orden de operaciones y envía el nuevo orden de niveles', async () => {
  const raw = vi.spyOn(api, 'raw').mockResolvedValue(original);
  const current = { ...original, operationTypes: ['Create', 'UpdateAttributes'], requiredApprovalCount: 2,
    approvalLevels: [...original.approvalLevels!, { userId: 'otro', groupId: null, label: 'Otro' }] };
  const operationTypes = [...current.operationTypes].reverse();
  await updateActionGovernancePolicy(current, { ...current, operationTypes });
  expect(raw).not.toHaveBeenCalled();
  const approvalLevels = [...current.approvalLevels].reverse();
  await updateActionGovernancePolicy(current, { ...current, operationTypes, approvalLevels });
  expect(JSON.parse(String(raw.mock.calls[0][1]?.body))).toEqual({
    rowVersion: 'version', changes: { approvalLevels },
  });
});

it('omite propiedades opcionales indefinidas al guardar aprobadores', async () => {
  const raw = vi.spyOn(api, 'raw').mockResolvedValue(original);
  const approvalLevels = [{
    userId: 'aprobador-nuevo', groupId: null, label: 'Aprobador nuevo',
    levelId: undefined, sourceId: undefined, sourcesByStructureType: undefined,
  }];

  await updateActionGovernancePolicy(original, { ...original, approvalLevels });

  expect(JSON.parse(String(raw.mock.calls[0][1]?.body))).toEqual({
    rowVersion: 'version',
    changes: {
      approvalLevels: [{ userId: 'aprobador-nuevo', groupId: null, label: 'Aprobador nuevo' }],
    },
  });
});

it('normaliza miembros omitidos de aprobadores antes de construir el PATCH', async () => {
  const raw = vi.spyOn(api, 'raw').mockResolvedValue(original);
  const approvalLevels = [{
    label: 'Aprobadores combinados',
    decisionMode: 'Any' as const,
    approvers: [
      { userId: 'aprobador-nuevo', label: 'Aprobador nuevo' },
      { groupId: 'grupo-nuevo', label: 'Grupo nuevo' },
    ],
  }] as unknown as ActionGovernancePolicy['approvalLevels'];

  await updateActionGovernancePolicy(original, { ...original, approvalLevels });

  expect(JSON.parse(String(raw.mock.calls[0][1]?.body))).toEqual({
    rowVersion: 'version',
    changes: {
      approvalLevels: [{
        userId: null,
        groupId: null,
        label: 'Aprobadores combinados',
        decisionMode: 'Any',
        approvers: [
          { userId: 'aprobador-nuevo', groupId: null, label: 'Aprobador nuevo' },
          { userId: null, groupId: 'grupo-nuevo', label: 'Grupo nuevo' },
        ],
      }],
    },
  });
});
