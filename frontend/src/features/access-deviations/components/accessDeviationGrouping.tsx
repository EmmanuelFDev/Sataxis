import type {
  DataTableGroupDefinition,
  DataTableGroupingOption,
} from '@/shared/ui/DataTable';
import { DATA_TABLE_GROUP_BACKGROUNDS } from '@/shared/ui/DataTable';
import {
  normalizeCriticality,
  PriorityHighIcon,
  PriorityLowIcon,
  PriorityMediumIcon,
  PriorityNoneIcon,
  type CanonicalCriticality,
} from '@/shared/ui/Pill/CriticidadIndicator';
import type { AccessDeviation } from '../domain/accessDeviationTypes';
import {
  ACCESS_DEVIATION_STATUS_LABELS,
  ACCESS_DEVIATION_STATUSES,
  normalizeAccessDeviationStatus,
  type AccessDeviationStatusGroup,
} from '../domain/accessDeviationStatus';

export type AccessDeviationGroupingMode = 'none' | 'criticality' | 'status' | 'type' | 'case';

export const ACCESS_DEVIATION_GROUPING_OPTIONS = [
  { value: 'type', label: 'Tipo de desvío', description: 'Separa desvíos de accesos, cuentas y otros controles.' },
  { value: 'case', label: 'Desvío único', description: 'Reúne las detecciones del mismo problema sin ocultar repeticiones.' },
  {
    value: 'none',
    label: 'Sin grupo',
    description: 'Muestra una única lista sin separadores.',
  },
  {
    value: 'criticality',
    label: 'Criticidad',
    description: 'Separa los desvíos por su criticidad real.',
  },
  {
    value: 'status',
    label: 'Estado',
    description: 'Separa cada estado real del desvío.',
  },
] satisfies readonly DataTableGroupingOption<AccessDeviationGroupingMode>[];

export const ACCESS_DEVIATION_CRITICALITY_GROUPS = [
  {
    type: 'Critical',
    title: 'Crítica',
    icon: <PriorityHighIcon className="text-red-500" />,
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.danger,
  },
  {
    type: 'High',
    title: 'Alta',
    icon: <PriorityHighIcon />,
  },
  {
    type: 'Medium',
    title: 'Media',
    icon: <PriorityMediumIcon />,
  },
  {
    type: 'Low',
    title: 'Baja',
    icon: <PriorityLowIcon />,
  },
  {
    type: 'None',
    title: 'Ninguna',
    icon: <PriorityNoneIcon />,
  },
] satisfies readonly DataTableGroupDefinition<CanonicalCriticality>[];

export const ACCESS_DEVIATION_STATUS_GROUPS = [
  {
    type: ACCESS_DEVIATION_STATUSES.Open,
    title: ACCESS_DEVIATION_STATUS_LABELS.Open,
  },
  {
    type: ACCESS_DEVIATION_STATUSES.InReview,
    title: ACCESS_DEVIATION_STATUS_LABELS.InReview,
  },
  {
    type: ACCESS_DEVIATION_STATUSES.PendingRemediation,
    title: ACCESS_DEVIATION_STATUS_LABELS.PendingRemediation,
  },
  {
    type: ACCESS_DEVIATION_STATUSES.Remediated,
    title: ACCESS_DEVIATION_STATUS_LABELS.Remediated,
  },
  {
    type: ACCESS_DEVIATION_STATUSES.FalsePositive,
    title: ACCESS_DEVIATION_STATUS_LABELS.FalsePositive,
  },
  {
    type: ACCESS_DEVIATION_STATUSES.AcceptedRisk,
    title: ACCESS_DEVIATION_STATUS_LABELS.AcceptedRisk,
  },
  {
    type: ACCESS_DEVIATION_STATUSES.Closed,
    title: ACCESS_DEVIATION_STATUS_LABELS.Closed,
  },
  {
    type: 'Other',
    title: ACCESS_DEVIATION_STATUS_LABELS.Other,
  },
] satisfies readonly DataTableGroupDefinition<AccessDeviationStatusGroup>[];

export function resolveAccessDeviationCriticality(
  deviation: Pick<AccessDeviation, 'severity'>,
): CanonicalCriticality {
  return normalizeCriticality(deviation.severity);
}

export function resolveAccessDeviationStatus(
  deviation: Pick<AccessDeviation, 'status'>,
): AccessDeviationStatusGroup {
  return normalizeAccessDeviationStatus(deviation.status);
}
