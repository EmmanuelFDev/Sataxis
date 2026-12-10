export interface ReportKpiPresentation {
  main: string;
  context?: string;
  emphasizeMain?: boolean;
}

interface CountPresentation {
  zeroContext: string;
  singular: string;
  plural: string;
}

const COUNT_PRESENTATIONS: Record<string, CountPresentation> = {
  filas: { zeroContext: 'registros', singular: 'registro', plural: 'registros' },
  identidades: { zeroContext: 'identidades', singular: 'identidad', plural: 'identidades' },
  personas: { zeroContext: 'identidades', singular: 'identidad', plural: 'identidades' },
  cuentas: { zeroContext: 'cuentas', singular: 'cuenta', plural: 'cuentas' },
  privilegiadas: { zeroContext: 'cuentas privilegiadas', singular: 'cuenta', plural: 'cuentas' },
  'plataformas técnicas': { zeroContext: 'plataformas alcanzadas', singular: 'plataforma', plural: 'plataformas' },
  'proveedores técnicos': { zeroContext: 'proveedores alcanzados', singular: 'proveedor', plural: 'proveedores' },
  operaciones: { zeroContext: 'operaciones', singular: 'operación', plural: 'operaciones' },
  remediaciones: { zeroContext: 'remediaciones', singular: 'remediación', plural: 'remediaciones' },
  pendientes: { zeroContext: 'casos pendientes', singular: 'caso', plural: 'casos' },
  ejecutadas: { zeroContext: 'remediaciones ejecutadas', singular: 'remediación', plural: 'remediaciones' },
  excepciones: { zeroContext: 'excepciones', singular: 'excepción', plural: 'excepciones' },
  'con evidencia': { zeroContext: 'casos con evidencia', singular: 'caso', plural: 'casos' },
  detecciones: { zeroContext: 'detecciones', singular: 'detección', plural: 'detecciones' },
  'críticos/altos': { zeroContext: 'hallazgos críticos o altos', singular: 'hallazgo', plural: 'hallazgos' },
  abiertos: { zeroContext: 'casos abiertos', singular: 'caso', plural: 'casos' },
  remediados: { zeroContext: 'casos remediados', singular: 'caso', plural: 'casos' },
  'ítems revisados': { zeroContext: 'ítems revisados', singular: 'ítem', plural: 'ítems' },
  'sin desvíos': { zeroContext: 'ítems sin desvíos', singular: 'ítem', plural: 'ítems' },
  'con desvío': { zeroContext: 'ítems con desvío', singular: 'ítem', plural: 'ítems' },
  'no evaluables': { zeroContext: 'ítems no evaluables', singular: 'ítem', plural: 'ítems' },
  eventos: { zeroContext: 'eventos', singular: 'evento', plural: 'eventos' },
  correctos: { zeroContext: 'eventos correctos', singular: 'evento', plural: 'eventos' },
  errores: { zeroContext: 'eventos con error', singular: 'evento', plural: 'eventos' },
  usuarios: { zeroContext: 'usuarios', singular: 'usuario', plural: 'usuarios' },
  módulos: { zeroContext: 'módulos', singular: 'módulo', plural: 'módulos' },
  'eventos de carga': { zeroContext: 'eventos de carga', singular: 'evento', plural: 'eventos' },
  completados: { zeroContext: 'eventos completados', singular: 'evento', plural: 'eventos' },
  'con error': { zeroContext: 'eventos con error', singular: 'evento', plural: 'eventos' },
  'filas/registros': { zeroContext: 'registros procesados', singular: 'registro', plural: 'registros' },
  advertencias: { zeroContext: 'advertencias', singular: 'advertencia', plural: 'advertencias' },
  activas: { zeroContext: 'identidades activas', singular: 'identidad', plural: 'identidades' },
  sucursales: { zeroContext: 'sucursales alcanzadas', singular: 'sucursal', plural: 'sucursales' },
  posiciones: { zeroContext: 'posiciones', singular: 'posición', plural: 'posiciones' },
  'roles laborales': { zeroContext: 'roles laborales', singular: 'rol', plural: 'roles' },
  'relación incompleta': { zeroContext: 'relaciones incompletas', singular: 'relación', plural: 'relaciones' },
  activos: { zeroContext: 'elementos activos', singular: 'elemento', plural: 'elementos' },
  empresas: { zeroContext: 'empresas', singular: 'empresa', plural: 'empresas' },
  'unidades organizativas': { zeroContext: 'unidades organizativas', singular: 'unidad', plural: 'unidades' },
  'reglas esperadas': { zeroContext: 'reglas esperadas', singular: 'regla', plural: 'reglas' },
  requeridas: { zeroContext: 'reglas requeridas', singular: 'regla', plural: 'reglas' },
  permitidas: { zeroContext: 'reglas permitidas', singular: 'regla', plural: 'reglas' },
  prohibidas: { zeroContext: 'reglas prohibidas', singular: 'regla', plural: 'reglas' },
  'criticidad alta': { zeroContext: 'reglas de criticidad alta', singular: 'regla', plural: 'reglas' },
  exportaciones: { zeroContext: 'exportaciones', singular: 'exportación', plural: 'exportaciones' },
  'tipos de reporte en página': { zeroContext: 'tipos de reporte', singular: 'tipo de reporte', plural: 'tipos de reporte' },
  'completadas en página': { zeroContext: 'exportaciones completadas', singular: 'exportación', plural: 'exportaciones' },
  'en proceso en página': { zeroContext: 'exportaciones en proceso', singular: 'exportación', plural: 'exportaciones' },
  'fallidas en página': { zeroContext: 'exportaciones fallidas', singular: 'exportación', plural: 'exportaciones' },
};

