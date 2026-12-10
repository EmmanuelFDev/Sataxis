export const CERTIFICATION_INCIDENT_REASON_OPTIONS = [
  { value: 'MissingRecipientAccount', label: 'Cuenta receptora sin definir' },
  { value: 'AmbiguousRecipientAccount', label: 'Varias Cuentas receptoras' },
  { value: 'MissingApplicationConnector', label: 'Conector sin vinculación' },
  { value: 'MissingSourceEvidence', label: 'Evidencia del Conector incompleta' },
  { value: 'UnverifiedExternalIdentity', label: 'Identidad externa no verificada' },
  { value: 'ExternalAccountNotIdentified', label: 'Cuenta externa no identificada' },
  { value: 'UnknownComparisonResult', label: 'Resultado de comparación desconocido' },
  { value: 'ExternalAccountAbsent', label: 'Cuenta externa ausente' },
  { value: 'PermissionNotObserved', label: 'Permiso no observado' },
  { value: 'ConflictingAccountEvidence', label: 'Evidencia de Cuenta contradictoria' },
  { value: 'AccountDiscoveryMissingExternalAccount', label: 'Incidencia de descubrimiento de Cuentas' },
] as const;

export type CertificationIncidentReason = typeof CERTIFICATION_INCIDENT_REASON_OPTIONS[number]['value'];
export type CertificationIncidentReasonFilter = 'all' | CertificationIncidentReason;

export function isCertificationIncidentReasonFilter(value: string): value is CertificationIncidentReasonFilter {
  return value === 'all' || CERTIFICATION_INCIDENT_REASON_OPTIONS.some(option => option.value === value);
}
