import { AnyRecord } from '../../utils/display';
import { recipientRetentionModeSchema } from '@/features/accounts/domain/recipientRetentionPolicy';
import { canGenerateSqlInventory, orderConnectorMechanisms } from './connectorMechanisms';
import type {
  CatalogItem,
  Connector,
  ConnectorForm,
  ConnectorKind,
  ConnectorMode,
  ConnectorOperationConfiguration,
} from './connectorTypes';

const operationTypes: ConnectorOperationConfiguration['operationType'][] = ['Query', 'Grant', 'Revoke', 'Verify', 'Rollback'];

function readRecipientRetentionMode(connector: Connector): ConnectorForm['recipientRetentionMode'] {
  if (!connector.recipientRetention) return 'Inherit';
  const parsed = recipientRetentionModeSchema.safeParse(connector.recipientRetention.configuredMode);
  return parsed.success ? parsed.data : '';
}

export function supportsApplicationCode(type: ConnectorKind | '') {
  return type === 'SqlServer' || type === 'GenericOdbc' || type === 'PowerShell' || type === 'CommandLine';
}

export function operationDefaultsForType(
  type: ConnectorKind | '',
): ConnectorOperationConfiguration[] {
  const supportsCommandTemplate = type === 'SqlServer' || type === 'GenericOdbc' || type === 'PowerShell' || type === 'CommandLine';
  const executionMode = type === 'ActiveDirectoryLdap' || type === 'SqlServer'
    ? 'Automatic'
    : 'Unavailable';
  return operationTypes.map((operationType) => ({
    operationType,
    executionMode: type === 'ActiveDirectoryLdap' && operationType === 'Rollback' ? 'Unavailable' : executionMode,
    commandTemplate: null,
    timeoutSeconds: 60,
    maxRetries: type === 'ActiveDirectoryLdap' && operationType === 'Rollback' ? 0 : type === 'ActiveDirectoryLdap' || type === 'SqlServer' ? 1 : 0,
    idempotencyMode: type === 'ActiveDirectoryLdap' || type === 'SqlServer' ? 'Executor' : 'None',
    status: 'Active',
    supportsCommandTemplate,
    executorKind: type || 'Unavailable',
    source: 'ConnectorType',
  }));
}

export const emptyForm: ConnectorForm = {
  id: '', code: '', name: '', technicalConnectionId: '', type: '', technicalPlatformId: '',
  mode: 'Production', status: 'Active', readOnlyMode: true, supportsRemediation: false,
  description: '', applicationCode: '', baseDn: '', accessQuery: '', scopedAccessQuery: '', mechanisms: [],
  inventoryMode: 'Standard', accountSource: 'Native', externalAccountIdType: 'ExternalId', lookupByExternalIdCommandTemplate: '', lookupByNameCommandTemplate: '',
  accountTableSchema: 'dbo', accountTable: '', accountIdColumn: 'Id', accountNameColumn: 'UserName',
  accountNamePolicyMode: 'Global', accountNamePolicyExpression: '', accountNamePolicyCaseSensitive: false,
  recipientRetentionMode: 'Inherit',
  accountEnumerationQuery: '',
  operationConfigurations: [],
  operationReason: '',
};

export function parseConfig(raw: unknown): AnyRecord {
  if (!raw) return {};
  if (typeof raw === 'object') return raw as AnyRecord;
  try {
    const parsed = JSON.parse(String(raw));
    return parsed && typeof parsed === 'object' ? parsed as AnyRecord : {};
  } catch {
    return {};
  }
}

export function toPascal(key: string) {
  return key ? key.charAt(0).toUpperCase() + key.slice(1) : key;
}

export function readValue(row: AnyRecord | undefined, ...keys: string[]) {
  if (!row) return '';
  for (const key of keys) {
    const value = row[key] ?? row[toPascal(key)] ?? row[key.toUpperCase()];
    if (value !== undefined && value !== null && String(value).trim() !== '') return String(value);
  }
  return '';
}

