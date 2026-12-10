import type { ReportCode, ReportTableProfile } from './reportTableTypes';

const standardReportProfile = {
  horizontalNavigation: 'viewport',
  pinVisibleEdges: true,
} satisfies ReportTableProfile;

const auditLoginProfile = {
  pinnedColumns: { left: ['usuario'], right: ['resultado'] },
  columnLayouts: {
    fecha: { minWidth: 145, width: 145, flex: 0 },
    usuario: { minWidth: 210, flex: 1 },
    accion: { minWidth: 300, flex: 1.6 },
    ip: { minWidth: 180, width: 180, flex: 0 },
    resultado: { minWidth: 170, width: 170, flex: 0 },
  },
} satisfies ReportTableProfile;

const auditActivityProfile = {
  horizontalNavigation: 'viewport',
  emptyValue: '',
  pinnedColumns: {
    left: ['fecha', 'accion'],
    right: ['resultado'],
  },
  emphasizedColumns: ['accion'],
  columnPresenters: {
    accion: { presenter: 'auditAction' },
    categoria: { presenter: 'primaryText', secondaryKeys: ['modulo'] },
    entidad: { presenter: 'primaryText' },
    registro: { presenter: 'primaryText' },
    motivo: { presenter: 'longText' },
  },
  columnLayouts: {
    fecha: { minWidth: 145, width: 145, flex: 0 },
    accion: { minWidth: 245, width: 245, flex: 0 },
    usuario: { minWidth: 165, flex: 0.85 },
    solicitado_por: { minWidth: 165, flex: 0.85 },
    categoria: { minWidth: 190, flex: 0.85 },
    entidad: { minWidth: 180, flex: 0.95 },
    registro: { minWidth: 200, flex: 1.05 },
    campos_modificados: { minWidth: 190, flex: 1.05 },
    antes: { minWidth: 240, flex: 1.35 },
    despues: { minWidth: 240, flex: 1.35 },
    motivo: { minWidth: 190, flex: 1 },
    cambio: { minWidth: 260, flex: 1.4 },
    mensaje: { minWidth: 280, flex: 1.6 },
    resultado: { minWidth: 130, flex: 0.6, align: 'center' },
  },
} satisfies ReportTableProfile;

const certificationCampaignProfile = {
  pinnedColumns: { left: ['campaña'], right: ['resultado'] },
  columnLayouts: {
    inicio_ejecucion: { minWidth: 145, width: 145, flex: 0 },
    fin_ejecucion: { minWidth: 145, width: 145, flex: 0 },
    fecha: { minWidth: 145, width: 145, flex: 0 },
    campaña: { minWidth: 200, flex: 1.1 },
    tipo_fila: { minWidth: 140, flex: 0.75 },
    plataforma_tecnica: { minWidth: 150, flex: 0.85 },
    aplicacion: { minWidth: 180, flex: 1.15 },
    unidad_organizativa: { minWidth: 180, flex: 1.1 },
    posiciones_laborales: { minWidth: 170, flex: 1 },
    roles_laborales: { minWidth: 170, flex: 1 },
    persona: { minWidth: 160, flex: 1 },
    legajo: { minWidth: 110, flex: 0.6 },
    cuenta: { minWidth: 120, flex: 0.65 },
    rol_permiso: { minWidth: 180, flex: 1.1 },
    resultado: { minWidth: 220, flex: 1.25 },
    decision: { minWidth: 130, flex: 0.75 },
    duracion: { minWidth: 110, flex: 0.6 },
    correlacion_tecnica: { minWidth: 180, flex: 1 },
  },
} satisfies ReportTableProfile;

const accessComparisonProfile = {
  compose: 'accessComparison',
} satisfies ReportTableProfile;

export const reportTableProfiles = {
  APPROVAL_HISTORY: {
    emphasizedColumns: ['accion'],
    pinnedColumns: { left: ['solicitud', 'accion'], right: ['resultado_solicitud'] },
  },
  AUD_LOGIN: auditLoginProfile,
  AUD_ACTIVITY: auditActivityProfile,
  LOAD_EVENTS: {
    emphasizedColumns: ['accion'],
    pinnedColumns: { left: ['accion'], right: ['resultado'] },
  },
  CERT_CAMPAIGN_RESULTS: certificationCampaignProfile,
  CERT_DEVIATIONS: {
    emphasizedColumns: ['desvio'],
    pinnedColumns: { left: ['desvio'], right: ['estado'] },
  },
  LIST_PERSONS: {
    emphasizedColumns: ['nombre'],
    pinnedColumns: { left: ['nombre'], right: ['estado'] },
  },
  ORG_PERSONNEL_BY_POSITION: {
    emphasizedColumns: ['persona'],
    pinnedColumns: { left: ['legajo'], right: ['estado_laboral'] },
  },
  ORG_STRUCTURE: {
    emphasizedColumns: ['nombre'],
    pinnedColumns: { left: ['nombre'], right: ['estado'] },
  },
  ACCESS_BY_PERSON: {
    ...accessComparisonProfile,
    accessOwnerFirst: true,
    pinVisibleEdges: false,
    pinnedColumns: { left: ['cuenta'] },
  },
  ACCESS_BY_TECHNICAL_PLATFORM: {
    ...accessComparisonProfile,
    pinVisibleEdges: false,
    pinnedColumns: { left: ['plataforma_tecnica'] },
  },
  PLATFORM_CHANGE_EVIDENCE: {
    emphasizedColumns: ['cuenta', 'operacion'],
    columnLayouts: { verificacion: { minWidth: 220, flex: 1.1 } },
    pinVisibleEdges: false,
    pinnedColumns: { left: ['cuenta'] },
  },
  EXPECTED_MODEL: {
    emphasizedColumns: ['puesto'],
    pinnedColumns: { left: ['puesto'], right: ['estado'] },
  },
  SOD_CONFLICTS: { pinnedColumns: { left: ['regla'], right: ['estado'] } },
} satisfies Record<ReportCode, ReportTableProfile>;

function isReportCode(value: string): value is ReportCode {
  return Object.hasOwn(reportTableProfiles, value);
}

export function reportTableProfile(reportCode: string): ReportTableProfile {
  const normalized = reportCode.toUpperCase();
  if (normalized === 'LIST_SYS_USERS') return {
    ...standardReportProfile, columnPresenters: { nombre: { presenter: 'user' } },
  };
  return isReportCode(normalized)
    ? { ...standardReportProfile, ...reportTableProfiles[normalized] }
    : standardReportProfile;
}
