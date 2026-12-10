import { api } from '@/services/api';
import type { EntityId } from '@/shared/entityId';
import type { PersonAccessDetailItem } from '../technical-access/components/PersonAccessDetailDrawer';

export interface PersonAccessTotals {
  accounts: number;
  roles: number;
  directPermissions: number;
  inheritedPermissions: number;
  effectivePermissions: number;
  expected: number;
  observed: number;
  ok: number;
  missing: number;
  excess: number;
}

export interface PersonAccessSummaryResponse {
  totals: PersonAccessTotals;
  roles: PersonAccessDetailItem[];
  directPermissions: PersonAccessDetailItem[];
  inheritedPermissions: PersonAccessDetailItem[];
  latestCertifiedAccess: PersonCertifiedAccessResult[];
  effectiveAccess?: {
    roles: PersonExpectedAccessItem[];
    permissions: PersonExpectedAccessItem[];
  } | null;
}

export interface PersonCertifiedAccessResult {
  technicalRoleId?: EntityId | null;
  technicalPermissionId?: EntityId | null;
  accountId?: EntityId | null;
  accountName?: string | null;
  accessKind: 'TechnicalRole' | 'TechnicalPermission';
  comparisonResult: string;
  evaluatedAt?: string | null;
  runNumber: string;
  runStatus: 'PendingVerification' | 'Verified';
}

export interface PersonExpectedAccessItem {
  id: EntityId;
  code: string;
  name: string;
  technicalPlatformName: string;
  applicationName?: string | null;
  expected: boolean;
  observed: boolean;
  configuredStatus?: string | null;
  materializationMode?: 'LogicalContainer' | 'PlatformEntitlement' | null;
  physicalTargets?: PersonExpectedPhysicalTarget[];
  expectedOrigins: Array<{
    sourceName: string;
    reason: string;
  }>;
}

export interface PersonExpectedPhysicalTarget {
  accessType: 'TechnicalRole' | 'TechnicalPermission';
  id: EntityId;
  code: string;
  name: string;
}

export interface PersonCurrentAccountAccessResult {
  accountId: EntityId;
  accountName: string;
  businessApplicationId: EntityId;
  applicationName: string;
  connectorId: EntityId;
  connectorName: string;
  accessType: 'TechnicalRole' | 'TechnicalPermission';
  accessId: EntityId;
  classification: string;
}

export function getPersonAccessSummary(personId: EntityId, signal?: AbortSignal) {
  return api.raw<PersonAccessSummaryResponse>(`/api/persons/${personId}/accesssummary`, { signal: signal });
}

export function getPersonCurrentAccountAccess(personId: EntityId, signal?: AbortSignal) {
  return api.raw<PersonCurrentAccountAccessResult[]>(`/api/persons/${personId}/currentaccountaccess`, { signal: signal });
}
