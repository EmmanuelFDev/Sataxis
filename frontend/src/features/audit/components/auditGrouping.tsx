import type {
  DataTableGroupDefinition,
  DataTableGroupingOption,
  DataTableRowGrouping,
} from '@/shared/ui/DataTable';
import { DATA_TABLE_GROUP_BACKGROUNDS } from '@/shared/ui/DataTable';
import type { AuditLog } from '../auditModel';

export type AuditGroupingMode = 'none' | 'status';
export type AuditStatusGroup = 'Success' | 'Failed' | 'Warning' | 'Cancelled' | 'Other';

export const AUDIT_GROUPING_OPTIONS = [
  {
    value: 'none',
    label: 'Sin grupo',
    description: 'Muestra una única lista sin separadores.',
  },
  {
    value: 'status',
    label: 'Estado',
    description: 'Separa los eventos según el resultado de la operación.',
  },
] satisfies readonly DataTableGroupingOption<AuditGroupingMode>[];

const statusGroupDot = (className: string) => (
  <span className={`size-2 rounded-full ${className}`} />
);

export const AUDIT_STATUS_GROUPS = [
  {
    type: 'Success',
    title: 'Correctos',
    icon: statusGroupDot('bg-emerald-500'),
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.success,
  },
  {
    type: 'Failed',
    title: 'Errores',
    icon: statusGroupDot('bg-rose-500'),
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.danger,
  },
  {
    type: 'Warning',
    title: 'Advertencias',
    icon: statusGroupDot('bg-amber-500'),
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.warning,
  },
  {
    type: 'Cancelled',
    title: 'Cancelados',
    icon: statusGroupDot('bg-slate-500'),
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.default,
  },
  {
    type: 'Other',
    title: 'Otros estados',
    icon: statusGroupDot('bg-slate-400'),
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.default,
  },
] satisfies readonly DataTableGroupDefinition<AuditStatusGroup>[];

export function resolveAuditStatusGroup(row: AuditLog): AuditStatusGroup {
  const result = row.result?.trim().toLowerCase();
  if (result === 'success') return 'Success';
  if (result === 'failed') return 'Failed';
  if (result === 'warning') return 'Warning';
  if (result === 'cancelled' || result === 'canceled') return 'Cancelled';
  return 'Other';
}

export const AUDIT_STATUS_ROW_GROUPING: DataTableRowGrouping<AuditLog, AuditStatusGroup> = {
  getRowType: resolveAuditStatusGroup,
  groups: AUDIT_STATUS_GROUPS,
};
