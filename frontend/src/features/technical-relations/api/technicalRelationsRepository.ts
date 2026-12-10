import { z } from 'zod';
import { accountRecipientSelectionLabel } from '@/shared/domain/accountRecipientSelection';
import { api, type PagedResult } from '@/services/api';
import type { TemporalRelationBucket } from '@/shared/domain/temporalRelationBucket';
import type { EntityId } from '@/shared/entityId';
import type { EntityListNavigationKind } from '@/shared/navigation/entityListNavigation';

export type TechnicalRelationKind =
  | 'platform-connections'
  | 'platform-connectors'
  | 'platform-applications'
  | 'platform-accounts'
  | 'application-accounts'
  | 'application-identities'
  | 'connection-connectors'
  | 'connection-applications'
  | 'connection-accounts'
  | 'connector-applications'
  | 'connector-roles'
  | 'connector-permissions'
  | 'connector-accounts'
  | 'role-included-in'
  | 'role-labor-roles'
  | 'role-agile-configurations'
  | 'role-identities-accounts'
  | 'permission-labor-roles'
  | 'permission-agile-configurations'
  | 'permission-identities-accounts';

export interface TechnicalRelationItem {
  id: string;
  name: string;
  secondaryText: string;
  category: string;
  badge?: string;
  badgeVariant?: 'gray' | 'green' | 'blue' | 'red' | 'yellow';
  navigationTarget?: { kind: EntityListNavigationKind; id: string };
}

const publicEntitySchema = z.object({
  id: z.string(),
  code: z.string().default(''),
  name: z.string().default(''),
  status: z.string().default(''),
  criticality: z.string().optional().default(''),
});

const personSchema = z.object({
  id: z.string(),
  employeeNumber: z.string().default(''),
  firstName: z.string().default(''),
  lastName: z.string().default(''),
  email: z.string().default(''),
});

const accountSchema = z.object({
  id: z.string(),
  username: z.string().default(''),
  domain: z.string().nullish().transform(value => value ?? ''),
  status: z.string().default(''),
  accountType: z.string().default(''),
  person: personSchema.nullish(),
});

const connectionSchema = publicEntitySchema.extend({
  type: z.string().default(''),
});

const accountRecipientSummarySchema = z.object({
  person: personSchema.nullish(),
  businessApplicationConnector: z.object({
    businessApplication: publicEntitySchema.nullish(),
  }).nullish(),
});

const accountConnectionSchema = z.object({
  accountId: z.string(),
  technicalConnectionId: z.string(),
  connectorId: z.string(),
  externalAccountId: z.string().nullish().transform(value => value ?? ''),
  externalScope: z.string().nullish().transform(value => value ?? ''),
  observedAccountName: z.string().nullish().transform(value => value ?? ''),
  observedStatus: z.string().nullish().transform(value => value ?? ''),
  resolutionStatus: z.string().default(''),
  account: accountSchema.nullish(),
  technicalConnection: connectionSchema.nullish(),
  connector: publicEntitySchema.nullish(),
  accountRecipients: z.array(accountRecipientSummarySchema).default([]),
});

const recipientSchema = z.object({
  personId: z.string(),
  selectionSource: z.string().default(''),
  status: z.string().default(''),
  person: personSchema.nullish(),
  accountTechnicalConnection: accountConnectionSchema.nullish(),
});

const roleCompositionSchema = z.object({
  receivingTechnicalRoleId: z.string(),
  contributingTechnicalRoleId: z.string(),
  relationKind: z.string().default(''),
  receivingTechnicalRole: publicEntitySchema.nullish(),
});

const laborRoleRequirementSchema = z.object({
  laborRoleId: z.string(),
  laborRole: publicEntitySchema.nullish(),
});

const agileStructureSchema = z.object({
  id: z.string(),
  structureType: z.string().default(''),
  status: z.string().default(''),
  validFrom: z.string().nullish(),
  validTo: z.string().nullish(),
  agileRole: publicEntitySchema.nullish(),
  tribe: publicEntitySchema.nullish(),
  squad: publicEntitySchema.nullish(),
  guild: publicEntitySchema.nullish(),
  chapter: publicEntitySchema.nullish(),
});

const agileRoleLinkSchema = z.object({
  agileStructureRoleConfigurationId: z.string(),
  agileStructureRoleConfiguration: agileStructureSchema.nullish(),
});

