import CustomSelect from '@/components/ui/selects/CustomSelect/CustomSelect';
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select';
import { FormItem } from '@/shared/ui/FormLayout/FormLayout';
import { ConnectorMechanismSelect } from '@/features/connectors/components/ConnectorMechanismSelect';
import { mechanismLabels } from '@/features/connectors/connectorMechanisms';
import { useConnectorCapabilities } from '@/features/connectors/hooks/useConnectorCapabilities';

export type TechnicalAccessDefinitionValue = {
  action: string;
  accessRight?: string;
  accessMechanismId?: string | null;
};

export function TechnicalAccessDefinitionFields({ connectorId, value, allowedActions, disabled, error, onChange }: {
  connectorId: string | null | undefined;
  value: TechnicalAccessDefinitionValue;
  allowedActions: readonly string[];
  disabled: boolean;
  error?: string;
  onChange: (value: TechnicalAccessDefinitionValue) => void;
}) {
  const capabilities = useConnectorCapabilities(connectorId);
  const actions = (capabilities.data?.supportedActions ?? allowedActions).filter(action =>
    capabilities.data?.connectorType !== 'SqlServer' || capabilities.data.accountSource === 'Native'
      || !['SqlDatabaseRole', 'SqlObjectGrant'].includes(action));
  return <>
    <FormItem label="Tipo de acceso" required error={error} hint="Define el acceso físico; sus opciones dependen del Conector.">
      <CustomSelect name="Tipo de acceso" aria-label="Tipo de acceso" value={value.action}
        disabled={disabled || actions.length <= 1 && Boolean(value.action)}
        options={[{ value: '', label: 'Seleccionar tipo de acceso' }, ...actions.map(action => ({ value: action, label: mechanismLabels[action] ?? action }))]}
        onChange={event => onChange({ action: event.target.value, accessMechanismId: null,
          accessRight: event.target.value === 'SqlObjectGrant' ? 'SELECT' : '' })} />
    </FormItem>
    <ConnectorMechanismSelect showStandard={value.action.startsWith('Sql')} disabled={disabled}
      connectorId={connectorId} value={value.accessMechanismId} kind={value.action}
      onChange={accessMechanismId => onChange({ ...value, accessMechanismId })} />
    {value.action === 'SqlObjectGrant' && <FormItem label="Derecho SQL sobre la tabla completa" required>
      <Select value={value.accessRight || 'SELECT'} disabled={disabled} onValueChange={accessRight => onChange({ ...value, accessRight })}>
        <SelectTrigger aria-label="Permiso SQL"><SelectValue /></SelectTrigger>
        <SelectContent>{['SELECT', 'INSERT', 'UPDATE', 'DELETE', 'REFERENCES'].map(right => <SelectItem key={right} value={right}>{right}</SelectItem>)}</SelectContent>
      </Select>
    </FormItem>}
  </>;
}

export function sqlAccessReferenceHint(action: string) {
  return action === 'SqlDatabaseRole' ? 'Nombre exacto del rol en la base de datos, por ejemplo VentasSQL.'
    : action === 'SqlObjectGrant' ? 'Referencia de la tabla completa, por ejemplo [dbo].[Facturas]. El derecho se elige por separado.'
    : action === 'SqlEntitlementTable' ? 'Código o ID del acceso en la columna configurada, por ejemplo FACTURAS_CONSULTA.'
    : 'Nombre, código o ID que interpretan los comandos personalizados. Debe coincidir con el repositorio externo.';
}
