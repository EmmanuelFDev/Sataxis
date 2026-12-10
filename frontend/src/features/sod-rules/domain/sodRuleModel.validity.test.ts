import { expect, it } from 'vitest';
import { sodRuleDraftFrom, sodRulePayload } from './sodRuleModel';

it.each([
  ['America/Argentina/Buenos_Aires', '2026-11-09', '2026-11-10T02:59:59.999Z'],
  ['America/New_York', '2026-03-08', '2026-03-09T03:59:59.999Z'],
  ['America/New_York', '2026-11-01', '2026-11-02T04:59:59.999Z'],
])('conserva el último instante del día inclusivo en %s (%s)', (zone, date, expected) => {
  const draft = { ...sodRuleDraftFrom(), validityMode: 'Temporal' as const, validTo: date };
  expect(sodRulePayload(draft, zone).validTo).toBe(expected);
});

it('conserva el instante original si se guarda otro atributo y limpia las fechas al elegir vigencia permanente', () => {
  const original = { validFrom: '2026-11-09T03:00:00.000Z', validTo: '2026-11-10T02:59:59.000Z' };
  const draft = { ...sodRuleDraftFrom(), validityMode: 'Temporal' as const, validFrom: '2026-11-09', validTo: '2026-11-09' };
  expect(sodRulePayload(draft, 'America/Argentina/Buenos_Aires', original).validTo).toBe(original.validTo);
  const permanent = sodRulePayload({ ...draft, validityMode: 'Permanente' }, 'America/Argentina/Buenos_Aires', original);
  expect(permanent.validFrom).toBeNull();
  expect(permanent.validTo).toBeNull();
});
