import type { GovernedModelTaskResult } from '@/shared/governed-operations/governedModelChangeFeedback';
import type { ConnectorMechanism } from './connectorMechanisms';
import type { EntityId } from '@/shared/entityId';
import type { AnyRecord } from '../../utils/display';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';

export type ConnectorMode = 'QA' | 'Production';
export type LdapAuthentication = 'Negotiate' | 'Kerberos' | 'Ntlm' | 'Basic' | 'Anonymous';
export type EditorMode = 'idle' | 'create' | 'view' | 'edit';
export type ConnectorKind = 'TestData' | 'ActiveDirectoryLdap' | 'SqlServer' | 'PowerShell' | 'CommandLine'
  | 'OracleDatabase' | 'PostgreSql' | 'MySql' | 'Db2' | 'SapHr' | 'SapSuccessFactors'
  | 'SapRoles' | 'SapHana' | 'AS400Adapter' | 'BantotalAdapter' | 'GenericDatabase'
  | 'GenericRestApi' | 'GenericOdbc' | 'GenericFile';

export type ConnectorOperationConfiguration = {
  operationType: 'Query' | 'Grant' | 'Revoke' | 'Verify' | 'Rollback';
  executionMode: 'Automatic' | 'Unavailable';
  commandTemplate: string | null;
  timeoutSeconds: number;
  maxRetries: number;
  idempotencyMode: string;
  status: string;
  supportsCommandTemplate: boolean;
  executorKind: string;
  source: string;
};

export type Connector = AnyRecord & {
  recipientRetention?: import('@/features/accounts/domain/recipientRetentionPolicy').RecipientRetentionPolicyState;
  recipientRetentionReview?: import('@/features/accounts/domain/recipientRetentionPolicy').RecipientRetentionReviewReceipt;
  technicalOwnerPersonId?: string | null;
  technicalOwnerPersonName?: string;
  id: EntityId;
  rowVersion?: string;
  code?: string;
  name?: string;
  technicalConnectionId?: string;
  technicalConnectionCode?: string;
  technicalConnectionName?: string;
  createdAt?: string | null;
  updatedAt?: string | null;
  type?: string;
  technicalPlatformId?: string;
  status?: string;
  deletionPending?: boolean;
  deletionTaskId?: string | null;
  governedTask?: GovernedModelTaskResult | null;
  governedOperations?: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
  configurationJson?: string;
  operationalConfigurationJson?: string;
  description?: string;
};

export type TechnicalConnection = AnyRecord & {
  id: EntityId;
  rowVersion?: string;
  code?: string;
  name?: string;
  type?: string;
  technicalPlatformId?: string;
  technicalPlatformCode?: string;
  technicalPlatformName?: string;
  status?: string;
  configurationJson?: string;
  configuration?: AnyRecord;
  description?: string;
  connectorCount?: number;
  usedForAuthentication?: boolean;
  authenticationEnabled?: boolean;
  createdAt?: string | null;
  updatedAt?: string | null;
  deletionPending?: boolean;
  deletionTaskId?: string | null;
  governedTask?: GovernedModelTaskResult | null;
  governedOperations?: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
  secretState?: { configured?: boolean; keys?: string[] };
};

export type TechnicalConnectionForm = {
  id: string;
  operationReason: string;
  code: string;
  name: string;
  type: ConnectorKind | '';
  technicalPlatformId: string;
  status: string;
  description: string;
  configurationJson: string;
  host: string;
  port: string;
  domainDns: string;
  domainNetbios: string;
  useSsl: boolean;
  ldapAuthentication: LdapAuthentication;
  sqlServer: string;
  sqlDatabase: string;
  sqlIntegratedSecurity: boolean;
  sqlEncrypt: boolean;
  sqlTrustServerCertificate: boolean;
  odbcDestinationConfigured: boolean;
  odbcPasswordConfigured: boolean;
  connectionString: string;
  sapDestination: string;
  sapConnectionMode: 'Direct' | 'LoadBalanced';
  sapMessageServer: string;
  sapMessageServerService: string;
  sapSystemId: string;
  sapLogonGroup: string;
  sapClient: string;
  sapSystemNumber: string;
  sapLanguage: string;
  as400Library: string;
  as400Dsn: string;
  restAuthentication: 'None' | 'Basic' | 'Bearer' | 'ApiKey';
  accessToken: string;
  apiKey: string;
  apiKeyHeader: string;
  requestTimeoutSeconds: string;
  credentialSource: 'Manual' | 'PamWebService';
  username: string;
  password: string;
  pamEndpoint: string;
};

export type CatalogItem = { type: string; label: string; realRoutine: string; reads: string[]; productionRequired: string[]; output: string };
export type CatalogResponse = { tipos?: CatalogItem[] };
export interface ConnectorRun {
  id: string;
  connectorId: string | null;
  runNumber: string;
  status: string;
  triggeredBy: string;
  dryRun: boolean;
  recordsRead: number;
  recordsNormalized: number;
  errorCount: number;
  warningCount: number;
  warnings?: ConnectorRunWarning[] | null;
  summary: string;
  startedAt: string;
  finishedAt: string | null;
}

export interface ConnectorRunWarning {
  connectorRunId: string;
  code: string;
  title: string;
  message: string;
}

export type ConnectorForm = {
  technicalOwnerPersonId?: string;
  technicalOwnerPersonName?: string;
  id: string;
  code: string;
  name: string;
  technicalConnectionId: string;
  type: ConnectorKind | '';
  technicalPlatformId: string;
  mode: ConnectorMode;
  status: string;
  readOnlyMode: boolean;
  supportsRemediation: boolean;
  description: string;
  applicationCode: string;
  baseDn: string;
  accessQuery: string;
  scopedAccessQuery: string;
  inventoryMode: 'Standard' | 'Custom';
  mechanisms: ConnectorMechanism[];
  accountSource: 'Native' | 'SqlTable' | 'Custom';
  externalAccountIdType: string;
  lookupByExternalIdCommandTemplate: string;
  lookupByNameCommandTemplate: string;
  accountTableSchema: string;
  accountTable: string;
  accountIdColumn: string;
  accountNameColumn: string;
  accountNamePolicyMode: 'Global' | 'Custom' | 'Disabled';
  recipientRetentionMode: import('@/features/accounts/domain/recipientRetentionPolicy').RecipientRetentionMode | '';
  accountNamePolicyExpression: string;
  accountNamePolicyCaseSensitive: boolean;
  accountEnumerationQuery: string;
  operationConfigurations: ConnectorOperationConfiguration[];
  operationReason: string;
};
