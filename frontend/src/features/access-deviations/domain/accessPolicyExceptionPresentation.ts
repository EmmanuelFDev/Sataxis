import type { PillVariant } from '@/shared/ui/Pill/Pill';
import type { AccessPolicyException } from './accessPolicyExceptionTypes';

export const ACCESS_POLICY_EXCEPTION_STATUSES = {
  PendingApproval: 'PendingApproval',
  PendingApplication: 'PendingApplication',
  Proposed: 'Proposed',
  Active: 'Active',
  Revoked: 'Revoked',
} as const;

export type AccessPolicyExceptionStatus =
  typeof ACCESS_POLICY_EXCEPTION_STATUSES[keyof typeof ACCESS_POLICY_EXCEPTION_STATUSES];

export type AccessPolicyExceptionStatusFilter = 'all' | AccessPolicyExceptionStatus;

export type AccessPolicyExceptionLifecycle =
  | 'pendingApproval'
  | 'pendingApplication'
  | 'proposed'
  | 'effective'
  | 'expired'
  | 'revoked'
  | 'other';

export function accessPolicyExceptionLifecycle(
  item: AccessPolicyException,
): AccessPolicyExceptionLifecycle {
  const status = item.status.trim().toLowerCase();
  if (status === 'revoked' || status === 'revocada') return 'revoked';
  if (item.isExpired) return 'expired';
  if (item.isEffective) return 'effective';
  if (status === 'pendingapproval') return 'pendingApproval';
  if (status === 'pendingapplication') return 'pendingApplication';
  if (status === 'proposed') return 'proposed';
  return 'other';
}

export function accessPolicyExceptionLifecycleLabel(item: AccessPolicyException): string {
  switch (accessPolicyExceptionLifecycle(item)) {
    case 'revoked': return 'Revocada';
    case 'expired': return 'Vencida';
    case 'effective': return 'Vigente';
    case 'pendingApproval': return 'Pendiente de aprobación';
    case 'pendingApplication': return 'Pendiente de aplicación';
    case 'proposed': return 'Propuesta';
    case 'other': return item.status || 'No efectiva';
  }
}

export function accessPolicyExceptionLifecycleTone(item: AccessPolicyException): PillVariant {
  switch (accessPolicyExceptionLifecycle(item)) {
    case 'effective': return 'emerald';
    case 'expired': return 'amber';
    case 'pendingApproval':
    case 'pendingApplication': return 'purple';
    case 'revoked':
    case 'proposed':
    case 'other': return 'slate';
  }
}
