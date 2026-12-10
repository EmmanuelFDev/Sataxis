import type { AnyRecord } from '../../utils/display';
import { normalizeKind, parseConfig, readValue } from './connectorModel';
import type { ConnectorKind, TechnicalConnection, TechnicalConnectionForm } from './connectorTypes';

const structuredKeys = [
  'host', 'ldapServer', 'port', 'domainDns', 'domainNetbios', 'domain', 'baseDn', 'userFilter', 'useSsl',
  'ldapAuthentication', 'authenticationType', 'authType', 'sqlServer', 'sqlServerName', 'serverName',
  'sqlDatabase', 'sqlDatabaseName', 'databaseName', 'sqlSchema', 'sqlTable', 'sqlRoleTable', 'tableName',
  'roleTableName', 'sqlUserColumn', 'userColumn', 'sqlRoleColumn', 'roleColumn', 'sqlApplicationColumn',
  'applicationColumn', 'sqlStatusColumn', 'statusColumn', 'sqlIntegratedSecurity', 'integratedSecurity',
  'sqlEncrypt', 'sqlTrustServerCertificate', 'trustServerCertificate', 'connectionString',
  'sqlConnectionString', 'odbcConnectionString', 'as400Dsn', 'dsn', 'destination', 'sapDestination',
  'client', 'mandante', 'systemNumber', 'language', 'sapLanguage', 'library', 'as400Library', 'endpoint',
  'sapConnectionMode', 'sapMessageServer', 'sapMessageServerService', 'sapSystemId', 'sapLogonGroup',
  'restAuthentication', 'accessToken', 'token', 'apiKey', 'apiKeyHeader', 'requestTimeoutSeconds',
  'timeoutSeconds', 'credentialSource', 'username', 'bindUser', 'user', 'password', 'bindPassword', 'pamEndpoint',
];
const legacyOdbcDestinationKeys = ['odbcConnectionMode', 'odbcDsn', 'odbcDriver', 'odbcServer', 'odbcPort', 'odbcDatabase'];

function text(config: AnyRecord, key: string, ...aliases: string[]) {
  for (const candidate of [key, ...aliases]) {
    const value = config[candidate];
    if (value !== undefined && value !== null) return String(value);
  }
  return '';
}

function flag(config: AnyRecord, fallback: boolean, ...keys: string[]) {
  const value = text(config, keys[0], ...keys.slice(1));
  return value ? value.toLowerCase() === 'true' : fallback;
}

export const emptyTechnicalConnectionForm: TechnicalConnectionForm = {
  operationReason: '',
  id: '', code: '', name: '', type: 'ActiveDirectoryLdap', technicalPlatformId: '', status: 'Active', description: '', configurationJson: '{}',
  host: '', port: '389', domainDns: '', domainNetbios: '', useSsl: false, ldapAuthentication: 'Negotiate',
  sqlServer: '', sqlDatabase: '', sqlIntegratedSecurity: true, sqlEncrypt: true, sqlTrustServerCertificate: false, connectionString: '',
  odbcDestinationConfigured: false, odbcPasswordConfigured: false,
  sapDestination: '', sapConnectionMode: 'Direct', sapMessageServer: '', sapMessageServerService: '', sapSystemId: '', sapLogonGroup: '',
  sapClient: '', sapSystemNumber: '', sapLanguage: 'ES', as400Library: '', as400Dsn: '', restAuthentication: 'None', accessToken: '', apiKey: '', apiKeyHeader: 'X-API-Key', requestTimeoutSeconds: '30',
  credentialSource: 'Manual', username: '', password: '', pamEndpoint: '',
};

export function defaultsForTechnicalConnectionType(form: TechnicalConnectionForm, type: ConnectorKind): TechnicalConnectionForm {
  const next = { ...emptyTechnicalConnectionForm, ...form, type };
  if (type === 'ActiveDirectoryLdap') return { ...next, port: '389', ldapAuthentication: 'Negotiate' };
  if (type === 'SapRoles') return { ...next, sapLanguage: 'ES' };
  if (type === 'GenericOdbc' && form.type !== type) return {
    ...next, odbcDestinationConfigured: false, odbcPasswordConfigured: false,
    connectionString: '', username: '', password: '',
  };
  if (type === 'AS400Adapter') return { ...next, port: '446', as400Library: 'CORELIB' };
  return next;
}