const accessAssignmentSchema = z.object({
  id: z.string(),
  accountId: z.string(),
  sourceSummary: z.string().default(''),
  desiredState: z.string().default(''),
  observedState: z.string().default(''),
  account: accountSchema.nullish(),
});

const paginationSchema = z.object({
  page: z.number().optional(),
  size: z.number().optional(),
  recordCount: z.number().nullish(),
}).optional();

const PERSON_FIELDS = ['Id', 'EmployeeNumber', 'FirstName', 'LastName', 'Email'];
const REFERENCE_FIELDS = ['Id', 'Code', 'Name', 'Status'];
const ACCOUNT_FIELDS = ['Id', 'Username', 'Domain', 'Status', 'AccountType',
  ...PERSON_FIELDS.map(field => `Person.${field}`)];
const ACCOUNT_CONNECTION_FIELDS = [
  'AccountId', 'TechnicalConnectionId', 'ConnectorId', 'ExternalAccountId', 'ExternalScope',
  'ObservedAccountName', 'ObservedStatus', 'ResolutionStatus',
  ...ACCOUNT_FIELDS.map(field => `Account.${field}`),
  ...REFERENCE_FIELDS.map(field => `Connector.${field}`),
  ...REFERENCE_FIELDS.map(field => `TechnicalConnection.${field}`), 'TechnicalConnection.Type',
  'AccountRecipients.BusinessApplicationConnector.BusinessApplication.Id',
  'AccountRecipients.BusinessApplicationConnector.BusinessApplication.Name',
];

function responseSchema<T extends z.ZodTypeAny>(record: T) {
  return z.object({ records: z.array(record).default([]), paginationInfo: paginationSchema });
}

function page<T>(items: T[], pagination: z.infer<typeof paginationSchema>, requestedPage: number, requestedSize: number): PagedResult<T> {
  return {
    items,
    total: pagination?.recordCount ?? items.length,
    page: pagination?.page ?? requestedPage,
    pageSize: pagination?.size ?? requestedSize,
  };
}

function searchGroup(search: string, fields: string[]) {
  const value = search.trim();
  return value ? [{
    operator: 'OR',
    filters: fields.map(field => ({ field, operator: 'CONTAINS', value })),
    groups: [],
  }] : [];
}

function requestBody(
  parentField: string,
  parentId: EntityId,
  search: string,
  searchFields: string[],
  pageNumber: number,
  pageSize: number,
  orderField: string,
  fields: string[],
  extraFilters: Array<{ field: string; operator: string; value: unknown }> = [],
  extraGroups: Array<{ operator: string; filters: Array<{ field: string; operator: string; value: unknown }>; groups: unknown[] }> = [],
) {
  return {
    filter: {
      operator: 'AND',
      filters: [
        { field: parentField, operator: 'EQUAL', value: String(parentId) },
        ...extraFilters,
      ],
      groups: [
        ...extraGroups,
        ...searchGroup(search, searchFields),
      ],
    },
    pagination: { page: pageNumber, size: pageSize },
    order: [{ field: orderField, direction: 'ASC' }],
    fields,
    getPaginationInfo: true,
  };
}

function statusLabel(value: string) {
  return ({ Active: 'Activo', Inactive: 'Inactivo', Resolved: 'Resuelta', Unresolved: 'Sin resolver' } as Record<string, string>)[value] ?? value;
}

function badgeVariant(value: string): TechnicalRelationItem['badgeVariant'] {
  if (['Active', 'Resolved', 'Present', 'Granted', 'Compliant'].includes(value)) return 'green';
  if (['Inactive', 'Revoked', 'Missing'].includes(value)) return 'gray';
  if (['Failed', 'Error', 'Unresolved'].includes(value)) return 'red';
  return 'blue';
}

function entityItem(
  entity: z.infer<typeof publicEntitySchema>,
  category: string,
  details: string[] = [],
  targetKind?: EntityListNavigationKind,
): TechnicalRelationItem {
  return {
    id: entity.id,
    name: entity.name || entity.code || 'Elemento sin nombre',
    secondaryText: [entity.code, ...details].filter(Boolean).join(' · '),
    category,
    badge: entity.status ? statusLabel(entity.status) : undefined,
    badgeVariant: entity.status ? badgeVariant(entity.status) : undefined,
    navigationTarget: targetKind ? { kind: targetKind, id: entity.id } : undefined,
  };
}

