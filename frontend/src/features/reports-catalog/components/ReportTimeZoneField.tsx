import CustomSelect from '@/components/ui/selects/CustomSelect/CustomSelect';
import { resolveDisplayTimeZone } from '@/services/displayTimeZone';
import { useSystemTimeZone } from '@/services/systemTimeZone';
import FormLayout from '@/shared/ui/FormLayout/FormLayout';

export function ReportTimeZoneField({ filters, onChange }: {
  filters: Record<string, string>;
  onChange: (name: string, value: string) => void;
}) {
  const systemZone = useSystemTimeZone();
  const localZone = resolveDisplayTimeZone(systemZone.data?.ianaId);
  const timeZone = filters.reportTimeZone || localZone;
  const zones = Array.from(new Set([localZone, 'UTC', systemZone.data?.ianaId, timeZone].filter((zone): zone is string => Boolean(zone))));

  return (
    <FormLayout.Item label="Zona horaria del reporte" htmlFor="report-time-zone">
      <CustomSelect
        name="report-time-zone"
        value={timeZone}
        onChange={event => onChange('reportTimeZone', event.target.value)}
        options={zones.map(zone => ({ value: zone, label: zone === localZone ? `Mi zona (${zone})` : zone }))}
      />
    </FormLayout.Item>
  );
}