export function connectorId(connector: AnyRecord | Connector): string { return String(connector.id ?? readValue(connector, 'id')); }
export function connectorKey(connector: AnyRecord) { return connectorId(connector) || readValue(connector, 'code', 'name'); }
export function connectorName(connector: AnyRecord) { return readValue(connector, 'name') || 'Conector sin nombre'; }
export function connectorCode(connector: AnyRecord) { return readValue(connector, 'code') || '-'; }
export function connectorStatus(connector: AnyRecord) { return readValue(connector, 'status') || 'Active'; }
export function connectorTechnicalPlatformId(connector: AnyRecord) { return readValue(connector, 'technicalPlatformId'); }
export function connectorTechnicalConnectionName(connector: AnyRecord) {
  return readValue(connector, 'technicalConnectionName', 'technicalConnectionCode') || 'Conexión técnica no disponible';
}

export function connectorMatches(connector: AnyRecord, value: string) {
  const target = String(value ?? '').trim().toLowerCase();
  if (!target) return false;
  return ['id', 'code'].some((key) => String(connector[key] ?? '').trim().toLowerCase() === target);
}

export function connectorMode(connector: AnyRecord): ConnectorMode {
  const config = parseConfig(readValue(connector, 'operationalConfigurationJson', 'configurationJson', 'configuration'));
  return String(config.mode ?? connector.environment ?? '').toLowerCase().includes('qa') ? 'QA' : 'Production';
}

export function modeLabel(mode: ConnectorMode) { return mode === 'QA' ? 'Validación / QA' : 'Producción'; }
export function normalize(value: unknown) { return String(value ?? '').replace(/[^a-zA-Z0-9]/g, '').toLowerCase(); }

export function normalizeKind(value: string): ConnectorKind {
  const normalized = normalize(value);
  if (normalized === 'testdata') return 'TestData';
  if (normalized === 'oracledatabase' || normalized === 'oracle') return 'OracleDatabase';
  if (normalized === 'postgresql' || normalized === 'postgres') return 'PostgreSql';
  if (normalized === 'mysql') return 'MySql';
  if (normalized === 'db2') return 'Db2';
  if (normalized === 'saphr') return 'SapHr';
  if (normalized === 'sapsuccessfactors' || normalized === 'successfactors') return 'SapSuccessFactors';
  if (normalized === 'saphana') return 'SapHana';
  if (normalized === 'bantotaladapter' || normalized === 'bantotal') return 'BantotalAdapter';
  if (normalized === 'genericdatabase') return 'GenericDatabase';
  if (normalized.includes('sql')) return 'SqlServer';
  if (normalized.includes('powershell')) return 'PowerShell';
  if (normalized.includes('commandline') || normalized.includes('lineadecomandos')) return 'CommandLine';
  if (normalized.includes('sap')) return 'SapRoles';
  if (normalized.includes('as400') || normalized.includes('ibmi') || normalized.includes('ibmiseries')) return 'AS400Adapter';
  if (normalized.includes('rest')) return 'GenericRestApi';
  if (normalized.includes('file') || normalized.includes('archivo')) return 'GenericFile';
  if (normalized.includes('odbc')) return 'GenericOdbc';
  return 'ActiveDirectoryLdap';
}

export function inferConnectorType(connector: AnyRecord): ConnectorKind {
  const declared = readValue(connector, 'type');
  return normalizeKind(declared);
}

export function typeLabel(type: string, catalog: CatalogItem[]) {
  return catalog.find((item) => normalize(item.type) === normalize(type))?.label ?? (type || '-');
}

export function iconFor(type: string) {
  const kind = normalizeKind(type);
  if (kind === 'SqlServer' || kind === 'OracleDatabase' || kind === 'PostgreSql' || kind === 'MySql' || kind === 'Db2' || kind === 'GenericDatabase' || kind === 'GenericOdbc') return 'DB';
  if (kind === 'PowerShell') return 'PS';
  if (kind === 'CommandLine') return 'CMD';
  if (kind === 'SapRoles') return 'SAP';
  if (kind === 'AS400Adapter') return 'AS4';
  if (kind === 'ActiveDirectoryLdap') return 'AD';
  return 'CN';
}

