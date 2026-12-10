import { formatUtcInSystemTimeZone } from '@/services/systemTimeZone';
export { translateGovernedOperationWaitingReason as translateWaitingReason } from '@/shared/governed-operations/governedOperationWaitingReasonPresentation';

export function formatDate(value: string | null | undefined, ianaTimeZone: string): string {
  if (!value) return '-';
  return formatUtcInSystemTimeZone(value, ianaTimeZone);
}

export function translateQueueName(queueName: string): string {
  const map: Record<string, string> = {
    certification: 'Certificaciones',
    'iam-access': 'Asignación de accesos',
    imports: 'Importaciones',
    'platform-remediation': 'Remediaciones',
    notifications: 'Notificaciones',
    reports: 'Reportes',
    'report-views': 'Consultas de reportes',
    scheduled: 'Procesos programados',
    default: 'General',
  };
  return map[queueName] ?? queueName;
}

export function translateJobType(jobType: string): string {
  const map: Record<string, string> = {
    ModelChangeRequest: 'Solicitud de cambio de modelo',
    CertificationCampaign: 'Campaña de certificación',
    LaborRoleAssignment: 'Asignación de rol laboral',
    LaborRoleRemoval: 'Baja de rol laboral',
    ReportGeneration: 'Generación de reporte',
    ScheduledJob: 'Proceso programado',
    Notification: 'Notificación',
    PermissionImport: 'Importación de permisos',
    GrantPermission: 'Alta de permiso',
    RevokePermission: 'Baja de permiso',
    PositionModelApplication: 'Aplicación de modelo de posición laboral',
    RoleModelApplication: 'Aplicación de cambio de Rol Técnico',
    LaborRoleModelApplication: 'Aplicación de cambio de Rol Laboral',
    PermissionModelApplication: 'Aplicación de cambio de Permiso Técnico',
    AgileRoleModelApplication: 'Aplicación de cambio de Rol Ágil',
    AgileStructureModelApplication: 'Aplicación de cambio de Estructura Ágil',
    PersonAgileRoleAssignmentApplication: 'Asignación de Rol Ágil a identidad',
    PersonAgileRoleAssignmentRemoval: 'Retiro de Rol Ágil de identidad',
    AgilePersonLifecycle: 'Cambio de identidad en organización ágil',
    OrganizationUnitPositionLifecycle: 'Cambio de posición en Unidad Organizacional',
    FormalOrganizationLifecycle: 'Cambio de organización formal',
    TechnicalCatalogLifecycle: 'Cambio de catálogo técnico',
    OperationalCatalogLifecycle: 'Cambio de catálogo operativo',
    AccessModelReconciliation: 'Reconciliación del modelo de acceso',
    AccountRecipientRetentionReview: 'Revisión de vínculos de Cuentas receptoras',
    AccessModelPersonReconciliation: 'Reconciliación individual del acceso de la Identidad',
    LogicalAccountRequirement: 'Registro de necesidad de Cuenta lógica',
    ResolveLogicalAccountRequirement: 'Resolución de Cuenta lógica',
    AccessRemediationExecution: 'Ejecución gobernada de acceso',
    AccessRemediationObservation: 'Consulta posterior de acceso sin modificaciones',
    ConnectorRead: 'Lectura de conector',
    'CertificationCampaign.Execute': 'Ejecución de campaña de certificación',
    'CertificationCampaign.RetryFailedSources': 'Reintento de fuentes fallidas de certificación',
    'CertificationCampaign.RemediateRun': 'Generación de remediaciones de certificación',
    'system.queue.smoke-test': 'Diagnóstico de cola de trabajos',
    'test-data.load': 'Carga del escenario de datos de prueba',
    'test-data.activate': 'Activación del escenario de datos de prueba',
    'test-data.deactivate': 'Desactivación del escenario de datos de prueba',
    'test-data.remove': 'Eliminación del escenario de datos de prueba',
  };
  return typeof map[jobType] === 'string'
    ? map[jobType]
    : jobType
      ? `Tipo de trabajo no reconocido (${jobType})`
      : 'Sin tipo de trabajo registrado';
}

export interface WorkerOperationTitleSource {
  operationLabel?: string | null;
  jobType: string;
  status?: string;
  payloadJson?: string | null;
}