export function formFromTechnicalConnection(connection: TechnicalConnection): TechnicalConnectionForm {
  if (!connection.configuration || Array.isArray(connection.configuration) || typeof connection.configuration !== 'object')
    throw new Error('La Conexión Técnica no contiene su configuración editable. Actualice el listado e intente nuevamente.');
  const configurationJson = JSON.stringify(connection.configuration);
  const config = parseConfig(configurationJson);
  const declaredType = readValue(connection, 'type') || 'ActiveDirectoryLdap';
  const type = declaredType as ConnectorKind;
  const kind = normalizeKind(declaredType);
  const odbcSecretKeys = kind === 'GenericOdbc' ? connection.secretState?.keys?.map(key => key.toLowerCase()) ?? [] : [];
  const configuredAuthentication = text(config, 'ldapAuthentication', 'authenticationType', 'authType') || 'Negotiate';
  const ldapAuthentication = (['Negotiate', 'Kerberos', 'Ntlm', 'Basic', 'Anonymous'].includes(configuredAuthentication)
    ? configuredAuthentication
    : 'Negotiate') as TechnicalConnectionForm['ldapAuthentication'];
  const configuredRestAuthentication = text(config, 'restAuthentication') || 'None';
  const restAuthentication = (['None', 'Basic', 'Bearer', 'ApiKey'].includes(configuredRestAuthentication)
    ? configuredRestAuthentication
    : 'None') as TechnicalConnectionForm['restAuthentication'];
  return {
    ...emptyTechnicalConnectionForm,
    id: readValue(connection, 'id'),
    code: readValue(connection, 'code'),
    name: readValue(connection, 'name'),
    type,
    technicalPlatformId: readValue(connection, 'technicalPlatformId'),
    status: readValue(connection, 'status') || 'Active',
    description: readValue(connection, 'description'),
    configurationJson,
    host: text(config, 'host', 'ldapServer', 'endpoint'),
    port: text(config, 'port', 'systemNumber') || (kind === 'ActiveDirectoryLdap' ? '389' : kind === 'AS400Adapter' ? '446' : ''),
    domainDns: text(config, 'domainDns'),
    domainNetbios: text(config, 'domainNetbios', 'domain'),
    useSsl: flag(config, false, 'useSsl'),
    ldapAuthentication,
    sqlServer: text(config, 'sqlServer', 'sqlServerName', 'serverName'),
    sqlDatabase: text(config, 'sqlDatabase', 'sqlDatabaseName', 'databaseName'),
    sqlIntegratedSecurity: flag(config, true, 'sqlIntegratedSecurity', 'integratedSecurity'),
    sqlEncrypt: flag(config, false, 'sqlEncrypt'),
    sqlTrustServerCertificate: flag(config, true, 'sqlTrustServerCertificate', 'trustServerCertificate'),
    odbcDestinationConfigured: kind === 'GenericOdbc'
      && (config.odbcConnectionMode === 'Fields' || odbcSecretKeys.includes('odbcconnectionstring')),
    odbcPasswordConfigured: odbcSecretKeys.includes('password'),
    connectionString: kind === 'GenericOdbc' ? '' : text(config, 'connectionString', 'sqlConnectionString', 'odbcConnectionString', 'dsn'),
    sapDestination: text(config, 'destination', 'sapDestination', 'host'),
    sapConnectionMode: text(config, 'sapConnectionMode').trim() === 'LoadBalanced' ? 'LoadBalanced' : 'Direct',
    sapMessageServer: text(config, 'sapMessageServer'),
    sapMessageServerService: text(config, 'sapMessageServerService'),
    sapSystemId: text(config, 'sapSystemId'),
    sapLogonGroup: text(config, 'sapLogonGroup'),
    sapClient: text(config, 'client', 'mandante'),
    sapSystemNumber: text(config, 'systemNumber', 'port'),
    sapLanguage: text(config, 'language', 'sapLanguage') || 'ES',
    as400Library: text(config, 'library', 'as400Library') || (kind === 'AS400Adapter' ? 'CORELIB' : ''),
    as400Dsn: text(config, 'as400Dsn', 'dsn', 'odbcConnectionString'),
    restAuthentication,
    accessToken: '',
    apiKey: '',
    apiKeyHeader: text(config, 'apiKeyHeader') || 'X-API-Key',
    requestTimeoutSeconds: text(config, 'requestTimeoutSeconds', 'timeoutSeconds') || '30',
    credentialSource: text(config, 'credentialSource') === 'PamWebService' ? 'PamWebService' : 'Manual',
    username: text(config, 'username', 'bindUser', 'user'),
    password: '',
    pamEndpoint: text(config, 'pamEndpoint'),
  };
}

