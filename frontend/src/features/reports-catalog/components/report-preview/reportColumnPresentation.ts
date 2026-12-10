import { reportUserColumnKeys } from '@/shared/ui/ReportUserCell/ReportUserCell';
import { isTrailingReportStatusColumn } from '../../reportCatalogModel';
import type { ReportColumn } from '../../reportsCatalogTypes';
import type { ReportColumnLayout, ReportColumnPresentation } from './reportTableTypes';

const sharedPresentationByKey: Readonly<Record<string, Partial<ReportColumnPresentation>>> = {
  fecha: { presenter: 'date' },
  creado: { presenter: 'date' },
  modificado: { presenter: 'date' },
  vencimiento: { presenter: 'date' },
  inicio_ejecucion: { presenter: 'date' },
  fin_ejecucion: { presenter: 'date' },
  alta: { presenter: 'date' },
  baja: { presenter: 'date' },
  ultimo_login: { presenter: 'date' },
  vence: { presenter: 'date' },
  finalizado: { presenter: 'date' },
  detectado: { presenter: 'date' },
  evidencia_fecha: { presenter: 'date' },
  fecha_solicitud: { presenter: 'date' },
  inicio_ciclo: { presenter: 'date' },
  fecha_resolucion: { presenter: 'date' },
  fecha_decision: { presenter: 'date' },
  fecha_verificacion: { presenter: 'date' },
  codigo: { presenter: 'technicalText' },
  error_code: { presenter: 'technicalText' },
  correlacion_tecnica: { presenter: 'technicalText' },
  solicitud: { presenter: 'publicId' },
  cola: { presenter: 'technicalText' },
  recurso: { presenter: 'technicalText' },
  id_externo_cuenta: { presenter: 'technicalText' },
  codigo_conector: { presenter: 'technicalText' },
  codigo_permiso: { presenter: 'technicalText' },
  huella_operacion: { presenter: 'technicalText' },
  privilegiada: { presenter: 'boolean' },
  tecnica: { presenter: 'boolean' },
  huerfana: { presenter: 'boolean' },
  requerido: { presenter: 'boolean' },
  permitido: { presenter: 'boolean' },
  prohibido: { presenter: 'boolean' },
  relaciones_completas: { presenter: 'boolean' },
  autoaprobacion: { presenter: 'boolean' },
  autoaprobacion_permitida: { presenter: 'boolean' },
  campaña: { presenter: 'primaryText', secondaryKeys: ['tipo_fila'] },
  persona: { presenter: 'primaryText', secondaryKeys: ['legajo', 'email'] },
  usuario: { presenter: 'primaryText', secondaryKeys: ['ip'] },
  cuenta: { presenter: 'primaryText' },
  rol_permiso: { presenter: 'primaryText', secondaryKeys: ['origen_acceso'] },
  nombre: { presenter: 'primaryText', secondaryKeys: ['codigo'] },
  desvio: { presenter: 'primaryText', secondaryKeys: ['tipo'] },
  regla: { presenter: 'primaryText' },
  puesto: { presenter: 'primaryText', secondaryKeys: ['tipo'] },
  plataforma_tecnica: { presenter: 'primaryText' },
  aplicacion: { presenter: 'primaryText' },
  plataforma: { presenter: 'primaryText', secondaryKeys: ['conector'] },
  unidad_organizativa: { presenter: 'primaryText', secondaryKeys: ['tipo_unidad_organizativa'] },
  posicion_principal: { presenter: 'primaryText' },
  empresa: { presenter: 'primaryText' },
  sucursal: { presenter: 'primaryText' },
  centro_costo: { presenter: 'primaryText' },
  padre: { presenter: 'primaryText' },
  conector: { presenter: 'primaryText' },
  objeto_tecnico: { presenter: 'primaryText' },
  tarea: { presenter: 'primaryText', secondaryKeys: ['cola'] },
  operacion: { presenter: 'primaryText', secondaryKeys: ['conector'] },
  accion: { presenter: 'primaryText', secondaryKeys: ['modulo'] },
  permiso: { presenter: 'primaryText', secondaryKeys: ['codigo_permiso'] },
  acceso_esperado: { presenter: 'primaryText', secondaryKeys: ['tipo'] },
  mensaje: { presenter: 'longText' },
  detalle_error: { presenter: 'longText' },
  descripcion: { presenter: 'longText' },
  recomendacion: { presenter: 'longText' },
  accion_recomendada: { presenter: 'longText' },
  evidencia: { presenter: 'longText' },
  justificacion: { presenter: 'longText' },
  detalle: { presenter: 'longText' },
  detalle_resultado: { presenter: 'longText' },
  detalle_verificacion: { presenter: 'longText' },
  error: { presenter: 'longText' },
  comando_consulta: { presenter: 'longText' },
  comando_alta: { presenter: 'longText' },
  comando_baja: { presenter: 'longText' },
  comando_validacion: { presenter: 'longText' },
  comando_reversion: { presenter: 'longText' },
  comparacion_accesos: { presenter: 'accessComparison' },
  roles_esperados: { presenter: 'accessList', accessKind: 'roles' },
  permisos_esperados: { presenter: 'accessList', accessKind: 'permisos' },
  roles_observados: { presenter: 'accessList', accessKind: 'roles' },
  permisos_observados: { presenter: 'accessList', accessKind: 'permisos' },
  campos_modificados: { presenter: 'auditChangeFields' },
  antes: { presenter: 'auditChangeValues' },
  despues: { presenter: 'auditChangeValues' },
  cambio: { presenter: 'longText' },
};

