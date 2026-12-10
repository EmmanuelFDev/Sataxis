import { type AnyRecord, entityLabel } from '../../../utils/display';
import type { EntityId } from '@/shared/entityId';
import {
  hasActiveGovernedEntityWork,
  type GovernedEntityRecord,
} from '@/shared/governed-operations/governedEntityState';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';

export function valueOf(record: AnyRecord | null | undefined, ...keys: string[]) {
  if (!record) return '';
  for (const key of keys) {
    const pascal = key.charAt(0).toUpperCase() + key.slice(1);
    const value = record[key] ?? record[pascal];
    if (value !== undefined && value !== null && String(value).trim()) return String(value);
  }
  return '';
}

export function belongsToApplication(record: AnyRecord, appId: EntityId) {
  const value = record.businessApplicationId;
  return value === undefined || value === null || !String(value).trim() || String(value) === appId;
}

export function businessProcessIdsOf(record: AnyRecord | null | undefined): EntityId[] {
  if (!record) return [];
  const values = record.businessProcessIds ?? record.BusinessProcessIds;
  if (!Array.isArray(values)) return [];
  return [...new Set(values
    .filter(value => value !== undefined && value !== null && String(value).trim())
    .map(value => String(value)))];
}

export function deletionPendingOf(record: AnyRecord | null | undefined) {
  const operations = governedOperationsOf(record);
  if (operations) {
    return operations.some(operation => operation.operationType === 'Delete'
      && (operation.isPending || operation.childSummary.active > 0));
  }
  return record?.deletionPending === true || record?.DeletionPending === true;
}

export function governedOperationsOf(
  record: AnyRecord | null | undefined,
): GovernedOperationSummary[] | undefined {
  const operations = record?.governedOperations ?? record?.GovernedOperations;
  return Array.isArray(operations) ? operations as GovernedOperationSummary[] : undefined;
}

export function pendingOperationsOf(
  record: AnyRecord | null | undefined,
): GovernedOperationSummary[] | undefined {
  const operations = record?.pendingOperations ?? record?.PendingOperations;
  return Array.isArray(operations) ? operations as GovernedOperationSummary[] : undefined;
}

export function governedWorkActiveOf(record: AnyRecord | null | undefined) {
  const operations = governedOperationsOf(record);
  return hasActiveGovernedEntityWork({
    ...(record as GovernedEntityRecord | null | undefined),
    governedOperations: operations,
  });
}

export function stateChangePendingOf(record: AnyRecord | null | undefined) {
  return record?.stateChangePending === true || record?.StateChangePending === true;
}

export function stateChangeTaskIdOf(record: AnyRecord | null | undefined) {
  const value = record?.stateChangeTaskId ?? record?.StateChangeTaskId;
  return value === undefined || value === null || !String(value).trim() ? null : String(value);
}

export function pendingStateOperationOf(record: AnyRecord | null | undefined) {
  return valueOf(record, 'pendingStateOperation');
}

export function connectorKind(connector?: AnyRecord | null) {
  const declared = valueOf(connector, 'type');
  const text = declared.toLowerCase();
  if (text.includes('sql')) return 'SQL Server';
  if (text.includes('active') || text.includes('ldap')) return 'Active Directory';
  if (text.includes('sap')) return 'SAP';
  if (text.includes('as400') || text.includes('as/400') || text.includes('ibm')) return 'AS/400';
  return declared || 'Conector';
}

export function isKnownPermissionPlatform(kind: string) {
  return ['Active Directory', 'SQL Server', 'SAP', 'AS/400'].includes(kind);
}

export function permissionPlatformKind(action: string, objectPath: string, connector?: AnyRecord | null) {
  const normalizedAction = action.toLowerCase();
  const normalizedPath = objectPath.toLowerCase();
  if (normalizedAction.includes('sql') || normalizedPath.startsWith('sql:')) return 'SQL Server';
  if (normalizedAction.includes('adgroup') || normalizedPath.startsWith('ad:')) return 'Active Directory';
  if (normalizedAction.includes('sap') || normalizedPath.startsWith('sap:')) return 'SAP';
  if (normalizedAction.includes('ibmi') || normalizedAction.includes('as400') || normalizedPath.startsWith('as400:')) return 'AS/400';
  return connectorKind(connector);
}

export function platformBadgeClass(kind: string) {
  const text = kind.toLowerCase();
  if (text.includes('active')) return 'ad';
  if (text.includes('sql')) return 'sql';
  if (text.includes('sap')) return 'sap';
  if (text.includes('400') || text.includes('ibm')) return 'as400';
  return 'default';
}

export function appLabel(app?: AnyRecord) {
  return [valueOf(app, 'code'), valueOf(app, 'name')].filter(Boolean).join(' · ') || entityLabel(app);
}

export function splitList(value: string) {
  return value.split(/[;,\n]/g).map(item => item.trim()).filter(Boolean);
}

export function joinList(items: string[]) {
  return items.filter(Boolean).join('; ');
}
