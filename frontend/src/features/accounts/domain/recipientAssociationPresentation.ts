import type { PersonAccountRecipientItem, PersonAccountRecipientTechnicalAccess } from '@/features/persons/accounts/domain/personAccountRecipientTypes';
import type { RecipientRetentionPolicyState } from './recipientRetentionPolicy';
import { z } from 'zod';

export type RecipientAssociationGroup = 'Expected' | 'ObservedOnly' | 'Pending' | 'Retained';
export interface RecipientAssociationPresentation {
  hasOtherBlockingOperations?: boolean;
  accountId: string; businessApplicationId: string; applicationName: string;
  connectorId: string; connectorName: string; hasRecipient: boolean; group: RecipientAssociationGroup;
  expectedRoleCount: number | null; expectedPermissionCount: number | null;
  observedRoleCount: number | null; observedPermissionCount: number | null;
  observationCoverage: 'Presence' | 'VerifiedRegisteredAbsence' | 'NoRecordedAccess' | 'NotObserved' | 'Partial' | 'Error';
  lastObservedAt: string | null; hasFutureNeed: boolean | null; blockingTaskCount: number;
  policy: RecipientRetentionPolicyState; reason: string; access: PersonAccountRecipientTechnicalAccess[];
}

export const recipientAssociationPresentationSchema = z.object({
  hasOtherBlockingOperations: z.boolean().optional(),
  accountId: z.string().uuid(), businessApplicationId: z.string().uuid(), applicationName: z.string(),
  connectorId: z.string().uuid(), connectorName: z.string(), hasRecipient: z.boolean(), group: z.enum(['Expected', 'ObservedOnly', 'Pending', 'Retained']),
  expectedRoleCount: z.number().nullable(), expectedPermissionCount: z.number().nullable(), observedRoleCount: z.number().nullable(), observedPermissionCount: z.number().nullable(),
  observationCoverage: z.enum(['Presence', 'VerifiedRegisteredAbsence', 'NoRecordedAccess', 'NotObserved', 'Partial', 'Error']),
  lastObservedAt: z.string().nullable(), hasFutureNeed: z.boolean().nullable(), blockingTaskCount: z.number(),
  policy: z.object({ configuredMode: z.string(), generalMode: z.string(), effectiveMode: z.string().nullable(), source: z.enum(['General', 'Connector']),
    generalVersion: z.string(), isValid: z.boolean(), error: z.string().nullish() }), reason: z.string(),
  access: z.array(z.object({ accessType: z.enum(['TechnicalRole', 'TechnicalPermission']), accessId: z.string().uuid(), code: z.string(), name: z.string(),
    expected: z.boolean(), desired: z.boolean(), observed: z.boolean(), classification: z.string(), origins: z.array(z.string()) })),
}) satisfies z.ZodType<RecipientAssociationPresentation>;

export function associationGroup(item: PersonAccountRecipientItem): RecipientAssociationGroup {
  if (item.presentation) return item.presentation.group;
  if (item.access?.some(access => access.expected)) return 'Expected';
  if (item.access?.some(access => access.observed)) return 'ObservedOnly';
  return 'Pending';
}

export function associationAccessSummary(item: RecipientAssociationPresentation): string {
  const expected = item.expectedRoleCount == null || item.expectedPermissionCount == null ? 'Esperado sin calcular'
    : `${item.expectedRoleCount + item.expectedPermissionCount} esperados`;
  const observed = item.observedRoleCount == null || item.observedPermissionCount == null ? 'Observación incompleta'
    : `${item.observedRoleCount + item.observedPermissionCount} observados`;
  return `${expected} · ${observed}`;
}
