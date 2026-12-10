import type { ReactNode } from 'react';
import { Pill, type PillVariant } from '@/shared/ui/Pill/Pill';
import { formatUtcInSystemTimeZone } from '@/services/systemTimeZone';
import { safeJson } from './scheduledJobSchedule';
import type { ScheduleType, WeekDay } from './scheduledJob.types';

export interface ProcessDefinition {
  nombre: string;
  descripcion: string;
  modulo: string;
}

export const processDefinitions: Record<string, ProcessDefinition> = {
  CONNECTOR_READ_ALL: {
    nombre: 'Lectura de conectores',
    descripcion: 'Obtiene cuentas, grupos, roles y permisos reales desde las fuentes configuradas.',
    modulo: 'Conectores y accesos efectivos',
  },
  IDENTITY_SOURCE_IMPORT: {
    nombre: 'Carga de Identidades y estructura',
    descripcion: 'Actualiza identidades, estructura organizativa, posiciones laborales, responsables y cuentas base desde la fuente de origen.',
    modulo: 'Conectores y Identidades',
  },
  ACCESS_RECONCILIATION: {
    nombre: 'Evaluación de desvíos',
    descripcion: 'Compara el modelo esperado vigente contra accesos reales y genera desvíos pendientes de revisión.',
    modulo: 'Centro de certificación',
  },
  CERTIFICATION_EXECUTION: {
    nombre: 'Certificación de accesos',
    descripcion: 'Ejecuta campañas programadas por aplicación, Plataforma Técnica, identidad, rol, permiso, cuenta o estructura organizativa.',
    modulo: 'Centro de certificación',
  },
  REPORT_GENERATION: {
    nombre: 'Generación de reportes',
    descripcion: 'Ejecuta reportes programados y guarda su resultado para auditoría.',
    modulo: 'Reportes y auditoría',
  },
  EVIDENCE_RETENTION: {
    nombre: 'Retención de evidencias',
    descripcion: 'Aplica la política de conservación sobre evidencias, logs y resultados históricos.',
    modulo: 'Auditoría y evidencias',
  },
};

export const weekDayOptions: Array<{ value: WeekDay; label: string }> = [
  { value: 'MON', label: 'Lunes' },
  { value: 'TUE', label: 'Martes' },
  { value: 'WED', label: 'Miércoles' },
  { value: 'THU', label: 'Jueves' },
  { value: 'FRI', label: 'Viernes' },
  { value: 'SAT', label: 'Sábado' },
  { value: 'SUN', label: 'Domingo' },
];

export function definitionFor(row: { code?: string; name?: string; jobType?: string }): ProcessDefinition {
  const code = String(row.code ?? '');
  return (
    processDefinitions[code] ?? {
      nombre: String(row.name ?? 'Proceso programado'),
      descripcion: processTypeDescription(String(row.jobType ?? '')),
      modulo: moduleForType(String(row.jobType ?? '')),
    }
  );
}

export function processTypeDescription(type: string): string {
  const map: Record<string, string> = {
    ConnectorRead: 'Proceso de lectura y normalización de accesos desde conectores.',
    IdentityImport: 'Proceso de carga de Identidades y estructura desde la fuente de origen.',
    Reconciliation: 'Proceso de conciliación entre modelo esperado y accesos reales.',
    Certification: 'Proceso programado de certificación de accesos contra modelo esperado vigente, conectores y alcance definido.',
    Report: 'Proceso de generación de reportes.',
    EvidenceRetention: 'Proceso de retención y limpieza de evidencias.',
  };
  return map[type] ?? 'Proceso operativo programable de la instalación.';
}

export function resultLocationFor(row: { jobType?: string; code?: string }): string {
  const type = String(row.jobType ?? row.code ?? '');
  if (type.includes('Certification') || type.includes('CERT')) return 'Campañas, desvíos detectados y reportes';
  if (type.includes('Connector')) return 'Conectores, accesos efectivos y auditoría';
  if (type.includes('Report')) return 'Historial de reportes';
  if (type.includes('Reconciliation')) return 'Desvíos detectados y gobierno de cambios';
  return 'Bitácora de procesos programados y auditoría';
}

