import { FormItem } from '@/shared/ui/FormLayout/FormLayout';
import { Select, SelectTrigger, SelectValue, SelectContent, SelectItem } from '@/components/ui/select';
import { useConnectorCapabilities } from '../hooks/useConnectorCapabilities';
import { mechanismLabels, type ConnectorMechanism } from '../connectorMechanisms';

export function ConnectorMechanismSelect({ connectorId, value, kind, showStandard = false, disabled = false, onChange }: {
  connectorId: string | null | undefined; value: string | null | undefined; kind?: string;
  showStandard?: boolean; disabled?: boolean; onChange: (value: string | null, mechanism?: ConnectorMechanism) => void;
}) {
  const query = useConnectorCapabilities(connectorId);
  const mechanisms = (query.data?.mechanisms ?? []).filter(item => (!kind || item.kind === kind)
    && (item.enabled || item.id === value));
  const required = kind === 'SqlEntitlementTable' || kind === 'SqlCustomCommand' || kind === 'PlatformPermission';
  if (!showStandard && !required && !mechanisms.length && !value && !query.error) return null;
  return <FormItem label="Configuración del Conector" hint={required ? 'Se define una vez en el Conector y se reutiliza en sus accesos.' : 'Sin configuración específica se utiliza el mecanismo estándar del Conector.'}
    error={query.error ? 'No se pudieron consultar las configuraciones del Conector.' : undefined}>
    <Select value={value || 'standard'} disabled={disabled || query.isLoading || Boolean(query.error)} onValueChange={id => onChange(id === 'standard' ? null : id, mechanisms.find(item => item.id === id))}>
      <SelectTrigger aria-label="Configuración del Conector"><SelectValue /></SelectTrigger>
      <SelectContent><SelectItem value="standard">{required ? 'Seleccionar configuración' : 'Mecanismo estándar'}</SelectItem>
        {value && !mechanisms.some(item => item.id === value) && <SelectItem value={value} disabled>Configuración no disponible</SelectItem>}
        {mechanisms.map(item => <SelectItem key={item.id} value={item.id} disabled={!item.enabled}>{item.name} · {mechanismLabels[item.kind] ?? item.kind}{!item.enabled ? ' · deshabilitada' : ''}</SelectItem>)}
      </SelectContent>
    </Select>
    {required && !query.isLoading && !mechanisms.length && <p className="text-subtitle-color">Creá la configuración en Conectores antes de guardar este acceso.</p>}
  </FormItem>;
}