async function listEntities(
  endpoint: string,
  parentField: string,
  parentId: EntityId,
  category: string,
  pageNumber: number,
  pageSize: number,
  search: string,
  searchFields: string[],
  orderField = 'Name',
  targetKind?: EntityListNavigationKind, signal?: AbortSignal
) {
  const response = await api.post<unknown>(endpoint, requestBody(
    parentField, parentId, search, searchFields, pageNumber, pageSize, orderField,
    [...REFERENCE_FIELDS, ...(['technicalRole', 'technicalPermission'].includes(targetKind ?? '') ? ['Criticality'] : [])],
  ), { signal: signal, query: true });
  const parsed = responseSchema(publicEntitySchema).parse(response);
  return page(parsed.records.map(entity => entityItem(
    entity,
    category,
    entity.criticality ? [entity.criticality] : [],
    targetKind,
  )), parsed.paginationInfo, pageNumber, pageSize);
}

async function listAccounts(
  endpoint: string,
  parentField: string,
  parentId: EntityId,
  pageNumber: number,
  pageSize: number,
  search: string, signal?: AbortSignal
) {
  const response = await api.post<unknown>(endpoint, requestBody(
    parentField,
    parentId,
    search,
    ['Username', 'Domain', 'Person.FirstName', 'Person.LastName', 'Person.EmployeeNumber'],
    pageNumber,
    pageSize,
    'Username',
    ACCOUNT_FIELDS,
  ), { signal: signal, query: true });
  const parsed = responseSchema(accountSchema).parse(response);
  return page(parsed.records.map(account => {
    const identityName = account.person
      ? `${account.person.firstName} ${account.person.lastName}`.trim()
      : '';
    return {
      id: account.id,
      name: account.username || 'Cuenta sin nombre',
      secondaryText: [account.domain, identityName && `Identidad: ${identityName}`, account.person?.employeeNumber].filter(Boolean).join(' · '),
      category: 'Cuenta',
      badge: account.status ? statusLabel(account.status) : undefined,
      badgeVariant: account.status ? badgeVariant(account.status) : undefined,
      navigationTarget: { kind: 'account', id: account.id },
    } satisfies TechnicalRelationItem;
  }), parsed.paginationInfo, pageNumber, pageSize);
}

export function mapLinkedAccountRelation(relation: z.infer<typeof accountConnectionSchema>): TechnicalRelationItem {
    const account = relation.account;
    const identity = account?.person ? `${account.person.firstName} ${account.person.lastName}`.trim() : '';
    const applications = [...new Set(relation.accountRecipients
      .map(recipient => recipient.businessApplicationConnector?.businessApplication?.name)
      .filter((name): name is string => Boolean(name)))];
    const applicationSummary = applications.length > 1
      ? `Aplicaciones: ${applications[0]} y ${applications.length - 1} más`
      : applications[0] && `Aplicación: ${applications[0]}`;
    return {
      id: `${relation.accountId}:${relation.connectorId}:${relation.technicalConnectionId}`,
      name: account?.username || relation.observedAccountName || relation.externalAccountId || 'Cuenta sin nombre',
      secondaryText: [
        relation.connector?.name && `Conector: ${relation.connector.name}`,
        relation.technicalConnection?.name && `Conexión: ${relation.technicalConnection.name}`,
        relation.externalAccountId && `ID externo: ${relation.externalAccountId}`,
        applicationSummary,
        identity && `Identidad: ${identity}`,
      ].filter(Boolean).join(' · '),
      category: 'Cuenta vinculada',
      badge: statusLabel(relation.resolutionStatus || relation.observedStatus),
      badgeVariant: badgeVariant(relation.resolutionStatus || relation.observedStatus),
      navigationTarget: { kind: 'account', id: relation.accountId },
    };
}