export function reportColumnPresentation(column: ReportColumn): ReportColumnPresentation {
  if (reportUserColumnKeys.has(column.key)) return { presenter: 'user' };
  const configured = sharedPresentationByKey[column.key];
  if (configured?.presenter) return { ...configured, presenter: configured.presenter };
  if (column.valueKind === 'Date' || column.valueKind === 'DateTime') return { presenter: 'date' };
  if (column.valueDomain === 'Criticality' || column.valueDomain === 'Severity') return { presenter: 'criticality' };
  if (column.valueKind === 'Boolean') return { presenter: 'boolean' };
  if (column.key === 'resultado' || isTrailingReportStatusColumn(column.key)) return { presenter: 'status' };
  if (column.technical || column.valueKind === 'Technical') return { presenter: 'technicalText' };
  return { presenter: 'text' };
}

export function reportColumnLayout(column: ReportColumn, presentation: ReportColumnPresentation): ReportColumnLayout {
  if (presentation.presenter === 'accessScope') return { minWidth: 210, flex: 1.15 };
  if (presentation.presenter === 'accessOwner') return { minWidth: 245, flex: 1.35 };
  if (presentation.presenter === 'expectedAccess' || presentation.presenter === 'observedAccess') return { minWidth: 260, flex: 1.5 };
  if (presentation.presenter === 'date') return { minWidth: 145, width: 145, flex: 0 };
  if (presentation.presenter === 'user') return { minWidth: 180, flex: 1.1 };
  if (presentation.presenter === 'criticality') return { minWidth: 120, flex: 0.65 };
  if (presentation.presenter === 'accessComparison') return { minWidth: 230, width: 230, flex: 0 };
  if (presentation.presenter === 'status') return {
    minWidth: column.key === 'resultado' ? 200 : 140,
    flex: column.key === 'resultado' ? 1.1 : 0.8,
    align: 'center',
  };
  if (presentation.presenter === 'boolean') return { minWidth: 140, flex: 0.8 };
  if (presentation.presenter === 'accessList') return { minWidth: 190, flex: 1.1 };
  if (presentation.presenter === 'auditChangeFields') return { minWidth: 190, flex: 1.05 };
  if (presentation.presenter === 'auditChangeValues') return { minWidth: 240, flex: 1.35 };
  if (presentation.presenter === 'longText') return { minWidth: 260, flex: 3.2 };
  if (presentation.presenter === 'primaryText') {
    if (column.key === 'accion' || column.key === 'operacion') return { minWidth: 210, flex: 1.45 };
    if (column.key === 'campaña') return { minWidth: 250, flex: 1.5 };
    return { minWidth: 175, flex: 1 };
  }
  if (column.key === 'correlacion_tecnica') return { minWidth: 210, flex: 1.35 };
  if (presentation.presenter === 'technicalText') return { minWidth: 145, flex: 0.8 };
  if (presentation.presenter === 'publicId') return { minWidth: 135, flex: 0.7 };
  if (column.key === 'ip') return { minWidth: 115, flex: 0.65 };
  return { minWidth: 130, flex: 0.85 };
}