export function dedupeConnectors(items: Connector[]) {
  const byKey = new Map<string, Connector>();
  for (const item of items) {
    if (String(item.status ?? '').toLowerCase() === 'deleted' || item.isDeleted === true) continue;
    const key = (connectorCode(item) !== '-'
      ? connectorCode(item)
      : `${connectorName(item)}|${inferConnectorType(item)}|${connectorTechnicalPlatformId(item)}`).toUpperCase();
    if (!byKey.has(key)) byKey.set(key, item);
  }
  return Array.from(byKey.values()).sort((a, b) => connectorName(a).localeCompare(connectorName(b)));
}

export function defaultsForType(form: ConnectorForm, type: ConnectorKind): ConnectorForm {
  return {
    ...emptyForm,
    ...form,
    type,
    accountSource: type === 'ActiveDirectoryLdap' ? 'Native'
      : type === 'PowerShell' || type === 'CommandLine' || type === 'GenericOdbc' ? 'Custom' : form.accountSource,
    operationConfigurations: [],
  };
}

export function formFromConnector(connector: Connector): ConnectorForm {
  const config: AnyRecord = connector.configuration && typeof connector.configuration === 'object'
    ? connector.configuration as AnyRecord : parseConfig(readValue(connector, 'operationalConfigurationJson', 'configurationJson', 'configuration'));
  const kind = inferConnectorType(connector);
  const readOnlyMode = String(connector.readOnlyMode ?? 'true').toLowerCase() !== 'false';
  return defaultsForType({
    ...emptyForm,
    id: connectorId(connector),
    technicalOwnerPersonId: connector.technicalOwnerPersonId ?? '',
    technicalOwnerPersonName: connector.technicalOwnerPersonName ?? '',
    code: connectorCode(connector) === '-' ? '' : connectorCode(connector),
    name: connectorName(connector),
    technicalConnectionId: readValue(connector, 'technicalConnectionId'),
    type: kind,
    technicalPlatformId: connectorTechnicalPlatformId(connector),
    status: connectorStatus(connector),
    mode: config.mode === 'QA' ? 'QA' : 'Production',
    readOnlyMode,
    supportsRemediation: !readOnlyMode && String(connector.supportsRemediation ?? 'false').toLowerCase() !== 'false',
    applicationCode: String(config.applicationCode ?? ''),
    baseDn: String(config.baseDn ?? config.searchBaseDn ?? ''),
    accessQuery: String(config.accessQuery ?? ''),
    scopedAccessQuery: String(config.scopedAccessQuery ?? ''),
    inventoryMode: config.accountSource === 'Custom' || String(config.accessQuery ?? '').trim() ? 'Custom' : 'Standard',
    mechanisms: Array.isArray(config.mechanisms) ? (config.mechanisms as ConnectorForm['mechanisms']).map(mechanism => ({
      ...mechanism,
      operations: mechanism.operations ?? [],
      minimumAccessReference: mechanism.minimumAccessReference ?? '',
      statusColumn: mechanism.statusColumn?.trim() ? mechanism.statusColumn : '',
      activeValue: mechanism.statusColumn?.trim() ? mechanism.activeValue : '',
      revokedValue: mechanism.statusColumn?.trim() ? mechanism.revokedValue : '',
      accessQuery: String(mechanism.accessQuery ?? ''),
      scopedAccessQuery: String(mechanism.scopedAccessQuery ?? ''),
      inventoryMode: String(mechanism.accessQuery ?? '').trim() ? 'Custom' : 'Standard',
    })) : [],
    accountSource: config.accountSource === 'SqlTable' || config.accountSource === 'Custom' ? config.accountSource : 'Native',
    externalAccountIdType: String(config.externalAccountIdType ?? 'ExternalId'),
    lookupByExternalIdCommandTemplate: String(config.lookupByExternalIdCommandTemplate ?? ''),
    lookupByNameCommandTemplate: String(config.lookupByNameCommandTemplate ?? ''),
    accountTableSchema: String(config.accountTableSchema ?? 'dbo'),
    accountTable: String(config.accountTable ?? ''),
    accountIdColumn: String(config.accountIdColumn ?? 'Id'),
    accountNameColumn: String(config.accountNameColumn ?? 'UserName'),
    accountNamePolicyMode: config.accountNamePolicyMode === 'Custom' || config.accountNamePolicyMode === 'Disabled' ? config.accountNamePolicyMode : 'Global',
    recipientRetentionMode: readRecipientRetentionMode(connector),
    accountNamePolicyExpression: String(config.accountNamePolicyExpression ?? ''),
    accountNamePolicyCaseSensitive: String(config.accountNamePolicyCaseSensitive ?? 'false').toLowerCase() === 'true',
    accountEnumerationQuery: String(config.accountEnumerationQuery ?? ''),
    description: readValue(connector, 'description'),
  }, kind);
}

