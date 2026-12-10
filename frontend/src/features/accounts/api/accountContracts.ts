import type { GovernedOperationSummary } from "@/shared/governed-operations/governedOperationSchema";
import type { GovernedEntityState } from "@/shared/governed-operations/governedEntityState";
import type { PersonAccountRecipientItem } from '@/features/persons/accounts/domain/personAccountRecipientTypes';

export interface Account {
  id: string;
  personId: string | null;
  technicalPlatformId: string;
  technicalPlatformName: string | null;
  technicalPlatformCode: string | null;
  personName: string | null;
  personEmployeeNumber: string | null;
  username: string;
  domain: string | null;
  accountType: string;
  status: string;
  lastLoginAt: string | null;
  createdOnPlatformAt: string | null;
  expiresAt: string | null;
  isPrivileged: boolean;
  isTechnical: boolean;
  isOrphan: boolean;
  source: string;
  notes: string;
  createdAt: string;
  createdBy: string | null;
  updatedAt: string | null;
  updatedBy: string | null;
  deletedAt: string | null;
  deletedBy: string | null;
  isDeleted: boolean;
  deletionPending: boolean;
  deletionTaskId: string | null;
  ownershipChangePending: boolean;
  ownershipChangeTaskId: string | null;
  governedOperations: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
  rowVersion: string;
}

export interface AccountTechnicalConnectionGovernedState {
  technicalConnectionId: string;
  technicalConnectionCode: string;
  technicalConnectionName: string;
  connectorId: string;
  connectorName: string;
  externalAccountId: string | null;
  externalAccountIdType: string | null;
  externalScope: string | null;
  observedAccountName: string | null;
  observedStatus: string | null;
  resolutionStatus: string;
  source: string;
  lastReconciledAt: string | null;
  lastOperationStatus: string | null;
  isDeleted: boolean;
  governedOperations: GovernedOperationSummary[];
}

export interface AccountGovernedDetailState {
  account: Account;
  technicalConnections: AccountTechnicalConnectionGovernedState[];
}

export interface AccountViewApplication {
  isCandidate?: boolean;
  id: string;
  applicationName: string;
  accessNames: string[];
}

export interface AccountViewConnectorGroup {
  connectorId: string;
  connectorName: string;
  connectorCode: string;
  targets: AccountViewApplication[];
}

export interface AccountViewDetail {
  expectedCalculationAvailable?: boolean | null;
  associations?: import('../domain/recipientAssociationPresentation').RecipientAssociationPresentation[];
  detail: AccountGovernedDetailState;
  hasPerson: boolean;
  groups: AccountViewConnectorGroup[];
  items: PersonAccountRecipientItem[];
}

export interface AccountGovernedState extends GovernedEntityState {
  status: string;
  updatedAt: string | null;
  rowVersion: string;
}

export function accountIsTechnical(account: Pick<Account, "accountType">): boolean {
  return account.accountType === "Technical" || account.accountType === "Service";
}

export function accountIsOrphan(account: Pick<Account, "personId">): boolean {
  return account.personId == null;
}
