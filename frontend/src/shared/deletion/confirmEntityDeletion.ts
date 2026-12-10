import { sataxisConfirm } from '@/features/dialogs/SataxisDialogs';
import type { ActionExecutionMode } from '@/features/access-approval-policy/domain/accessApprovalPolicyTypes';

export interface ConfirmEntityDeletionOptions {
  /** Modo de ejecución resuelto por la política efectiva. */
  mode: ActionExecutionMode;
  /** Título explícito de la ventana de diálogo (ej: "Eliminar rol laboral") */
  title: string;
  /** Nombre o identificador visible del elemento (ej: item.name) */
  itemName?: string;
  /**
   * Frase del sujeto para modo gobernado (ej: "del rol laboral", "de la posición").
   * Produce: "¿Solicitar la eliminación del rol laboral "Admin"?"
   * Si no se indica, usa simplemente: "¿Solicitar la eliminación de "Admin"?"
   */
  governedEntityPhrase?: string;
  /**
   * Frase del sujeto para modo inmediato (ej: "el rol laboral", "la posición").
   * Produce: "¿Eliminar el rol laboral "Admin"?"
   * Si no se indica, usa simplemente: "¿Eliminar "Admin"?"
   */
  immediateEntityPhrase?: string;
  /** Mensaje completo personalizado para modo gobernado (omite la plantilla) */
  governedMessage?: string;
  /** Mensaje completo personalizado para modo inmediato (omite la plantilla) */
  immediateMessage?: string;
  /** Si la eliminación en modo gobernado requiere aprobaciones */
  requiresApproval?: boolean;
  /** Descripción de aprobaciones requeridas (ej: "1 aprobación(es)") */
  approvalLabel?: string;
  /** Texto del botón confirmar (por defecto conserva el verbo básico 'Eliminar') */
  confirmLabel?: string;
  /** Texto del botón cancelar (por defecto 'Cancelar') */
  cancelLabel?: string;
  /** Tono del botón de acción (por defecto 'danger') */
  tone?: 'primary' | 'danger';
}

/**
 * Encapsula la confirmación modal para eliminación de entidades en SATAxis.
 * Sin heurísticas ni parsing frágil: recibe textos y títulos explícitos y tipados.
 */
export async function confirmEntityDeletion({
  mode,
  title,
  itemName,
  governedEntityPhrase,
  immediateEntityPhrase,
  governedMessage,
  immediateMessage,
  requiresApproval = false,
  approvalLabel,
  confirmLabel,
  cancelLabel = 'Cancelar',
  tone = 'danger',
}: ConfirmEntityDeletionOptions): Promise<boolean> {
  const governed = mode === 'Governed';
  const nameSuffix = itemName ? `"${itemName}"` : '';

  let message: string;
  if (governed) {
    if (governedMessage) {
      message = governedMessage;
    } else {
      const target = governedEntityPhrase
        ? `${governedEntityPhrase} ${nameSuffix}`.trim()
        : (nameSuffix ? `de ${nameSuffix}` : '');
      const approvalText = requiresApproval && approvalLabel ? ` Requiere ${approvalLabel}.` : '';
      const tail = requiresApproval
        ? 'Seguirá disponible hasta completar las aprobaciones y hasta que el Worker aplique la tarea.'
        : 'Seguirá vigente hasta que el Worker aplique la tarea.';
      message = `¿Solicitar la eliminación ${target}?${approvalText} ${tail}`;
    }
  } else {
    if (immediateMessage) {
      message = immediateMessage;
    } else {
      const target = immediateEntityPhrase
        ? `${immediateEntityPhrase} ${nameSuffix}`.trim()
        : nameSuffix;
      message = `¿Eliminar ${target}?`;
    }
  }

  const computedConfirmLabel = confirmLabel ?? 'Eliminar';

  return sataxisConfirm(message, {
    title,
    confirmLabel: computedConfirmLabel,
    cancelLabel,
    tone,
  });
}

export default confirmEntityDeletion;
