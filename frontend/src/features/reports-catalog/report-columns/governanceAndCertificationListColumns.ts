import type { ReportColumn } from '../reportsCatalogTypes';

export const accessChangeTaskListColumns = [
  { key: 'operacion', label: 'Tipo de operación', required: true },
  { key: 'id_publico', label: 'ID público' },
  { key: 'accion', label: 'Acción' },
  { key: 'entidad', label: 'Entidad' },
  { key: 'progreso', label: 'Progreso' },
  { key: 'creado', label: 'Solicitada' },
  { key: 'inicio', label: 'Inicio' },
  { key: 'estado', label: 'Estado' },
] satisfies ReportColumn[];

export const accessRemediationTaskListColumns = [
  { key: 'operacion', label: 'Tipo de operación', required: true },
  { key: 'numero_tarea', label: 'Número de tarea' },
  { key: 'persona', label: 'Identidad' },
  { key: 'cuenta', label: 'Cuenta' },
  { key: 'aplicacion', label: 'Aplicación' },
  { key: 'acceso', label: 'Acceso' },
  { key: 'creado', label: 'Creada' },
  { key: 'vencimiento', label: 'Vencimiento' },
  { key: 'ejecutada', label: 'Ejecutada' },
  { key: 'verificada', label: 'Verificada' },
  { key: 'tareas_pendientes', label: 'Tareas pendientes', sortable: false },
  { key: 'estado', label: 'Estado' },
] satisfies ReportColumn[];

export const actionGovernancePolicyListColumns = [
  { key: 'nombre', label: 'Nombre', required: true },
  { key: 'codigo', label: 'Código' },
  { key: 'entidad', label: 'Entidad' },
  { key: 'operacion', label: 'Operación' },
  { key: 'modo_ejecucion', label: 'Ejecución' },
  { key: 'requisitos', label: 'Requisitos' },
  { key: 'tareas_pendientes', label: 'Tareas pendientes', sortable: false },
  { key: 'estado', label: 'Estado' },
] satisfies ReportColumn[];

export const accessGovernancePolicyListColumns = [
  { key: 'nombre', label: 'Nombre', required: true },
  { key: 'codigo', label: 'Código' },
  { key: 'alcance', label: 'Alcance' },
  { key: 'requisitos', label: 'Requisitos' },
  { key: 'otorgamiento', label: 'Otorgamiento' },
  { key: 'revocacion', label: 'Revocación' },
  { key: 'creado', label: 'Fecha creación' },
  { key: 'modificado', label: 'Fecha modificación' },
  { key: 'criticidad', label: 'Criticidad', valueDomain: 'Criticality' },
  { key: 'tareas_pendientes', label: 'Tareas pendientes', sortable: false },
  { key: 'estado', label: 'Estado' },
] satisfies ReportColumn[];

export const certificationCampaignListColumns = [
  { key: 'nombre', label: 'Nombre', required: true },
  { key: 'codigo', label: 'Código' },
  { key: 'tipo', label: 'Tipo' },
  { key: 'modo_ejecucion', label: 'Modo de ejecución' },
  { key: 'creado', label: 'Creación' },
  { key: 'modificado', label: 'Modificación' },
  { key: 'tareas_pendientes', label: 'Tareas pendientes', sortable: false },
  { key: 'estado', label: 'Estado' },
] satisfies ReportColumn[];

export const certificationRunListColumns = [
  { key: 'campaña', label: 'Campaña', required: true },
  { key: 'codigo_campaña', label: 'Código de campaña' },
  { key: 'run_id', label: 'Ejecución' },
  { key: 'modo_ejecucion', label: 'Modo de ejecución' },
  { key: 'inicio_ejecucion', label: 'Inicio' },
  { key: 'fin_ejecucion', label: 'Fin' },
  { key: 'items_evaluados', label: 'Ítems evaluados' },
  { key: 'desvios_detectados', label: 'Desvíos detectados' },
  { key: 'estado', label: 'Estado' },
] satisfies ReportColumn[];

export const accessDeviationListColumns = [
  { key: 'deteccion', label: 'Desvío', required: true },
  { key: 'tipo', label: 'Tipo' },
  { key: 'persona', label: 'Identidad' },
  { key: 'cuenta', label: 'Cuenta' },
  { key: 'plataforma_tecnica', label: 'Plataforma Técnica' },
  { key: 'aplicacion', label: 'Aplicación' },
  { key: 'acceso', label: 'Acceso' },
  { key: 'criticidad', label: 'Criticidad', valueDomain: 'Criticality' },
  { key: 'detectado', label: 'Detectado' },
  { key: 'estado', label: 'Estado' },
] satisfies ReportColumn[];

export const accessPolicyExceptionListColumns = [
  { key: 'persona', label: 'Identidad', required: true },
  { key: 'cuenta', label: 'Cuenta' },
  { key: 'justificacion', label: 'Justificación' },
  { key: 'vencimiento', label: 'Vencimiento' },
  { key: 'creado', label: 'Creación' },
  { key: 'estado', label: 'Estado' },
] satisfies ReportColumn[];