export function moduleForType(type: string): string {
  const map: Record<string, string> = {
    ConnectorRead: 'Conectores',
    IdentityImport: 'Identidades',
    Reconciliation: 'Centro de certificación',
    Certification: 'Centro de certificación',
    Report: 'Reportes y auditoría',
    EvidenceRetention: 'Auditoría y evidencias',
  };
  return map[type] ?? 'Configuración';
}

export function jobTypeLabel(type?: string): string {
  if (!type) return '-';
  const map: Record<string, string> = {
    // Procesos programados / batch del catálogo
    ConnectorRead: 'Lectura de conectores',
    CONNECTOR_READ: 'Lectura de conectores',
    CONNECTOR_READ_ALL: 'Lectura de conectores',
    IdentityImport: 'Carga de Identidades y estructura',
    IdentitySourceImport: 'Carga de Identidades y estructura',
    IDENTITY_SOURCE_IMPORT: 'Carga de Identidades y estructura',
    Reconciliation: 'Evaluación de desvíos',
    AccessModelReconciliation: 'Evaluación de desvíos',
    AccountRecipientRetentionReview: 'Revisión de vínculos de Cuentas receptoras',
    ACCESS_RECONCILIATION: 'Evaluación de desvíos',
    AccessModelPersonReconciliation: 'Evaluación de desvíos por identidad',
    Certification: 'Certificación de accesos',
    CertificationExecution: 'Certificación de accesos',
    CertificationCampaign: 'Campaña de certificación',
    CERTIFICATION_EXECUTION: 'Certificación de accesos',
    Report: 'Generación de reportes',
    ReportGeneration: 'Generación de reportes',
    REPORT_GENERATION: 'Generación de reportes',
    EvidenceRetention: 'Retención de evidencias',
    EVIDENCE_RETENTION: 'Retención de evidencias',
    ScheduledJob: 'Proceso programado',
    Notification: 'Notificación',
    // Operaciones del Worker / cola
    GrantPermission: 'Alta técnica de permiso',
    RevokePermission: 'Baja técnica de permiso',
    LaborRoleAssignment: 'Asignación de rol laboral',
    LaborRoleRemoval: 'Baja de rol laboral',
    LaborRoleModelApplication: 'Aplicación de rol laboral',
    RoleModelApplication: 'Aplicación de rol técnico',
    PositionModelApplication: 'Aplicación de posición laboral',
    PermissionModelApplication: 'Aplicación de permiso técnico',
    AgileRoleModelApplication: 'Aplicación de rol agile',
    AgileStructureModelApplication: 'Aplicación de estructura agile',
    PersonAgileRoleAssignmentApplication: 'Asignación de rol agile',
    PersonAgileRoleAssignmentRemoval: 'Retiro de rol agile',
    AgilePersonLifecycle: 'Ciclo de vida agile de identidad',
    OrganizationUnitPositionLifecycle: 'Puesto en unidad organizativa',
    FormalOrganizationLifecycle: 'Estructura formal',
    TechnicalCatalogLifecycle: 'Catálogo técnico',
    OperationalCatalogLifecycle: 'Catálogo operativo',
    AccessRemediationExecution: 'Ejecución gobernada de acceso',
    AccessRemediationObservation: 'Consulta de acceso sin cambios',
    'CertificationCampaign.Execute': 'Ejecución de campaña de certificación',
    'CertificationCampaign.RetryFailedSources': 'Reintento de fuentes de certificación',
    'CertificationCampaign.RemediateRun': 'Remediación de campaña de certificación',
  };

  return map[type] ?? type;
}

export function scheduleTypeLabel(value: unknown): string {
  const map: Record<string, string> = {
    Manual: 'Manual',
    Once: 'Una vez',
    Hourly: 'Por hora',
    Daily: 'Diaria',
    Weekly: 'Semanal',
    Monthly: 'Mensual',
    Quarterly: 'Trimestral',
    Cron: 'Programación avanzada',
    Programada: 'Programada',
  };
  const type = String(value ?? 'Manual');
  return map[type] ?? type;
}

