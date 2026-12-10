import { useQuery } from '@tanstack/react-query';
import { AlertTriangle } from 'lucide-react';
import { isExactInstant } from '@/services/exactSystemTime';
import { formatUtcInSystemTimeZone, useSystemTimeZone } from '@/services/systemTimeZone';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { previewPersonAgileAssignmentValidity } from '../api/personAgileAssignmentsRepository';

export function AgileAssignmentValidityWarning({ structureType, structureId, agileRoleId, validFrom, validTo }: {
  structureType: string;
  structureId: string;
  agileRoleId: string;
  validFrom: string;
  validTo: string;
}) {
  const query = useQuery({
    queryKey: DOMAIN_QUERIES.personAgileRoleAssignments.keys.validityPreview(
      structureType, structureId, agileRoleId, validFrom, validTo,
    ),
    queryFn: ({ signal }) => previewPersonAgileAssignmentValidity({ structureType, structureId, agileRoleId, validFrom, validTo }, signal),
    enabled: isExactInstant(validFrom) && (!validTo || (isExactInstant(validTo) && Date.parse(validTo) > Date.parse(validFrom))),
    retry: false,
  });
  const { data: timeZone } = useSystemTimeZone(Boolean(query.data?.isClipped));
  const effective = query.data?.effectiveValidity;
  const zone = timeZone?.ianaId;
  const format = (instant: string) => zone ? formatUtcInSystemTimeZone(instant, zone) : instant;
  let warning: string;
  if (query.data?.structureInactive) {
    warning = 'La asignación se puede guardar. Podrá aportar acceso cuando la estructura y, si corresponde, su Tribe estén activas y coincidan las vigencias.';
  } else if (query.data?.isClipped && effective) {
    warning = !effective.hasOverlap
      ? 'La asignación se puede guardar. Quedará sin vigencia efectiva porque las fechas no se cruzan con las del contexto Agile.'
      : `La asignación se puede guardar. Su vigencia efectiva será desde ${format(effective.validFrom ?? validFrom)}${effective.validTo ? ` hasta ${format(effective.validTo)} (fin exclusivo)` : ', sin fecha de fin'}.`;
  } else {
    return null;
  }
  return (
    <div role="status" className="flex items-start gap-2 rounded-md border border-soft background-muted p-3 text-sm text-primary-color">
      <AlertTriangle size={16} className="mt-0.5 shrink-0" aria-hidden="true" />
      <span>{warning}</span>
    </div>
  );
}
