import type { PersonAgileRoleAssignmentItem } from '@/features/persons/agile/domain/personAgileAssignment.types';
import { formatUtcInSystemTimeZone } from '@/services/systemTimeZone';
export function agileAssignmentDetails(item: PersonAgileRoleAssignmentItem, timeZone?: string): string {
  const formatInstant = (value: string) => timeZone ? formatUtcInSystemTimeZone(value, timeZone) : value;
  return [item.assignmentMode?.trim() || null,
    item.validFrom ? `Desde ${formatInstant(item.validFrom)}` : null,
    item.validTo ? `Hasta ${formatInstant(item.validTo)}` : null].filter(Boolean).join(' · ');
}

export function agileAssignmentEffectiveDetails(
  item: Pick<PersonAgileRoleAssignmentItem, 'validFrom' | 'validTo' | 'effectiveValidity'>,
  timeZone?: string,
): string | undefined {
  const period = item.effectiveValidity;
  if (period === undefined) return undefined;
  if (!period?.hasOverlap) return 'Sin vigencia efectiva';
  const sameInstant = (left?: string | null, right?: string | null) => left && right
    ? Date.parse(left) === Date.parse(right) : !left && !right;
  if (sameInstant(item.validFrom, period.validFrom) && sameInstant(item.validTo, period.validTo)) return undefined;
  const format = (value: string | null) => value && timeZone ? formatUtcInSystemTimeZone(value, timeZone) : value;
  return `Vigencia efectiva de ${format(period.validFrom) ?? 'inicio abierto'} a ${format(period.validTo) ?? 'fin abierto'}`;
}
