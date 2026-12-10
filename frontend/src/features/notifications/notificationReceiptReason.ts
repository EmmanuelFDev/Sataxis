const receiptReasonExplanations: Record<string, string> = {
  Solicitante: '',
  'Solicitante del cambio de acceso': 'Recibió esta notificación porque solicitó el cambio de acceso.',
  'Responsable de la remediación': 'Recibió esta notificación porque tiene asignada la remediación.',
  'Remediación de accesos': 'Recibió esta notificación porque puede gestionar la remediación de accesos.',
  'Administración de accesos': 'Recibió esta notificación porque puede administrar las tareas de acceso.',
  'Responsabilidad técnica': 'Recibió esta notificación porque tiene responsabilidad técnica sobre el recurso.',
  'Solicitante o responsable técnico': 'Recibió esta notificación porque solicitó el proceso o tiene responsabilidad técnica sobre él.',
  'Responsabilidad o destinatario configurado': 'Recibió esta notificación por su responsabilidad sobre el proceso o porque fue configurado como destinatario.',
  'Responsable técnico del Conector': 'Recibió esta notificación porque es responsable técnico del conector.',
  'Responsable técnico del Conector y de su Plataforma': 'Recibió esta notificación porque es responsable técnico del conector y de su plataforma.',
  'Responsable técnico de la Plataforma del Conector': 'Recibió esta notificación porque es responsable técnico de la plataforma del conector.',
};

// Funciones capturadas por CatalogResponsibilityNotice y AgileCatalogNotice.
// El nombre del destino forma parte de la evidencia: no se interpreta ni se recorta.
const catalogResponsibility = /^(Responsable anterior|Nuevo responsable|Responsable) ((técnico|funcional|de seguridad) de (Aplicación|Conector|Plataforma)|Tribe Owner|Producto de Squad|técnico de Squad|funcional de Squad|Chapter Lead|Community Lead|de Campaña de Certificación|de Matriz de Seguridad)( en .+)?: .+$/;
const catalogResponsibilityHeading = /^(Responsable anterior|Nuevo responsable|Responsable) ((técnico|funcional|de seguridad) de (Aplicación|Conector|Plataforma)|Tribe Owner|Producto de Squad|técnico de Squad|funcional de Squad|Chapter Lead|Community Lead|de Campaña de Certificación|de Matriz de Seguridad): /;
const processReceiptReasons = new Set([
  'Persona de la asignación Agile', 'Solicitante del lote de Excepciones',
  'Solicitante del proceso del Conector', 'Solicitante de la revisión del Desvío',
  'Solicitante del proceso', 'Responsable de gestionar el acceso',
  'Responsable anterior del Desvío', 'Responsable del Desvío',
  'Responsable de resolver el Requisito de Cuenta', 'Responsable de la ejecución de Certificación',
  'Solicitante de la importación de Matriz', 'Solicitante del reporte',
  'Solicitante de la operación de Certificación',
  'Aprobador del nivel activo',
]);

function presentReceiptReason(reason: string): string {
  const heading = catalogResponsibilityHeading.exec(reason)?.[0];
  // Sólo se sustituye el separador de la función; los nombres conservados quedan intactos.
  return heading && reason.slice(heading.length).includes(': ')
    ? `${heading.slice(0, -2)} — ${reason.slice(heading.length)}` : reason;
}

function isKnownReceiptReason(value: string): boolean {
  return value === 'Solicitante' || value === 'Solicitante del traslado original'
    || value === 'Solicitante de la programación cancelada'
    || value === 'Solicitante del cambio'
    || /^Solicitante del cambio de (Tipo de Unidad Organizativa|Centro de Costo|Proceso de Negocio|Empresa|Política de Cambio|Grupo de acceso del Sistema|Rol de acceso del Sistema|Usuario del Sistema)$/.test(value)
    || value.startsWith('Responsable de Unidad Organizativa: ') || value.startsWith('Responsable de Posición Laboral: ')
    || catalogResponsibility.test(value) || processReceiptReasons.has(value)
    || Boolean(receiptReasonExplanations[value]) || value.startsWith('Responsable técnico general:')
    || /^(Responsable anterior|Nuevo responsable) de (Unidad Organizativa|Posición Laboral)$/.test(value)
    || value === 'Persona afectada' || value.startsWith('Responsable de Unidad de ')
    || value.startsWith('Responsable de Posición de ');
}

export function notificationReceiptReasonText(reason: string): string {
  const normalized = reason.trim();
  if (!normalized) return '';
  if (receiptReasonExplanations[normalized]) return receiptReasonExplanations[normalized];
  if (normalized.startsWith('Responsable técnico general:') && !normalized.includes(';')) {
    return 'Recibió esta notificación porque es el responsable técnico general y no había otro responsable disponible.';
  }
  const organizationalReasons = normalized.split(';').map(value => value.trim());
  if (organizationalReasons.every(isKnownReceiptReason)) {
    return `Recibió esta notificación por estas funciones: ${organizationalReasons.map(presentReceiptReason).join('; ')}.`;
  }
  const completeReasons = organizationalReasons.slice(0, -1);
  if (normalized.endsWith('…') && completeReasons.length > 0 && completeReasons.every(isKnownReceiptReason)) {
    return `Recibió esta notificación por estas funciones: ${completeReasons.map(presentReceiptReason).join('; ')}. Detalle adicional abreviado: ${organizationalReasons.at(-1)}`;
  }
  return 'Recibió esta notificación porque fue seleccionado como destinatario.';
}

/** Sólo las funciones reconocidas por el contrato se convierten en lista. Un nombre libre nunca se adivina. */
export function notificationReceiptReasonPresentation(reason: string): { functions: string[]; abbreviated: string; text: string } {
  const normalized = reason.trim();
  const parts = normalized.split(';').map(value => value.trim());
  if (normalized && parts.every(isKnownReceiptReason))
    return { functions: parts.map(presentReceiptReason), abbreviated: '', text: '' };
  const complete = parts.slice(0, -1);
  if (normalized.endsWith('…') && complete.length > 0 && complete.every(isKnownReceiptReason))
    return { functions: complete.map(presentReceiptReason), abbreviated: parts.at(-1) ?? '', text: '' };
  return { functions: [], abbreviated: '', text: normalized
    ? `${notificationReceiptReasonText(reason)}\nDetalle de recepción registrado: ${normalized}` : '' };
}
