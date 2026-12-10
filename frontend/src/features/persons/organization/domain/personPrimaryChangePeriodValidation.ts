const MINUTE_IN_MILLISECONDS = 60_000;

export const PRIMARY_CHANGE_OUTSIDE_ASSIGNMENT_PERIOD =
  'PRIMARY_CHANGE_OUTSIDE_ASSIGNMENT_PERIOD';

export interface PrimaryChangeMinuteRange {
  validFrom: Date | null;
  validTo: Date | null;
  minimum: Date | null;
  maximum: Date | null;
  defaultValue: Date | null;
  hasSelectableMinute: boolean;
}

export interface PrimaryChangePeriodProblem {
  code: typeof PRIMARY_CHANGE_OUTSIDE_ASSIGNMENT_PERIOD;
  field: 'effectiveAt';
  message: string;
  effectiveAt: string;
  validFrom: string;
  validTo: string | null;
  bounds: 'exclusive';
}

function parseDate(value: string | null | undefined): Date | null {
  if (!value) return null;
  const parsed = new Date(value);
  return Number.isNaN(parsed.getTime()) ? null : parsed;
}

function firstMinuteStrictlyAfter(value: Date): Date {
  return new Date(
    Math.floor(value.getTime() / MINUTE_IN_MILLISECONDS) * MINUTE_IN_MILLISECONDS
      + MINUTE_IN_MILLISECONDS,
  );
}

function lastMinuteStrictlyBefore(value: Date): Date {
  const minuteStart = Math.floor(value.getTime() / MINUTE_IN_MILLISECONDS) * MINUTE_IN_MILLISECONDS;
  return new Date(
    minuteStart < value.getTime()
      ? minuteStart
      : minuteStart - MINUTE_IN_MILLISECONDS,
  );
}

function firstMinuteNotBefore(value: Date): Date {
  return new Date(
    Math.ceil(value.getTime() / MINUTE_IN_MILLISECONDS) * MINUTE_IN_MILLISECONDS,
  );
}

export function getPrimaryChangeMinuteRange(
  validFromValue: string | null | undefined,
  validToValue: string | null | undefined,
  now: Date = new Date(),
): PrimaryChangeMinuteRange {
  const validFrom = parseDate(validFromValue);
  const validTo = parseDate(validToValue);
  if (!validFrom) {
    return {
      validFrom: null,
      validTo,
      minimum: null,
      maximum: validTo ? lastMinuteStrictlyBefore(validTo) : null,
      defaultValue: null,
      hasSelectableMinute: false,
    };
  }

  const minimum = firstMinuteStrictlyAfter(validFrom);
  const maximum = validTo ? lastMinuteStrictlyBefore(validTo) : null;
  const currentMinute = firstMinuteNotBefore(now);
  const defaultValue = new Date(Math.max(minimum.getTime(), currentMinute.getTime()));
  const hasSelectableMinute = !maximum || defaultValue.getTime() <= maximum.getTime();

  return {
    validFrom,
    validTo,
    minimum,
    maximum,
    defaultValue: hasSelectableMinute ? defaultValue : null,
    hasSelectableMinute,
  };
}
export function validatePrimaryChangeEffectiveAt(
  effectiveAtValue: string | null | undefined,
  validFromValue: string | null | undefined,
  validToValue: string | null | undefined,
): string | null {
  const effectiveAt = parseDate(effectiveAtValue);
  const validFrom = parseDate(validFromValue);
  const validTo = parseDate(validToValue);

  if (!validFrom) {
    return 'No se pudo determinar el inicio del período de esta asignación.';
  }
  if (!effectiveAt) {
    return 'Seleccioná una fecha y hora válidas.';
  }
  if (effectiveAt.getTime() <= validFrom.getTime()) {
    return 'La fecha debe ser posterior al inicio del período de la asignación.';
  }
  if (validTo && effectiveAt.getTime() >= validTo.getTime()) {
    return 'La fecha debe ser anterior a la finalización del período de la asignación.';
  }
  return null;
}

export function readPrimaryChangePeriodProblem(error: unknown): PrimaryChangePeriodProblem | null {
  if (!error || typeof error !== 'object') return null;
  const payload = 'payload' in error ? (error as { payload?: unknown }).payload : error;
  if (!payload || typeof payload !== 'object') return null;

  const candidate = payload as Partial<PrimaryChangePeriodProblem>;
  if (
    candidate.code !== PRIMARY_CHANGE_OUTSIDE_ASSIGNMENT_PERIOD
    || candidate.field !== 'effectiveAt'
    || typeof candidate.effectiveAt !== 'string'
    || typeof candidate.validFrom !== 'string'
    || candidate.bounds !== 'exclusive'
  ) {
    return null;
  }

  return {
    code: candidate.code,
    field: candidate.field,
    message: typeof candidate.message === 'string'
      ? candidate.message
      : 'La fecha elegida está fuera del período de la asignación.',
    effectiveAt: candidate.effectiveAt,
    validFrom: candidate.validFrom,
    validTo: typeof candidate.validTo === 'string' ? candidate.validTo : null,
    bounds: candidate.bounds,
  };
}
