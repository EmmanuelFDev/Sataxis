const governedOperationWaitingReasonLabels = {
  ResourceBusy: 'Recurso reservado por otro trabajo en ejecución',
  ParentExecutionPending: 'Trabajo principal pendiente de finalización',
  ModelDependencyPending: 'Cambio relacionado pendiente de aplicación',
  PredecessorPending: 'Cambio anterior pendiente',
  StateConflict: 'Conflicto entre la base aprobada y el estado efectivo',
  ExternalIdentityPending: 'Identidad externa pendiente de verificación',
  ExternalObservationPending: 'Consulta del acceso externo pendiente de verificación',
  OperabilityRecovered: 'Se habilitaron nuevos cambios y se conservó el historial de fallos',
} as const;

export type GovernedOperationWaitingReasonCode = keyof typeof governedOperationWaitingReasonLabels;

export function translateGovernedOperationWaitingReason(reason: string): string {
  return governedOperationWaitingReasonLabels[reason as GovernedOperationWaitingReasonCode] ?? reason;
}
