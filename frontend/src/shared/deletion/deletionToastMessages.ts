import type { ActionExecutionMode } from '@/features/access-approval-policy/domain/accessApprovalPolicyTypes';

export interface DeletionToastOptions<TResponse = any> {
  /** Modo de ejecución resuelto por la política efectiva. */
  mode: ActionExecutionMode;
  /** Nombre o identificador concreto del ítem a eliminar (ej: item.name) */
  itemName?: string;
  /** Frase del sujeto con artículo (ej: "el rol laboral", "la posición", "el centro de costo") */
  entityPhrase: string;
  /** Nombre de la entidad sin artículo para loading y título (ej: "rol laboral", "posición", "unidad") */
  entityName?: string;
  /** Frase de acción en participio pasado (ej: "eliminado ", "eliminada ") */
  actionPhrase?: string;
  /** Mensaje de loading personalizado */
  loadingMessage?: string;
  /** Mensaje de éxito personalizado o función con la respuesta */
  successMessage?: string | ((response: TResponse) => string);
  /** Mensaje de error personalizado */
  errorMessage?: string;
}

export interface DeletionToastMessages<TResponse = any> {
  loading: string;
  success: (response: TResponse) => string;
  errorMessage: string;
}

/**
 * Genera de forma estandarizada los mensajes de notificación (loading, success, error)
 * para operaciones de eliminación (Gobernadas o Inmediatas) en SATAxis.
 * Utiliza textos explícitos pasados por props (sin heurísticas gramaticales).
 */
export function createDeletionToastMessages<TResponse = any>({
  mode,
  itemName,
  entityPhrase,
  entityName,
  actionPhrase = 'eliminado',
  loadingMessage,
  successMessage,
  errorMessage,
}: DeletionToastOptions<TResponse>): DeletionToastMessages<TResponse> {
  const governed = mode === 'Governed';
  const nameSuffix = itemName ? ` "${itemName}"` : '';
  const labelWithoutArticle = entityName ?? entityPhrase.replace(/^(el|la|los|las)\s+/i, '');
  const capitalizedSubject = labelWithoutArticle.charAt(0).toUpperCase() + labelWithoutArticle.slice(1);
  const capitalizedPhrase = entityPhrase.charAt(0).toUpperCase() + entityPhrase.slice(1);

  const defaultSuccess = (response: any) => {
    if (governed) {
      if (response?.deleted === true) {
        return `${capitalizedSubject}${nameSuffix} ${actionPhrase}.`;
      }
      return `Solicitud creada. ${capitalizedPhrase}${nameSuffix} sigue vigente hasta que el Worker aplique la tarea.`;
    }
    return `${capitalizedSubject}${nameSuffix} ${actionPhrase}.`;
  };

  return {
    loading:
      loadingMessage ??
      (governed
        ? 'Creando solicitud de eliminación...'
        : `Eliminando ${labelWithoutArticle}...`),

    success: typeof successMessage === 'function'
      ? successMessage
      : typeof successMessage === 'string'
        ? () => successMessage
        : defaultSuccess,

    errorMessage:
      errorMessage ?? `Error al eliminar ${entityPhrase}`,
  };
}

export default createDeletionToastMessages;
