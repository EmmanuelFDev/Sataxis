import { afterEach, expect, it, vi } from 'vitest';
import { getInitialFormState } from './certificationDraftMapper';
import { certificationValidators } from './certificationValidators';

afterEach(() => vi.useRealTimers());

it('valida el límite del nombre de campaña sin recortar lo ingresado', () => {
  const state = getInitialFormState();
  state.campaignName = 'á'.repeat(256);
  expect(certificationValidators.validateBasicInfo(state).errors.campaignName).toBeUndefined();
  state.campaignName += 'x';
  expect(certificationValidators.validateBasicInfo(state).errors.campaignName)
    .toBe('El nombre de la campaña admite hasta 256 caracteres.');
  expect(state.campaignName).toHaveLength(257);
});

it('valida la primera ocurrencia semanal, no la fecha límite inicial de la recurrencia', () => {
  vi.useFakeTimers();
  vi.setSystemTime(new Date('2026-11-09T12:00:00'));
  const state = getInitialFormState();
  state.executionMode = 'Recurring';
  state.recurrence = {
    ...state.recurrence,
    frequency: 'Weekly',
    weekDay: 'Tuesday',
    startLocal: '2026-11-09T11:00',
  };

  expect(certificationValidators.validateScheduling(state).errors.recurrenceStartLocal).toBeUndefined();
});

it('rechaza una primera ocurrencia diaria que ya pasó', () => {
  vi.useFakeTimers();
  vi.setSystemTime(new Date('2026-11-09T12:00:00'));
  const state = getInitialFormState();
  state.executionMode = 'Recurring';
  state.recurrence = {
    ...state.recurrence,
    frequency: 'Daily',
    startLocal: '2026-11-09T11:00',
  };

  expect(certificationValidators.validateScheduling(state).errors.recurrenceStartLocal)
    .toBe('La primera ocurrencia debe corresponder al minuto actual o ser futura.');
});

it('usa la zona de SATAxis al validar una recurrencia futura', () => {
  vi.useFakeTimers();
  vi.setSystemTime(new Date('2026-11-09T15:00:00Z'));
  const state = getInitialFormState();
  state.executionMode = 'Recurring';
  state.recurrence = {
    ...state.recurrence,
    frequency: 'Daily',
    startLocal: '2026-11-09T06:00',
  };

  expect(certificationValidators.validateScheduling(state, 'Pacific/Honolulu').errors.recurrenceStartLocal)
    .toBeUndefined();
});

it('rechaza la programación vencida en la zona de SATAxis', () => {
  vi.useFakeTimers();
  vi.setSystemTime(new Date('2026-11-09T15:00:00Z'));
  const state = getInitialFormState();
  state.executionMode = 'ScheduleOnce';
  state.recurrence = {
    ...state.recurrence,
    startLocal: '2026-11-09T23:30',
  };

  expect(certificationValidators.validateScheduling(state, 'Asia/Tokyo').errors.startLocal)
    .toBe('La fecha programada debe corresponder al minuto actual o ser futura.');
});

it('exige hora de inicio en la programación única aunque exista fecha de vencimiento', () => {
  const state = getInitialFormState('UTC');
  state.executionMode = 'ScheduleOnce';
  state.recurrence = { ...state.recurrence, startLocal: '' };
  state.dueDate = '2026-11-30';

  expect(certificationValidators.validateScheduling(state, 'UTC').errors.startLocal)
    .toBe('Ingresá la fecha y hora de ejecución de la campaña.');
});
