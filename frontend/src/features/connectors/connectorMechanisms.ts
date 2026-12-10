import type { ConnectorForm, ConnectorKind, ConnectorOperationConfiguration } from './connectorTypes';

export type ConnectorMechanism = {
  id: string; name: string; kind: string; enabled: boolean;
  schema: string; table: string; accountColumn: string; accessColumn: string;
  accountKey: 'Name' | 'ExternalId'; applicationColumn: string; applicationIdentifierType?: 'Text' | 'Int32' | 'Int64'; statusColumn: string;
  activeValue: string; revokedValue: string; minimumAccessReference?: string;
  inventoryMode: 'Standard' | 'Custom'; accessQuery: string; scopedAccessQuery: string;
  operations: Array<Pick<ConnectorOperationConfiguration, 'operationType' | 'executionMode' | 'commandTemplate' | 'timeoutSeconds' | 'maxRetries' | 'idempotencyMode'>>;
};

export function orderConnectorMechanisms(mechanisms: ConnectorMechanism[]): ConnectorMechanism[] {
  return mechanisms.map(mechanism => ({
    ...mechanism,
    operations: [...mechanism.operations].sort((left, right) => left.operationType.localeCompare(right.operationType)),
  })).sort((left, right) => left.id.localeCompare(right.id));
}

export const mechanismLabels: Record<string, string> = {
  AdGroupMembership: 'Grupo de Active Directory', SqlDatabaseRole: 'Rol de base de datos',
  SqlObjectGrant: 'Permiso sobre tabla completa', SqlEntitlementTable: 'Tabla de accesos de una aplicación',
  SqlCustomCommand: 'SQL personalizado', PlatformPermission: 'Comandos personalizados',
  SapRoleProfile: 'Rol SAP simple o compuesto (RFC)', IbmIGroupMembership: 'Grupo o grupo suplementario',
  IbmIObjectAuthority: 'Autoridad sobre objeto', IbmIAuthorizationList: 'Lista de autorización',
};

export function mechanismKinds(type: ConnectorKind | '', accountSource: ConnectorForm['accountSource'] = 'Native') {
  if (type === 'GenericOdbc') return ['SqlCustomCommand'];
  if (type === 'SqlServer') return accountSource === 'Native'
    ? ['SqlDatabaseRole', 'SqlObjectGrant', 'SqlEntitlementTable', 'SqlCustomCommand']
    : ['SqlEntitlementTable', 'SqlCustomCommand'];
  if (type === 'ActiveDirectoryLdap') return [];
  if (type === 'SapRoles' || type === 'SapHana') return ['SapRoleProfile'];
  if (type === 'AS400Adapter') return ['IbmIGroupMembership', 'IbmIObjectAuthority', 'IbmIAuthorizationList'];
  return ['PlatformPermission'];
}

export const mechanismOperationLabels = {
  Query: 'Consultar estado previo', Grant: 'Asignar', Revoke: 'Revocar', Verify: 'Verificar resultado', Rollback: 'Revertir',
} as const;

export function canGenerateSqlInventory(accountSource: ConnectorForm['accountSource'], kind: string) {
  return accountSource === 'Native' && ['SqlDatabaseRole', 'SqlObjectGrant', 'SqlEntitlementTable'].includes(kind)
    || accountSource === 'SqlTable' && kind === 'SqlEntitlementTable';
}

export function defaultMechanismOperation(operationType: keyof typeof mechanismOperationLabels, kind = 'SqlCustomCommand'): ConnectorMechanism['operations'][number] {
  const custom = requiresMechanismCommand(kind, operationType);
  return { operationType,
    executionMode: kind === 'SqlEntitlementTable' && operationType === 'Rollback' ? 'Unavailable' : 'Automatic',
    commandTemplate: null, timeoutSeconds: 60, maxRetries: custom ? 0 : 1, idempotencyMode: custom ? 'None' : 'Executor' };
}

export function customizeMechanismOperations(item: ConnectorMechanism) {
  return (Object.keys(mechanismOperationLabels) as Array<keyof typeof mechanismOperationLabels>).map(operationType =>
    item.operations.find(operation => operation.operationType === operationType)
      ?? defaultMechanismOperation(operationType, item.kind));
}

export function requiresMechanismCommand(kind: string, operationType: string) {
  return kind === 'SqlCustomCommand' || kind === 'PlatformPermission' || kind === 'SqlEntitlementTable' && operationType === 'Rollback';
}

export function mechanismNameError(item: ConnectorMechanism, mechanisms: readonly ConnectorMechanism[]): string | undefined {
  const name = item.name.trim().toUpperCase();
  if (!name) return 'Completá el nombre de la configuración.';
  if (mechanisms.some(other => other.id !== item.id && other.name.trim().toUpperCase() === name))
    return 'Cada configuración debe tener un nombre único dentro del Conector.';
}

export function newMechanism(kind: string, existing: readonly ConnectorMechanism[] = []): ConnectorMechanism {
  const baseName = mechanismLabels[kind] ?? kind;
  const names = new Set(existing.map(item => item.name.trim().toUpperCase()));
  let name = baseName;
  for (let suffix = 2; names.has(name.toUpperCase()); suffix += 1) name = `${baseName} ${suffix}`;
  return { id: crypto.randomUUID(), kind, name, enabled: true,
    schema: 'dbo', table: '', accountColumn: '', accessColumn: '', accountKey: 'Name',
    applicationColumn: '', applicationIdentifierType: 'Text', statusColumn: '', activeValue: '', revokedValue: '', minimumAccessReference: '',
    inventoryMode: kind === 'SqlCustomCommand' ? 'Custom' : 'Standard', accessQuery: '', scopedAccessQuery: '', operations: [] };
}
