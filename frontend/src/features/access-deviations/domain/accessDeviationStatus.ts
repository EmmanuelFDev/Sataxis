export const ACCESS_DEVIATION_STATUSES = {
  Open: 'Open',
  InReview: 'InReview',
  PendingRemediation: 'PendingRemediation',
  Remediated: 'Remediated',
  FalsePositive: 'FalsePositive',
  AcceptedRisk: 'AcceptedRisk',
  Closed: 'Closed',
} as const;

export type CanonicalAccessDeviationStatus =
  typeof ACCESS_DEVIATION_STATUSES[keyof typeof ACCESS_DEVIATION_STATUSES];

export type AccessDeviationStatusGroup = CanonicalAccessDeviationStatus | 'Other';
export type AccessDeviationStatusFilter = 'all' | CanonicalAccessDeviationStatus;

export const ACCESS_DEVIATION_STATUS_LABELS: Readonly<
  Record<AccessDeviationStatusGroup, string>
> = {
  Open: 'Abierto',
  InReview: 'En revisión',
  PendingRemediation: 'Pendiente de remediación',
  Remediated: 'Remediado',
  FalsePositive: 'Falso positivo',
  AcceptedRisk: 'Riesgo aceptado',
  Closed: 'Cerrado',
  Other: 'Otros',
};

const NORMALIZED_STATUS_BY_ALIAS: Readonly<Record<string, AccessDeviationStatusGroup>> = {
  open: ACCESS_DEVIATION_STATUSES.Open,
  abierto: ACCESS_DEVIATION_STATUSES.Open,
  inreview: ACCESS_DEVIATION_STATUSES.InReview,
  enrevision: ACCESS_DEVIATION_STATUSES.InReview,
  pendingremediation: ACCESS_DEVIATION_STATUSES.PendingRemediation,
  pendientederemediacion: ACCESS_DEVIATION_STATUSES.PendingRemediation,
  remediated: ACCESS_DEVIATION_STATUSES.Remediated,
  remediado: ACCESS_DEVIATION_STATUSES.Remediated,
  falsepositive: ACCESS_DEVIATION_STATUSES.FalsePositive,
  falsopositivo: ACCESS_DEVIATION_STATUSES.FalsePositive,
  acceptedrisk: ACCESS_DEVIATION_STATUSES.AcceptedRisk,
  riesgoaceptado: ACCESS_DEVIATION_STATUSES.AcceptedRisk,
  closed: ACCESS_DEVIATION_STATUSES.Closed,
  cerrado: ACCESS_DEVIATION_STATUSES.Closed,
};

export function normalizeAccessDeviationStatus(value: string | null | undefined): AccessDeviationStatusGroup {
  const normalized = String(value ?? '')
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '')
    .replace(/[^a-zA-Z]/g, '')
    .toLowerCase();

  return NORMALIZED_STATUS_BY_ALIAS[normalized] ?? 'Other';
}
