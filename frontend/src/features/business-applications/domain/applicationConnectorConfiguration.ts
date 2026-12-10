import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';

export interface ApplicationIdentifierConfiguration {
  column: string;
  type: 'Text' | 'Int32' | 'Int64';
}

export type ApplicationConnectorLink = {
  id: string;
  businessApplicationId: string;
  connectorId: string;
  rowVersion: string;
  configurationRowVersion: string;
  externalApplicationIdentifier: string;
  hasTechnicalAccesses: boolean;
  deletionPending: boolean;
  deletionTaskId?: string | null;
  governedOperations: GovernedOperationSummary[];
}

export type ApplicationConnectorCatalogItem = {
  id: string;
  code: string;
  name: string;
  type: string;
  status: string;
  description: string;
  technicalPlatformId: string | null;
  technicalConnectionName: string;
  applicationIdentifierConfiguration: ApplicationIdentifierConfiguration | null;
}

export interface ApplicationConnectorConfigurationDraft {
  connectorId: string;
  externalApplicationIdentifier: string;
  rowVersion: string | null;
  originalIdentifier: string;
}

export function normalizeApplicationIdentifier(value: string, type: ApplicationIdentifierConfiguration['type']): string {
  const text = value.trim();
  if (text.length > 128) throw new Error('El identificador externo admite hasta 128 caracteres.');
  if (!text || type === 'Text') return text;
  if (!/^[+-]?\d+$/.test(text)) throw new Error('Ingrese un número entero.');
  const number = BigInt(text);
  const minimum = type === 'Int32' ? -2147483648n : -9223372036854775808n;
  const maximum = type === 'Int32' ? 2147483647n : 9223372036854775807n;
  if (number < minimum || number > maximum) throw new Error('El número está fuera del rango del tipo configurado.');
  return number.toString();
}
