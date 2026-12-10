import { useSystemTimeZone, formatUtcInSystemTimeZone } from '@/services/systemTimeZone';
import { FormLayout } from '@/shared/ui/FormLayout';
import { AgileReadOnlyField, AgileReadOnlyGrid } from './AgileReadOnlyDetails';

export function AgileValidityDetails({
  validFrom,
  validTo,
}: {
  validFrom: string | null;
  validTo: string | null;
}) {
  const isPermanent = !validTo;
  const { data: zone } = useSystemTimeZone();
  const formatDate = (value: string | null, emptyLabel: string) => value
    ? (zone ? formatUtcInSystemTimeZone(value, zone.ianaId) : value)
    : emptyLabel;

  return (
    <FormLayout.Section title="Período de vigencia">
      <AgileReadOnlyGrid cols={2}>
        <AgileReadOnlyField label="Tipo de vigencia" className="col-start-1" value={isPermanent ? 'Permanente' : 'Temporal'} />
        {(
          <>
            <AgileReadOnlyField label="Vigente desde" className="col-start-1" value={formatDate(validFrom, 'Sin fecha de inicio')} />
            <AgileReadOnlyField label="Vigente hasta" className="col-start-1" value={formatDate(validTo, 'Sin fecha de fin')} />
          </>
        )}
      </AgileReadOnlyGrid>
    </FormLayout.Section>
  );
}
