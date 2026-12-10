import { formatUtcInSystemTimeZone } from '@/services/systemTimeZone';
import { formatOperationReasonOrigin } from '@/shared/governed-operations/operationReasonPresentation';
import { sataxisAlert, sataxisPrompt } from '@/features/dialogs/SataxisDialogs';
import {
  displayUser,
  formatAction,
  formatEntity,
  formatResult,
  severityLabels,
  type AuditLog,
} from './auditModel';

export async function copyAuditSupportDetail(row: AuditLog, displayTimeZone: string) {
  const text = [
    `Código de evento: ${row.eventCode || '-'}`,
    `Código de error: ${row.errorCode || '-'}`,
    `Correlación técnica: ${row.correlationId || '-'}`,
    `Usuario: ${displayUser(row.username)}`,
    `Fecha: ${formatUtcInSystemTimeZone(row.timestamp, displayTimeZone)} (${displayTimeZone})`,
    `Acción: ${formatAction(row.action, row.isPersonCreationReservation)}`,
    `Entidad: ${formatEntity(row.targetEntityType)}`,
    `Resultado: ${formatResult(row.result)}`,
    `Severidad: ${severityLabels[row.severity ?? 'I'] ?? row.severity ?? '-'}`,
    row.httpMethod || row.requestPath ? `Solicitud: ${[row.httpMethod, row.requestPath].filter(Boolean).join(' ')}` : '',
    row.source ? `Fuente: ${row.source}` : '',
    row.message ? `Mensaje: ${row.message}` : '',
    row.justification || row.reasonPresentation ? `${row.reasonPresentation ? 'Motivo' : 'Justificación'}: ${row.justification?.trim() || 'Sin motivo registrado'}` : '',
    row.reasonPresentation ? `Procedencia del Motivo: ${formatOperationReasonOrigin(row.reasonPresentation.origin)}` : '',
    row.reasonPresentation?.initiator ? `Iniciador del cambio: ${row.reasonPresentation.initiator}` : '',
    row.reasonPresentation?.author ? `Autor del Motivo: ${row.reasonPresentation.author}` : '',
    row.reasonPresentation?.originTaskId ? `Tarea de origen: ${row.reasonPresentation.originTaskId}` : '',
  ].filter(Boolean).join('\n');

  try {
    if (navigator.clipboard?.writeText) await navigator.clipboard.writeText(text);
    else {
      const textarea = document.createElement('textarea');
      textarea.value = text;
      textarea.setAttribute('readonly', 'true');
      textarea.style.position = 'fixed';
      textarea.style.opacity = '0';
      document.body.appendChild(textarea);
      textarea.select();
      const copied = document.execCommand('copy');
      textarea.remove();
      if (!copied) throw new Error('El navegador no confirmó la copia.');
    }
    await sataxisAlert('Detalle copiado para soporte.', { title: 'Copia completada' });
  } catch {
    await sataxisPrompt('Copie manualmente este detalle para soporte:', text, { title: 'Detalle para soporte', confirmLabel: 'Cerrar' });
  }
}