export const WEEK_DAY_LABELS: Record<string, string> = {
  MON: 'Lunes',
  TUE: 'Martes',
  WED: 'Miércoles',
  THU: 'Jueves',
  FRI: 'Viernes',
  SAT: 'Sábado',
  SUN: 'Domingo',
};

export const WEEK_DAY_SHORT_LABELS: Record<string, string> = {
  MON: 'Lun',
  TUE: 'Mar',
  WED: 'Mié',
  THU: 'Jue',
  FRI: 'Vie',
  SAT: 'Sáb',
  SUN: 'Dom',
};

const DAY_ORDER = ['MON', 'TUE', 'WED', 'THU', 'FRI', 'SAT', 'SUN'];

export function formatWeekDays(days?: unknown[], short = true): string {
  if (!Array.isArray(days) || days.length === 0) return '';
  const normalized = days.map(d => String(d).trim().toUpperCase());
  const sorted = [...normalized].sort(
    (a, b) => DAY_ORDER.indexOf(a) - DAY_ORDER.indexOf(b),
  );

  if (sorted.length === 7) {
    return 'Todos los días';
  }
  if (sorted.length === 5 && sorted.join(',') === 'MON,TUE,WED,THU,FRI') {
    return short ? 'Lun a Vie' : 'Lunes a Viernes';
  }
  if (sorted.length === 2 && sorted.join(',') === 'SAT,SUN') {
    return short ? 'Sáb y Dom' : 'Sábados y Domingos';
  }

  return sorted
    .map(key => (short ? (WEEK_DAY_SHORT_LABELS[key] ?? key) : (WEEK_DAY_LABELS[key] ?? key)))
    .join(', ');
}

export interface SchedulePresentation {
  primary: string;
  secondary?: string;
  tooltip: string;
}

export function getSchedulePresentation(row: {
  scheduleType?: ScheduleType | string;
  parametersJson?: string;
  cronExpression?: string;
}): SchedulePresentation {
  const params = safeJson(row.parametersJson);
  const type = String(row.scheduleType ?? 'Manual');
  const label = scheduleTypeLabel(type);
  const startTime = params.startTime ? String(params.startTime) : '';
  const timeFormatted = startTime ? `${startTime} hs` : '';

  switch (type) {
    case 'Manual':
      return {
        primary: label,
        secondary: 'A demanda',
        tooltip: 'Ejecución manual a demanda (sin programación automática)',
      };

    case 'Weekly': {
      const daysShort = formatWeekDays(params.daysOfWeek as unknown[], true);
      const daysFull = formatWeekDays(params.daysOfWeek as unknown[], false);
      const secondary = [daysShort, timeFormatted].filter(Boolean).join('   ');
      return {
        primary: label,
        secondary: secondary || undefined,
        tooltip: startTime
          ? `Semanal: cada ${daysFull || 'día programado'} a las ${startTime} hs`
          : `Semanal: cada ${daysFull || 'día programado'}`,
      };
    }

    case 'Monthly': {
      const day = params.dayOfMonth ? `Día ${String(params.dayOfMonth)}` : '';
      const secondary = [day, timeFormatted].filter(Boolean).join('   ');
      return {
        primary: label,
        secondary: secondary || undefined,
        tooltip: params.dayOfMonth
          ? `Mensual: el día ${String(params.dayOfMonth)} de cada mes${startTime ? ` a las ${startTime} hs` : ''}`
          : `Ejecución mensual${startTime ? ` a las ${startTime} hs` : ''}`,
      };
    }

    case 'Quarterly': {
      const day = params.dayOfMonth ? `Día ${String(params.dayOfMonth)}` : '';
      const secondary = [day, timeFormatted].filter(Boolean).join('   ');
      return {
        primary: label,
        secondary: secondary || undefined,
        tooltip: params.dayOfMonth
          ? `Trimestral: el día ${String(params.dayOfMonth)} del trimestre${startTime ? ` a las ${startTime} hs` : ''}`
          : `Ejecución trimestral${startTime ? ` a las ${startTime} hs` : ''}`,
      };
    }

    case 'Daily': {
      return {
        primary: label,
        secondary: timeFormatted || 'Todos los días',
        tooltip: startTime
          ? `Diaria: todos los días a las ${startTime} hs`
          : 'Ejecución diaria programada',
      };
    }

    case 'Once': {
      const date = params.startDate ? String(params.startDate) : '';
      const secondary = [date, timeFormatted].filter(Boolean).join('   ');
      return {
        primary: label,
        secondary: secondary || undefined,
        tooltip: secondary
          ? `Ejecución única programada para ${secondary}`
          : 'Ejecución única programada',
      };
    }

    case 'Hourly': {
      const interval = params.intervalHours ? `Cada ${String(params.intervalHours)} hs` : 'Cada hora';
      return {
        primary: label,
        secondary: interval,
        tooltip: `Ejecución periódica ${interval.toLowerCase()}`,
      };
    }

    case 'Cron': {
      const cron = row.cronExpression || (params.cronExpression ? String(params.cronExpression) : '');
      return {
        primary: label,
        secondary: cron || undefined,
        tooltip: cron ? `Expresión cron: ${cron}` : 'Programación basada en expresión cron',
      };
    }

    default:
      return {
        primary: label,
        secondary: timeFormatted || undefined,
        tooltip: `${label}${timeFormatted ? `   ${timeFormatted}` : ''}`,
      };
  }
}

