import { EntityId } from "@/shared/entityId";
import type { WorkerSettings } from "../worker-operations/workerOperationsTypes";

export type ConfigurationValue = {
  key: string;
  value: string;
  hasValue: boolean;
  valueType: string;
  isSensitive: boolean;
  description: string;
  group: string;
  isEditable: boolean;
  requiredWritePermission?: string | null;
};

export type ExternalDirectoryStatus = {
  enabled: boolean;
  configured: boolean;
  provider: string;
  server: string;
  port: number;
  useSsl: boolean;
  defaultDomain: string;
  searchBaseDn: string;
  bindCredentialConfigured: boolean;
  technicalConnectionId?: EntityId | null;
  connectionCode?: string;
  connectionName?: string;
  resolveGroups: boolean;
  autoProvisionUsers: boolean;
};


export type ProcessIdentityStatus = {
  configured: boolean;
  status: "Configured" | "NeedsReview" | string;
  sqlAuthMode: string;
  sqlUser: string;
  sqlCredentialSource: string;
  sqlCredentialReference: string;
  apiIdentityMode: string;
  apiUser: string;
  workerIdentityMode: string;
  workerUser: string;
  credentialProviderEnabled: boolean;
  credentialProvider: string;
  credentialProviderEndpoint: string;
  credentialProviderVault: string;
  credentialProviderStorageMode: string;
  credentialProviderAdapterPath: string;
  receiptPath: string;
  lastChangedAt?: string | null;
  maintenanceToolPath: string;
  runtimeDdlAllowed: boolean;
  schemaAuthority: string;
};

export type DemoDataStatus = {
  setIdentifier: string;
  setName: string;
  hasManagedRecords: boolean;
  isLoaded: boolean;
  isActive: boolean;
  status: "NotLoaded" | "Active" | "Inactive" | string;
  scenarioRevision: number;
  loadedAt?: string | null;
  companies: number;
  people: number;
  technicalPlatforms: number;
  businessApplications: number;
  roles: number;
  permissions: number;
  campaigns: number;
  accessDeviations: number;
  accessRemediationTasks: number;
  totalRecords: number;
  executionQueueItemId?: EntityId | null;
  operation?: "load" | "activate" | "deactivate" | "remove" | string;
  operationStatus?: string;
  progressPercent?: number;
  progressMessage?: string;
  operationError?: string;
  attempts?: number;
  maxAttempts?: number;
  workerName?: string;
  lastHeartbeatAt?: string | null;
  lastProgressAt?: string | null;
  nextAttemptAt?: string | null;
  canResetDatabase?: boolean;
};

export type DevelopmentDatabaseResetResult = {
  tablesCleared: number;
  rowsDeleted: number;
  demo: DemoDataStatus;
};

export type EnterpriseConfigurationSnapshot = {
  recipientRetentionReview?: import('@/features/accounts/domain/recipientRetentionPolicy').RecipientRetentionReviewReceipt | null;
  rowVersion?: string;
  utc: string;
  settings: Record<string, ConfigurationValue>;
  worker: WorkerSettings | null;
  externalDirectory: ExternalDirectoryStatus;
  processIdentities: ProcessIdentityStatus;
  demo: DemoDataStatus;
};

export type ExternalDirectoryTestResult = {
  succeeded: boolean;
  message: string;
  latencyMilliseconds: number;
  server: string;
  port: number;
  domain: string;
  username: string;
  displayName: string;
  email: string;
  groups: string[];
};

export type ConfigurationActionResult = {
  succeeded: boolean;
  message: string;
  utc: string;
};

export type ConfigurationSectionId =
  | "access"
  | "directory"
  | "worker"
  | "processAccounts"
  | "notifications"
  | "templates"
  | "demo"
  | "governance";
