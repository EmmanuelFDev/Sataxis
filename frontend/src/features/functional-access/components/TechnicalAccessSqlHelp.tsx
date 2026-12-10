import { ConnectorSqlExample } from '@/features/connectors/components/ConnectorSqlExample';
import { mechanismSqlExample } from '@/features/connectors/connectorSqlExamples';
import { mechanismLabels, type ConnectorMechanism } from '@/features/connectors/connectorMechanisms';
import { useConnectorCapabilities } from '@/features/connectors/hooks/useConnectorCapabilities';

const sampleMechanism: ConnectorMechanism = {
  id: '', name: '', enabled: true, kind: 'SqlCustomCommand',
  schema: 'dbo', table: 'Accesos', accountColumn: 'Usuario', accessColumn: 'Permiso', accountKey: 'Name',
  applicationColumn: '', statusColumn: '', activeValue: '', revokedValue: '',
  inventoryMode: 'Custom', accessQuery: '', scopedAccessQuery: '', operations: [],
};

const operationHelp: Record<string, string> = {
  Query: 'Devuelve un único valor bit: 1 si el acceso existe y 0 si no existe; describe el estado previo sin modificarlo.',
  Verify: 'Devuelve el estado observado (bit 1 o 0), no si la operación fue exitosa. SATAxis lo compara con el estado esperado, también después de una revocación.',
  Grant: 'Asigna el acceso a la cuenta indicada. SATAxis comprueba después el resultado con la consulta de verificación.',
  Revoke: 'Retira el acceso de la cuenta indicada. SATAxis comprueba después su ausencia con la consulta de verificación.',
  Rollback: 'Restaura el estado indicado por @ExpectedPermissionPresent: 1 para presencia y 0 para ausencia. No equivale siempre a revocar.',
};

export function TechnicalAccessSqlHelp({ connectorId, mechanismId, action, operation, label, accessRight, externalScope }: {
  connectorId: string | null | undefined;
  mechanismId: string | null | undefined;
  action?: string;
  operation: string;
  label: string;
  accessRight?: string;
  externalScope?: string;
}) {
  const query = useConnectorCapabilities(connectorId);
  const selected = query.data?.mechanisms.find(item => item.id === mechanismId);
  const kind = selected?.kind ?? action ?? (query.data?.accountSource === 'Native' ? 'SqlDatabaseRole' : undefined);
  const problem = query.isError ? 'No se pudo cargar la configuración del Conector. Volvé a abrir la ayuda cuando esté disponible.'
    : !query.data ? 'Esperá a que se cargue la configuración del Conector para obtener un ejemplo acorde al acceso.'
    : mechanismId && !selected ? 'La configuración seleccionada ya no está disponible. Seleccioná una configuración válida.'
    : selected && action && selected.kind !== action ? 'Seleccioná una configuración que corresponda al tipo de acceso.'
    : !selected && kind !== 'SqlDatabaseRole' && kind !== 'SqlObjectGrant' ? 'Seleccioná la configuración del Conector para obtener el ejemplo correspondiente.'
    : undefined;
  const mechanism = selected?.kind === 'SqlEntitlementTable' ? selected : { ...sampleMechanism, kind: kind ?? 'SqlCustomCommand' };
  const custom = kind === 'SqlCustomCommand';
  const native = kind === 'SqlDatabaseRole' || kind === 'SqlObjectGrant';
  const example = problem ? `-- ${problem}` : mechanismSqlExample(mechanism, operation, accessRight, Boolean(externalScope?.trim()));
  const description = problem ?? [
    `${mechanismLabels[kind ?? ''] ?? 'SQL'}${selected ? ` · ${selected.name}` : ' · Mecanismo estándar'}.`,
    operationHelp[operation],
    '@ResourceExternalReference contiene el nombre, código o ID externo del acceso; @ResolvedAccountName, el nombre resuelto de la cuenta.',
    mechanism.accountKey === 'ExternalId' ? 'Esta configuración usa @ExternalAccountId como clave de cuenta.' : '',
    mechanism.applicationColumn ? 'El filtro por Aplicación usa @ExternalApplicationIdentifier.' : '',
    mechanism.statusColumn ? 'Los valores activo y revocado se reciben en @MechanismActiveValue y @MechanismRevokedValue.' : '',
    custom ? 'No se puede deducir tu esquema de un comando personalizado: dbo.Accesos, Usuario y Permiso son ilustrativos. Adaptá el ejemplo a tu repositorio; para una clave externa usá @ExternalAccountId.' : '',
    custom && externalScope?.trim() ? 'El ámbito informado identifica el destino junto con la referencia: filtrá Query, Grant, Revoke, Verify y Rollback por @ResourceExternalScope. El inventario completo y acotado deben devolver ExternalScope. Vacío nunca es un comodín.' : '',
    native ? 'Ejemplo de acceso directo. La ejecución nativa de SQL administra también las comprobaciones de identidad y estado; esta consulta no reproduce toda esa lógica.' : '',
    'Usá parámetros SQL; no interpolaciones {{...}}. La ayuda no modifica el comando guardado.',
  ].filter(Boolean).join(' ');

  return <ConnectorSqlExample label={label} query={example} description={description} />;
}
