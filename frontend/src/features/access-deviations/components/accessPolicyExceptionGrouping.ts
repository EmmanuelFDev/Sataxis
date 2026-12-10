import type {
  DataTableGroupDefinition,
  DataTableGroupingOption,
} from '@/shared/ui/DataTable';
import type { AccessPolicyException } from '../domain/accessPolicyExceptionTypes';
import {
  accessPolicyExceptionLifecycle,
  type AccessPolicyExceptionLifecycle,
} from '../domain/accessPolicyExceptionPresentation';

export type AccessPolicyExceptionGroupingMode = 'none' | 'status';

export const ACCESS_POLICY_EXCEPTION_GROUPING_OPTIONS = [
  {
    value: 'none',
    label: 'Sin grupo',
    description: 'Muestra una única lista sin separadores.',
  },
  {
    value: 'status',
    label: 'Estado',
    description: 'Separa las excepciones por su estado visible.',
  },
] satisfies readonly DataTableGroupingOption<AccessPolicyExceptionGroupingMode>[];

export const ACCESS_POLICY_EXCEPTION_STATUS_GROUPS = [
  {
    type: 'pendingApproval',
    title: 'Pendiente de aprobación',
  },
  {
    type: 'pendingApplication',
    title: 'Pendiente de aplicación',
  },
  {
    type: 'proposed',
    title: 'Propuesta',
  },
  {
    type: 'effective',
    title: 'Vigente',
  },
  {
    type: 'expired',
    title: 'Vencida',
  },
  {
    type: 'revoked',
    title: 'Revocada',
  },
  {
    type: 'other',
    title: 'Otros',
  },
] satisfies readonly DataTableGroupDefinition<AccessPolicyExceptionLifecycle>[];

export function resolveAccessPolicyExceptionStatus(
  item: AccessPolicyException,
): AccessPolicyExceptionLifecycle {
  return accessPolicyExceptionLifecycle(item);
}
