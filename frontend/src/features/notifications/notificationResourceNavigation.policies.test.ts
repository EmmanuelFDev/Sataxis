import { expect, it } from 'vitest';
import { notificationResourceKindLabel, notificationResourceNavigation } from './notificationResourceNavigation';
import { readCertificationCampaignsRouteState } from '@/features/certification-process/domain/certificationCampaignsNavigation';

it('abre el ítem exacto dentro de su ejecución y conserva la selección al leer la ruta', () => {
  const link = { kind: 'certificationItem', id: 'item-7', label: 'Ítem 7', parentId: 'run-1' } as const;
  const navigation = notificationResourceNavigation(link);
  expect(navigation).toEqual({ to: '/certification-campaigns', state: { runId: 'run-1', runTab: 'item', certificationItemId: 'item-7' } });
  expect(readCertificationCampaignsRouteState(navigation?.state)).toEqual({ filterCampaignId: undefined,
    filterRunId: undefined, campaignName: undefined, runId: 'run-1', runTab: 'item', certificationItemId: 'item-7' });
  expect(notificationResourceNavigation({ ...link, parentId: null })).toBeNull();
  expect(readCertificationCampaignsRouteState({ runId: 'run-2', runTab: 'summary', certificationItemId: 'item-7' })?.certificationItemId).toBeUndefined();
  expect(readCertificationCampaignsRouteState({ runId: 'run-2', runTab: 'item' })?.runTab).toBeUndefined();
});

it.each([
  ['actionGovernancePolicy', '/access-approval-policy', 'actionGovernancePolicyId', 'Política de cambio'],
  ['accessGovernancePolicy', '/accessgovernancepolicies', 'accessGovernancePolicyId', 'Política de acceso'],
] as const)('abre la política por su ID público y en consulta: %s', (kind, to, stateKey, label) => {
  const id = '11111111-1111-4111-8111-111111111111';
  expect(notificationResourceNavigation({ kind, id, label, parentId: null })).toEqual({ to,
    state: { [stateKey]: id, mode: 'view' }, label });
  expect(notificationResourceKindLabel(kind)).toBe(label);
});