async function listLinkedAccounts(
  parentField: string,
  parentId: EntityId,
  pageNumber: number,
  pageSize: number,
  search: string, signal?: AbortSignal
) {
  const response = await api.post<unknown>('/api/accounttechnicalconnections/search', requestBody(
    parentField,
    parentId,
    search,
    ['Account.Username', 'Account.Domain', 'Account.Person.FirstName', 'Account.Person.LastName', 'Account.Person.EmployeeNumber', 'Connector.Name', 'ExternalAccountId'],
    pageNumber,
    pageSize,
    'Account.Username',
    ACCOUNT_CONNECTION_FIELDS,
  ), { signal: signal, query: true });
  const parsed = responseSchema(accountConnectionSchema).parse(response);
  return page(parsed.records.map(mapLinkedAccountRelation), parsed.paginationInfo, pageNumber, pageSize);
}

async function listApplicationIdentities(applicationId: EntityId, pageNumber: number, pageSize: number, search: string, signal?: AbortSignal) {
  const response = await api.post<unknown>('/api/applicationconnectoraccountrecipients/search', requestBody(
    'BusinessApplicationConnector.BusinessApplicationId',
    applicationId,
    search,
    ['Person.FirstName', 'Person.LastName', 'Person.EmployeeNumber', 'Person.Email', 'AccountTechnicalConnection.Account.Username', 'AccountTechnicalConnection.Connector.Name'],
    pageNumber,
    pageSize,
    'Person.LastName',
    ['PersonId', 'SelectionSource', 'Status', ...PERSON_FIELDS.map(field => `Person.${field}`),
      ...ACCOUNT_CONNECTION_FIELDS.map(field => `AccountTechnicalConnection.${field}`)],
  ), { signal: signal, query: true });
  const parsed = responseSchema(recipientSchema).parse(response);
  return page(parsed.records.map(relation => {
    const person = relation.person;
    const accountConnection = relation.accountTechnicalConnection;
    const identityName = person ? `${person.firstName} ${person.lastName}`.trim() : '';
    return {
      id: `${relation.personId}:${accountConnection?.accountId ?? 'expected'}:${accountConnection?.connectorId ?? 'connector'}`,
      name: identityName || person?.email || person?.employeeNumber || 'Identidad sin nombre',
      secondaryText: [
        person?.employeeNumber,
        person?.email,
        accountConnection?.account?.username && `Cuenta: ${accountConnection.account.username}`,
        accountConnection?.connector?.name && `Conector: ${accountConnection.connector.name}`,
        relation.selectionSource && `Origen: ${accountRecipientSelectionLabel(relation.selectionSource)}`,
      ].filter(Boolean).join(' · '),
      category: 'Identidad',
      badge: relation.status ? statusLabel(relation.status) : undefined,
      badgeVariant: relation.status ? badgeVariant(relation.status) : undefined,
      navigationTarget: { kind: 'person', id: relation.personId },
    } satisfies TechnicalRelationItem;
  }), parsed.paginationInfo, pageNumber, pageSize);
}

async function listIncludedIn(roleId: EntityId, pageNumber: number, pageSize: number, search: string, signal?: AbortSignal) {
  const response = await api.post<unknown>('/api/technicalrolecompositions/search', requestBody(
    'ContributingTechnicalRoleId', roleId, search,
    ['ReceivingTechnicalRole.Name', 'ReceivingTechnicalRole.Code'], pageNumber, pageSize,
    'ReceivingTechnicalRole.Name', ['ReceivingTechnicalRoleId', 'ContributingTechnicalRoleId',
      ...REFERENCE_FIELDS.map(field => `ReceivingTechnicalRole.${field}`), 'ReceivingTechnicalRole.Criticality'],
  ), { signal: signal, query: true });
  const parsed = responseSchema(roleCompositionSchema).parse(response);
  return page(parsed.records.map(relation => ({
    ...entityItem(relation.receivingTechnicalRole ?? {
      id: relation.receivingTechnicalRoleId, code: '', name: 'Rol técnico sin nombre', status: '', criticality: '',
    }, 'Rol técnico', [relation.relationKind]),
    id: `${relation.receivingTechnicalRoleId}:${relation.contributingTechnicalRoleId}`,
    navigationTarget: { kind: 'technicalRole', id: relation.receivingTechnicalRoleId },
  } satisfies TechnicalRelationItem)), parsed.paginationInfo, pageNumber, pageSize);
}