export function buildTechnicalConnectionPayload(form: TechnicalConnectionForm) {
  const config = parseConfig(form.configurationJson);
  for (const key of structuredKeys) delete config[key];
  const kind = normalizeKind(form.type);
  const hasNewOdbcChain = kind === 'GenericOdbc' && Boolean(form.connectionString.trim());
  const replacesLegacyOdbcDestination = hasNewOdbcChain && config.odbcConnectionMode === 'Fields';
  // Un destino guardado por campos se conserva hasta que se ingresa una cadena manual.
  if (kind !== 'GenericOdbc' || !form.id || hasNewOdbcChain || config.odbcConnectionMode !== 'Fields') {
    for (const key of legacyOdbcDestinationKeys) delete config[key];
  }
  // Las cadenas nuevas determinan sus credenciales por las variables que declaran.
  if (kind !== 'GenericOdbc' || !form.id || hasNewOdbcChain) delete config.odbcAuthentication;

  if (kind === 'ActiveDirectoryLdap') {
    const prefersDnsDomain = form.ldapAuthentication === 'Negotiate' || form.ldapAuthentication === 'Kerberos';
    const domain = prefersDnsDomain
      ? form.domainDns || form.domainNetbios
      : form.domainNetbios || form.domainDns;
    Object.assign(config, {
      host: form.host,
      ldapServer: form.host,
      port: form.port,
      domainDns: form.domainDns,
      domainNetbios: form.domainNetbios,
      domain,
      useSsl: form.useSsl,
      ldapAuthentication: form.ldapAuthentication,
      timeoutSeconds: form.requestTimeoutSeconds,
    });
  }
  else if (kind === 'SqlServer') Object.assign(config, { sqlServer: form.sqlServer, sqlDatabase: form.sqlDatabase, sqlIntegratedSecurity: form.sqlIntegratedSecurity, sqlEncrypt: form.sqlEncrypt, sqlTrustServerCertificate: form.sqlTrustServerCertificate });
  else if (kind === 'GenericOdbc') {
    if (hasNewOdbcChain) config.odbcConnectionString = form.connectionString;
    if (replacesLegacyOdbcDestination) config.odbcConnectionMode = 'ConnectionString';
    if (form.username.trim()) config.username = form.username.trim();
    if (form.password) config.password = form.password;
  }
  else if (kind === 'SapRoles' || kind === 'SapHana') {
    Object.assign(config, { sapConnectionMode: form.sapConnectionMode, client: form.sapClient.trim(), language: form.sapLanguage.trim().toUpperCase() });
    if (form.sapConnectionMode === 'Direct') Object.assign(config, { host: form.sapDestination.trim(), systemNumber: form.sapSystemNumber.trim() });
    else {
      Object.assign(config, { sapMessageServer: form.sapMessageServer.trim(), sapSystemId: form.sapSystemId.trim().toUpperCase(), sapLogonGroup: form.sapLogonGroup.trim() });
      if (form.sapMessageServerService.trim()) config.sapMessageServerService = form.sapMessageServerService.trim();
    }
  }
  else if (kind === 'AS400Adapter') Object.assign(config, { host: form.host, port: form.port, library: form.as400Library, as400Library: form.as400Library });
  else if (kind === 'GenericRestApi') Object.assign(config, { endpoint: form.host, host: form.host, restAuthentication: form.restAuthentication, apiKeyHeader: form.apiKeyHeader, requestTimeoutSeconds: form.requestTimeoutSeconds });
  else Object.assign(config, { host: form.host });

  if (kind !== 'GenericOdbc' && form.connectionString) config.connectionString = form.connectionString;
  if (form.as400Dsn) config.as400Dsn = form.as400Dsn;
  if (form.accessToken) config.accessToken = form.accessToken;
  if (form.apiKey) config.apiKey = form.apiKey;
  if (kind !== 'GenericOdbc' && (kind !== 'ActiveDirectoryLdap' || form.ldapAuthentication !== 'Anonymous')) {
    config.credentialSource = form.credentialSource;
    if (form.username) config.username = form.username;
    if (form.password) config.password = form.password;
    if (form.credentialSource === 'PamWebService' && form.pamEndpoint) config.pamEndpoint = form.pamEndpoint;
  }

  return {
    code: form.code,
    name: form.name,
    type: form.type,
    technicalPlatformId: form.technicalPlatformId,
    status: form.status,
    description: form.description,
    configurationJson: JSON.stringify(config),
  };
}