function certificationCampaignName(payloadJson: string | null | undefined): string | undefined {
  if (!payloadJson) return undefined;

  try {
    const payload = JSON.parse(payloadJson) as Record<string, unknown>;
    const value = payload.campaignName ?? payload.CampaignName;
    return typeof value === 'string' && value.trim() ? value.trim() : undefined;
  } catch {
    return undefined;
  }
}

export function workerOperationTitle(item: WorkerOperationTitleSource): string {
  if (item.jobType !== 'CertificationCampaign.Execute') {
    return item.operationLabel || translateJobType(item.jobType);
  }

  const campaignName = certificationCampaignName(item.payloadJson);
  const campaign = campaignName
    ? `campaña de certificación “${campaignName}”`
    : 'campaña de certificación';

  switch (item.status) {
    case 'Running':
      return `Ejecutando ${campaign}`;
    case 'Completed':
      return `${campaign.charAt(0).toUpperCase()}${campaign.slice(1)} ejecutada`;
    case 'Failed':
      return `Error al ejecutar ${campaign}`;
    case 'Cancelled':
      return `Ejecución cancelada de ${campaign}`;
    case 'Paused':
      return `Ejecución pausada de ${campaign}`;
    default:
      return `Ejecución de ${campaign}`;
  }
}

export function isGenericCertificationProgressMessage(
  item: WorkerOperationTitleSource,
  progressMessage: string | null | undefined
): boolean {
  if (item.jobType !== 'CertificationCampaign.Execute') return false;

  return progressMessage?.trim() === 'Ejecutar campaña de certificación';
}

export function translateStatus(status: string): string {
  const map: Record<string, string> = {
    Queued: 'En cola',
    Scheduled: 'Programado',
    Running: 'En ejecución',
    Paused: 'Pausado',
    Retry: 'Reintento programado',
    Completed: 'Completado',
    Failed: 'Fallido',
    Cancelled: 'Cancelado',
    Rejected: 'Rechazado',
    Created: 'Solicitado',
    PendingApproval: 'Pendiente de aprobación',
    Approved: 'Aprobado',
    PendingExecution: 'Pendiente de ejecución',
    PendingResolution: 'Pendiente de resolver identidad',
    PendingObservation: 'Pendiente de consultar el acceso externo',
    PendingVerification: 'Pendiente de verificación',
    VerificationPending: 'Pendiente de verificación',
    Verified: 'Verificado',
    Executed: 'Ejecutado',
    Closed: 'Cerrado',
    Deleted: 'Eliminado',
    Requested: 'Solicitado',
    Acknowledged: 'Confirmado',
    Pending: 'Pendiente',
    Online: 'En línea',
    Offline: 'Fuera de línea',
    Idle: 'Disponible',
    Standby: 'En espera de capacidad',
    Active: 'Activo',
    Inactive: 'Inactivo',
  };
  return typeof map[status] === 'string'
    ? map[status]
    : status
      ? `Estado no reconocido (${status})`
      : 'Sin estado registrado';
}

export function translateAction(action: string): string {
  const map: Record<string, string> = {
    retry: 'Reintento',
    pause: 'Pausa',
    resume: 'Reanudación',
    cancel: 'Cancelación',
    observe: 'Consulta sin modificaciones',
    reload: 'Aplicar configuración',
    'restart-service': 'Reinicio de servicio',
  };
  return map[action] ?? action;
}

export function translateCommandType(commandType: string): string {
  const map: Record<string, string> = {
    pause: 'Pausar procesamiento',
    resume: 'Reanudar procesamiento',
    reload: 'Aplicar configuración',
    'restart-service': 'Reinicio seguro',
    Pause: 'Pausar procesamiento',
    Resume: 'Reanudar procesamiento',
    Reload: 'Aplicar configuración',
    ReloadConfiguration: 'Aplicar configuración',
    RestartService: 'Reinicio seguro',
    StopService: 'Detener servicio',
  };
  return map[commandType] ?? commandType;
}

export function translateLogLevel(level: string): string {
  const map: Record<string, string> = {
    Information: 'Información',
    Warning: 'Advertencia',
    Error: 'Error',
    Debug: 'Depuración',
    Trace: 'Traza',
    Critical: 'Crítico',
  };
  return map[level] ?? level;
}