async function listLaborRoles(endpoint: string, parentField: string, parentId: EntityId, pageNumber: number, pageSize: number, search: string, signal?: AbortSignal) {
  const response = await api.post<unknown>(endpoint, requestBody(
    parentField, parentId, search, ['LaborRole.Name', 'LaborRole.Code'], pageNumber, pageSize,
    'LaborRole.Name', ['LaborRoleId', ...REFERENCE_FIELDS.map(field => `LaborRole.${field}`)],
  ), { signal: signal, query: true });
  const parsed = responseSchema(laborRoleRequirementSchema).parse(response);
  return page(parsed.records.map(relation => entityItem(relation.laborRole ?? {
    id: relation.laborRoleId, code: '', name: 'Rol laboral sin nombre', status: '', criticality: '',
  }, 'Rol laboral', [], 'laborRole')), parsed.paginationInfo, pageNumber, pageSize);
}

function agileStructureName(configuration: z.infer<typeof agileStructureSchema>) {
  const structure = configuration.tribe ?? configuration.squad ?? configuration.guild ?? configuration.chapter;
  return structure?.name || configuration.structureType || 'Estructura sin nombre';
}

function agileConfigurationTemporalFilters(temporalBucket: TemporalRelationBucket | undefined, instant: string) {
  if (!temporalBucket) {
    return { filters: [], groups: [] };
  }
  const prefix = 'AgileStructureRoleConfiguration';
  if (temporalBucket === 'history') {
    return {
      filters: [],
      groups: [{
        operator: 'OR',
        filters: [
          { field: `${prefix}.Status`, operator: 'EQUAL', value: 'Inactive' },
          { field: `${prefix}.Status`, operator: 'EQUAL', value: 'Inactivo' },
          { field: `${prefix}.ValidTo`, operator: 'LESSEQ', value: instant },
        ],
        groups: [],
      }],
    };
  }
  if (temporalBucket === 'scheduled') {
    return {
      filters: [
        { field: `${prefix}.Status`, operator: 'NOTEQUAL', value: 'Inactive' },
        { field: `${prefix}.Status`, operator: 'NOTEQUAL', value: 'Inactivo' },
        { field: `${prefix}.ValidFrom`, operator: 'GREATER', value: instant },
      ],
      groups: [{
        operator: 'OR',
        filters: [
          { field: `${prefix}.ValidTo`, operator: 'EQUAL', value: null },
          { field: `${prefix}.ValidTo`, operator: 'GREATER', value: instant },
        ],
        groups: [],
      }],
    };
  }
  return {
    filters: [
      { field: `${prefix}.Status`, operator: 'NOTEQUAL', value: 'Inactive' },
      { field: `${prefix}.Status`, operator: 'NOTEQUAL', value: 'Inactivo' },
    ],
    groups: [
      {
        operator: 'OR',
        filters: [
          { field: `${prefix}.ValidFrom`, operator: 'EQUAL', value: null },
          { field: `${prefix}.ValidFrom`, operator: 'LESSEQ', value: instant },
        ],
        groups: [],
      },
      {
        operator: 'OR',
        filters: [
          { field: `${prefix}.ValidTo`, operator: 'EQUAL', value: null },
          { field: `${prefix}.ValidTo`, operator: 'GREATER', value: instant },
        ],
        groups: [],
      },
    ],
  };
}