const APPROVAL_COUNTS: Record<string, CountPresentation> = {
  'solicitudes/ciclos': { zeroContext: 'solicitudes', singular: 'ciclo', plural: 'ciclos' },
  pendientes: { zeroContext: 'solicitudes pendientes', singular: 'solicitud', plural: 'solicitudes' },
  aprobadas: { zeroContext: 'solicitudes aprobadas', singular: 'solicitud', plural: 'solicitudes' },
  rechazadas: { zeroContext: 'solicitudes rechazadas', singular: 'solicitud', plural: 'solicitudes' },
  'filas de detalle': { zeroContext: 'decisiones registradas', singular: 'decisión', plural: 'decisiones' },
  solicitantes: { zeroContext: 'solicitantes', singular: 'solicitante', plural: 'solicitantes' },
};

export function reportKpiPresentation(reportCode: string, label: string, value: unknown): ReportKpiPresentation {
  const normalizedLabel = label.trim().toLocaleLowerCase('es-AR');
  const main = String(value ?? '').replace(/\u001F/g, ' · ');
  const countDefinition = reportCode === 'APPROVAL_HISTORY'
    ? APPROVAL_COUNTS[normalizedLabel] ?? COUNT_PRESENTATIONS[normalizedLabel]
    : COUNT_PRESENTATIONS[normalizedLabel];
  const count = /^\d+$/.test(main.trim()) ? Number(main) : Number.NaN;
  if (countDefinition && Number.isFinite(count)) {
    if (count === 0) return { main: 'Sin', context: countDefinition.zeroContext, emphasizeMain: false };
    return { main, context: count === 1 ? countDefinition.singular : countDefinition.plural };
  }
  if (/^0(?:[.,]0+)?%$/.test(main.trim())) {
    if (normalizedLabel === 'avance') return { main: 'Sin', context: 'avance', emphasizeMain: false };
    if (normalizedLabel === '% sin desvíos') return { main: 'Sin', context: 'ítems sin desvíos', emphasizeMain: false };
  }
  if (normalizedLabel === 'avance') return { main, context: 'completado' };
  if (normalizedLabel === '% sin desvíos') return { main, context: 'del total evaluado' };
  return { main };
}