export function scheduleLabel(row: {
  scheduleType?: ScheduleType | string;
  parametersJson?: string;
  cronExpression?: string;
}): string {
  const { primary, secondary } = getSchedulePresentation(row);
  return secondary ? `${primary}   ${secondary}` : primary;
}

export function scheduledStatusText(value: unknown, enabled = true, deletionPending = false): string {
  if (deletionPending) return 'Eliminación pendiente';
  const text = enabled ? String(value ?? 'Idle') : 'Disabled';
  const map: Record<string, string> = {
    Idle: 'En espera',
    Queued: 'En cola',
    Scheduled: 'Programado',
    Ready: 'Listo para ejecutar',
    Running: 'En ejecución',
    Completed: 'Completado',
    CompletedWithWarnings: 'Completado con advertencias',
    Failed: 'Fallido',
    Paused: 'Pausado',
    Disabled: 'Deshabilitado',
    Cancelled: 'Cancelado',
    Retry: 'En reintento',
  };
  return map[text] ?? text;
}

export function statusPillVariant(status: string, enabled = true): PillVariant {
  if (!enabled || status === 'Disabled') return 'slate';
  return 'slate';
}

export function statusGlowColor(status: string, enabled = true): string {
  if (!enabled || status === 'Disabled') return 'slate';
  switch (status) {
    case 'Completed':
      return 'emerald';
    case 'Failed':
      return 'rose';
    case 'CompletedWithWarnings':
    case 'Paused':
      return 'amber';
    case 'Retry':
    case 'Running':
    case 'Scheduled':
    case 'Ready':
      return 'blue';
    case 'Idle':
    case 'Cancelled':
    default:
      return 'slate';
  }
}

export function ScheduledStatusPill({ status, enabled = true, deletionPending = false }: { status: unknown; enabled?: boolean; deletionPending?: boolean }): ReactNode {
  const rawStatus = enabled ? String(status ?? 'Idle') : 'Disabled';
  const label = scheduledStatusText(rawStatus, enabled, deletionPending);
  const glow = deletionPending ? 'amber' : statusGlowColor(rawStatus, enabled);
  return (
    <Pill variant="slate" size="sm" showIcon glowColor={glow}>
      {label}
    </Pill>
  );
}

export function formatDateTime(value: unknown, timeZone: string): string {
  if (!value) return '-';
  return formatUtcInSystemTimeZone(String(value), timeZone);
}