async function listAgileConfigurations(
  endpoint: string,
  parentField: string,
  parentId: EntityId,
  pageNumber: number,
  pageSize: number,
  search: string,
  temporalBucket?: TemporalRelationBucket, signal?: AbortSignal
) {
  const temporal = agileConfigurationTemporalFilters(temporalBucket, new Date().toISOString());
  const response = await api.post<unknown>(endpoint, requestBody(
    parentField, parentId, search,
    ['AgileStructureRoleConfiguration.AgileRole.Name', 'AgileStructureRoleConfiguration.AgileRole.Code', 'AgileStructureRoleConfiguration.Tribe.Name', 'AgileStructureRoleConfiguration.Squad.Name', 'AgileStructureRoleConfiguration.Guild.Name', 'AgileStructureRoleConfiguration.Chapter.Name'],
    pageNumber, pageSize, 'AgileStructureRoleConfiguration.AgileRole.Name',
    ['AgileStructureRoleConfigurationId',
      ...['Id', 'StructureType', 'Status', 'ValidFrom', 'ValidTo'].map(field => `AgileStructureRoleConfiguration.${field}`),
      ...['AgileRole', 'Tribe', 'Squad', 'Guild', 'Chapter'].flatMap(reference =>
        REFERENCE_FIELDS.map(field => `AgileStructureRoleConfiguration.${reference}.${field}`))],
    temporal.filters,
    temporal.groups,
  ), { signal: signal, query: true });
  const parsed = responseSchema(agileRoleLinkSchema).parse(response);
  return page(parsed.records.map(link => {
    const configuration = link.agileStructureRoleConfiguration;
    return {
      id: link.agileStructureRoleConfigurationId,
      name: configuration?.agileRole?.name || 'Rol Agile sin nombre',
      secondaryText: configuration ? [agileStructureName(configuration), configuration.structureType, configuration.agileRole?.code].filter(Boolean).join(' · ') : '',
      category: 'Configuración Agile',
      badge: configuration?.status ? statusLabel(configuration.status) : undefined,
      badgeVariant: configuration?.status ? badgeVariant(configuration.status) : undefined,
      navigationTarget: { kind: 'roleConfiguration', id: link.agileStructureRoleConfigurationId },
    } satisfies TechnicalRelationItem;
  }), parsed.paginationInfo, pageNumber, pageSize);
}

function accessAssignmentTemporalFilters(temporalBucket: TemporalRelationBucket | undefined) {
  if (!temporalBucket) {
    return { filters: [], groups: [] };
  }
  if (temporalBucket === 'history') {
    return {
      filters: [
        { field: 'DesiredState', operator: 'NOTEQUAL', value: 'Present' },
        { field: 'ObservedState', operator: 'NOTEQUAL', value: 'Present' },
      ],
      groups: [],
    };
  }
  return {
    filters: [],
    groups: [{
      operator: 'OR',
      filters: [
        { field: 'DesiredState', operator: 'EQUAL', value: 'Present' },
        { field: 'ObservedState', operator: 'EQUAL', value: 'Present' },
      ],
      groups: [],
    }],
  };
}

async function listAccessAssignments(
  endpoint: string,
  parentField: string,
  parentId: EntityId,
  pageNumber: number,
  pageSize: number,
  search: string,
  temporalBucket?: TemporalRelationBucket, signal?: AbortSignal
) {
  const temporal = accessAssignmentTemporalFilters(temporalBucket);
  const response = await api.post<unknown>(endpoint, requestBody(
    parentField, parentId, search,
    ['Account.Username', 'Account.Domain', 'Account.Person.FirstName', 'Account.Person.LastName', 'Account.Person.EmployeeNumber', 'SourceSummary'],
    pageNumber, pageSize, 'Account.Username', ['Id', 'AccountId', 'SourceSummary', 'DesiredState', 'ObservedState',
      ...ACCOUNT_FIELDS.map(field => `Account.${field}`)],
    temporal.filters,
    temporal.groups,
  ), { signal: signal, query: true });
  const parsed = responseSchema(accessAssignmentSchema).parse(response);
  return page(parsed.records.map(assignment => {
    const account = assignment.account;
    const identity = account?.person ? `${account.person.firstName} ${account.person.lastName}`.trim() : '';
    const state = assignment.observedState || assignment.desiredState;
    return {
      id: assignment.id,
      name: identity || account?.username || 'Asignación sin identidad',
      secondaryText: [
        account?.username && identity && `Cuenta: ${account.username}`,
        account?.domain,
        account?.person?.employeeNumber,
        assignment.sourceSummary && `Origen: ${assignment.sourceSummary}`,
        assignment.desiredState && `Esperado: ${statusLabel(assignment.desiredState)}`,
        assignment.observedState && `Observado: ${statusLabel(assignment.observedState)}`,
      ].filter(Boolean).join(' · '),
      category: 'Identidad y Cuenta',
      badge: state ? statusLabel(state) : undefined,
      badgeVariant: state ? badgeVariant(state) : undefined,
      navigationTarget: account?.person?.id
        ? { kind: 'person', id: account.person.id }
        : { kind: 'account', id: assignment.accountId },
    } satisfies TechnicalRelationItem;
  }), parsed.paginationInfo, pageNumber, pageSize);
}

