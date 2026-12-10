import { expect, it } from 'vitest';
import { summarizeAccountAssociations } from './accountAssociationSummary';
import { associationAccessSummary, type RecipientAssociationPresentation } from './recipientAssociationPresentation';

const association = (changes: Partial<RecipientAssociationPresentation>): RecipientAssociationPresentation => ({
  accountId: 'cuenta', businessApplicationId: 'app', applicationName: 'Aplicación', connectorId: 'conector', connectorName: 'Conector',
  hasRecipient: true, group: 'Expected', expectedRoleCount: 1, expectedPermissionCount: 0, observedRoleCount: 1, observedPermissionCount: 0,
  observationCoverage: 'Presence', lastObservedAt: '2026-12-02T10:00:00Z', hasFutureNeed: false, blockingTaskCount: 0,
  policy: { configuredMode: 'Inherit', generalMode: 'Keep', effectiveMode: 'Keep', source: 'General', generalVersion: 'v', isValid: true },
  reason: 'Prueba', access: [], ...changes,
});

it('cuenta Aplicaciones únicas y parejas conservadas sin sumarlas como categorías excluyentes', () => {
  const summary = summarizeAccountAssociations([], [association({}), association({ connectorId: 'otro' }),
    association({ connectorId: 'tercero', group: 'ObservedOnly', hasRecipient: false, expectedRoleCount: 0 }),
    association({ businessApplicationId: 'otra', group: 'Retained', expectedRoleCount: 0, observedRoleCount: 0 }),
    association({ businessApplicationId: 'otra', connectorId: 'otro', group: 'Retained', expectedRoleCount: 0, observedRoleCount: 0 })]);
  expect(summary.expectedApplicationCount).toBe(1);
  expect(summary.observedOnlyApplicationCount).toBe(1);
  expect(summary.retainedLinkCount).toBe(2);
});

it('no convierte cálculo u observación desconocidos en cero', () => {
  const unknown = association({ group: 'Pending', expectedRoleCount: null, expectedPermissionCount: null,
    observedRoleCount: null, observedPermissionCount: null, observationCoverage: 'Error' });
  expect(summarizeAccountAssociations([], [unknown]).expectedApplicationCount).toBeNull();
  expect(associationAccessSummary(unknown)).toBe('Esperado sin calcular · Observación incompleta');
  expect(summarizeAccountAssociations([], [unknown]).retainedLinkCount).toBe(0);
  expect(summarizeAccountAssociations([], [], false).expectedApplicationCount).toBeNull();
});