export function buildPayload(form: ConnectorForm) {
  const operationalConfiguration = {
    ...(form.type === 'ActiveDirectoryLdap' ? {
      baseDn: form.baseDn.trim(),
      userFilter: '(&(objectCategory=person)(objectClass=user))',
    } : {}),
    mode: form.mode,
    applicationCode: form.applicationCode,
    accessQuery: ['SqlServer', 'GenericOdbc'].includes(form.type) ? '' : form.accessQuery,
    scopedAccessQuery: ['SqlServer', 'GenericOdbc'].includes(form.type) ? '' : form.scopedAccessQuery,
    mechanisms: orderConnectorMechanisms(form.mechanisms).map(({ inventoryMode, ...mechanism }) => {
      const customInventory = inventoryMode === 'Custom'
        || ['SqlServer', 'GenericOdbc'].includes(form.type) && !canGenerateSqlInventory(form.accountSource, mechanism.kind);
      return {

        ...mechanism,
        minimumAccessReference: mechanism.minimumAccessReference?.trim() ?? '',
        statusColumn: mechanism.statusColumn.trim() ? mechanism.statusColumn : '',
        activeValue: mechanism.statusColumn.trim() ? mechanism.activeValue : '',
        revokedValue: mechanism.statusColumn.trim() ? mechanism.revokedValue : '',
        accessQuery: customInventory ? mechanism.accessQuery : '',
        scopedAccessQuery: customInventory ? mechanism.scopedAccessQuery : '',
      };
    }),
    accountNamePolicyMode: form.accountNamePolicyMode,
    recipientRetentionMode: form.recipientRetentionMode,
    accountNamePolicyExpression: form.accountNamePolicyExpression,
    accountNamePolicyCaseSensitive: form.accountNamePolicyCaseSensitive,
    accountEnumerationQuery: form.accountEnumerationQuery,
    accountSource: form.accountSource,
    externalAccountIdType: form.type === 'SqlServer' ? 'ExternalId'
      : form.accountSource === 'Custom' ? form.externalAccountIdType.trim() || 'ExternalId' : 'ExternalId',
    lookupByExternalIdCommandTemplate: form.accountSource === 'Custom' ? form.lookupByExternalIdCommandTemplate : '',
    lookupByNameCommandTemplate: form.accountSource === 'Custom' ? form.lookupByNameCommandTemplate : '',
    accountTableSchema: form.accountSource === 'SqlTable' ? form.accountTableSchema : 'dbo',
    accountTable: form.accountSource === 'SqlTable' ? form.accountTable : '',
    accountIdColumn: form.accountSource === 'SqlTable' ? form.accountIdColumn : 'Id',
    accountNameColumn: form.accountSource === 'SqlTable' ? form.accountNameColumn : 'UserName',
  };
  return {
    code: form.code,
    name: form.name,
    technicalConnectionId: form.technicalConnectionId,
    technicalOwnerPersonId: form.technicalOwnerPersonId || null,
    status: form.status,
    description: form.description,
    readOnlyMode: form.readOnlyMode,
    supportsRemediation: !form.readOnlyMode && form.supportsRemediation,
    operationalConfigurationJson: JSON.stringify(operationalConfiguration),
  };
}

export function connectionTitle(type: ConnectorKind | '') {
  return type ? `Operación ${typeLabel(type, [])}` : 'Configuración operativa';
}

export function connectionDescription(_type: ConnectorKind | '') {
  return 'Consultas, mapeos y comandos del Conector. El acceso técnico se administra por separado.';
}
