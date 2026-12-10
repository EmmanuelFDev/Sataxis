import { buildPartialUpdate } from '@/shared/api/partialUpdate';
import isEqual from 'lodash.isequal';
import { buildTechnicalConnectionPayload } from './technicalConnectionModel';
import type { TechnicalConnectionForm } from './connectorTypes';

const credentialKeys = new Set(['password', 'bindPassword', 'credentialPassword', 'clientSecret', 'secret', 'token', 'accessToken', 'refreshToken', 'apiKey', 'authorization', 'connectionString', 'sqlConnectionString', 'odbcConnectionString', 'as400Dsn', 'dsn', 'pwd', 'passwd', 'privateKey', 'accessKey']);

// Alias admitidos por el lector del formulario. Retirarlos sólo si cambia su opción o la tecnología.
const optionAliases = [
  ['ldapAuthentication', 'authenticationType', 'authType'],
  ['sqlServer', 'sqlServerName', 'serverName'],
  ['sqlDatabase', 'sqlDatabaseName', 'databaseName'],
  ['sqlIntegratedSecurity', 'integratedSecurity'],
  ['sqlTrustServerCertificate', 'trustServerCertificate'],
  ['host', 'destination', 'sapDestination'], ['client', 'mandante'], ['language', 'sapLanguage'],
  ['username', 'bindUser', 'user'],
] as const;

export function projectTechnicalConnectionUpdate(form: TechnicalConnectionForm) {
  const { configurationJson, ...fields } = buildTechnicalConnectionPayload(form);
  const configuration = JSON.parse(configurationJson) as Record<string, unknown>;
  for (const key of Object.keys(configuration)) if (credentialKeys.has(key)) delete configuration[key];
  return { ...fields, code: fields.code.trim(), name: fields.name.trim(), configuration };
}

export function buildTechnicalConnectionEdits(before: TechnicalConnectionForm, after: TechnicalConnectionForm, rowVersion: string | undefined) {
  const configuration = JSON.parse(buildTechnicalConnectionPayload(after).configurationJson) as Record<string, unknown>;
  const credentials: Record<string, string> = {};
  for (const [key, value] of Object.entries(configuration)) if (credentialKeys.has(key)) {
    if (typeof value !== 'string' || !value.trim() || /^\[(CONFIGURED|REDACTED)\]$/i.test(value) || /^[*•]+$/.test(value))
      throw new Error('Una credencial nueva debe tener un valor explícito válido.');
    credentials[key] = value;
  }
  const original = projectTechnicalConnectionUpdate(before);
  const proposed = projectTechnicalConnectionUpdate(after);
  // Con fusión parcial, quitar una clave del objeto ya no pide borrarla: se envía null explícito.
  for (const key of Object.keys(original.configuration))
    if (!(key in proposed.configuration)) proposed.configuration[key] = null;
  const stored = JSON.parse(before.configurationJson) as Record<string, unknown>;
  for (const [field, ...aliases] of optionAliases)
    if (before.type !== after.type || !isEqual(original.configuration[field], proposed.configuration[field]))
      for (const alias of aliases)
        if (Object.hasOwn(stored, alias) && !Object.hasOwn(proposed.configuration, alias)) proposed.configuration[alias] = null;
  return { patch: buildPartialUpdate(original, proposed, rowVersion, after.operationReason), credentials };
}