export async function listTechnicalRelations(
  parentId: EntityId,
  kind: TechnicalRelationKind,
  pageNumber: number,
  pageSize: number,
  search: string,
  temporalBucket?: TemporalRelationBucket, signal?: AbortSignal
): Promise<PagedResult<TechnicalRelationItem>> {
  switch (kind) {
    case 'platform-connections':
      return listEntities('/api/technicalconnections/search', 'TechnicalPlatformId', parentId, 'Conexión técnica', pageNumber, pageSize, search, ['Name', 'Code', 'Type'], 'Name', 'technicalConnection', signal);
    case 'platform-connectors':
      return listEntities('/api/connectors/search', 'TechnicalConnection.TechnicalPlatformId', parentId, 'Conector', pageNumber, pageSize, search, ['Name', 'Code', 'TechnicalConnection.Name'], 'Name', 'connector', signal);
    case 'platform-applications':
      return listEntities('/api/applications/search', 'ConnectorLinks.Connector.TechnicalConnection.TechnicalPlatformId', parentId, 'Aplicación', pageNumber, pageSize, search, ['Name', 'Code'], 'Name', 'application', signal);
    case 'platform-accounts':
      return listAccounts('/api/accounts/search', 'TechnicalPlatformId', parentId, pageNumber, pageSize, search, signal);
    case 'application-accounts':
      return listLinkedAccounts('AccountRecipients.BusinessApplicationConnector.BusinessApplicationId', parentId, pageNumber, pageSize, search, signal);
    case 'application-identities':
      return listApplicationIdentities(parentId, pageNumber, pageSize, search, signal);
    case 'connection-connectors':
      return listEntities('/api/connectors/search', 'TechnicalConnectionId', parentId, 'Conector', pageNumber, pageSize, search, ['Name', 'Code'], 'Name', 'connector', signal);
    case 'connection-applications':
      return listEntities('/api/applications/search', 'ConnectorLinks.Connector.TechnicalConnectionId', parentId, 'Aplicación', pageNumber, pageSize, search, ['Name', 'Code'], 'Name', 'application', signal);
    case 'connection-accounts':
      return listLinkedAccounts('TechnicalConnectionId', parentId, pageNumber, pageSize, search, signal);
    case 'connector-applications':
      return listEntities('/api/applications/search', 'ConnectorLinks.ConnectorId', parentId, 'Aplicación', pageNumber, pageSize, search, ['Name', 'Code'], 'Name', 'application', signal);
    case 'connector-roles':
      return listEntities('/api/technicalroles/search', 'ConnectorId', parentId, 'Rol técnico', pageNumber, pageSize, search, ['Name', 'Code'], 'Name', 'technicalRole', signal);
    case 'connector-permissions':
      return listEntities('/api/technicalpermissions/search', 'ConnectorId', parentId, 'Permiso técnico', pageNumber, pageSize, search, ['Name', 'Code'], 'Name', 'technicalPermission', signal);
    case 'connector-accounts':
      return listLinkedAccounts('ConnectorId', parentId, pageNumber, pageSize, search, signal);
    case 'role-included-in':
      return listIncludedIn(parentId, pageNumber, pageSize, search, signal);
    case 'role-labor-roles':
      return listLaborRoles('/api/laborroletechnicalrolerequirements/search', 'TechnicalRoleId', parentId, pageNumber, pageSize, search, signal);
    case 'role-agile-configurations':
      return listAgileConfigurations('/api/agile/structureroletechnicalroles/search', 'TechnicalRoleId', parentId, pageNumber, pageSize, search, temporalBucket, signal);
    case 'role-identities-accounts':
      return listAccessAssignments('/api/accounttechnicalroleassignments/search', 'TechnicalRoleId', parentId, pageNumber, pageSize, search, temporalBucket, signal);
    case 'permission-labor-roles':
      return listLaborRoles('/api/laborroletechnicalpermissionrequirements/search', 'TechnicalPermissionId', parentId, pageNumber, pageSize, search, signal);
    case 'permission-agile-configurations':
      return listAgileConfigurations('/api/agile/structureroletechnicalpermissions/search', 'TechnicalPermissionId', parentId, pageNumber, pageSize, search, temporalBucket, signal);
    case 'permission-identities-accounts':
      return listAccessAssignments('/api/accounttechnicalpermissionassignments/search', 'TechnicalPermissionId', parentId, pageNumber, pageSize, search, temporalBucket, signal);
  }
}
