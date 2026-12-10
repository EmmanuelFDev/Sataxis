import { useCallback, useState } from 'react';
import { confirmEntityDeletion, createDeletionToastMessages } from '@/shared/deletion';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import type { LabItem } from './useLabItemsQuery';

export interface UseLabItemDeleteOptions {
  onDeleted?: (deletedItem: LabItem) => void;
}

/**
 * Hook de dominio para la eliminación de un LabItem con diálogo de confirmación y toast feedback.
 */
export function useLabItemDelete({ onDeleted }: UseLabItemDeleteOptions = {}) {
  const [isDeleting, setIsDeleting] = useState(false);
  const { notifyPromise } = useToastNotification();

  const handleDelete = useCallback(
    async (item: LabItem): Promise<boolean> => {
      const confirmed = await confirmEntityDeletion({
        mode: 'Immediate',
        title: 'Confirmar eliminación',
        itemName: item.title,
        immediateMessage: `¿Está seguro de que desea eliminar la tarea "${item.title}"? Esta acción no se puede deshacer.`,
      });

      if (!confirmed) return false;

      setIsDeleting(true);
      try {
        const deletePromise = (async () => {
          // Fake delay simulando petición de red al servidor
          await new Promise((resolve) => setTimeout(resolve, 800));

          // TODO: Reemplazar con DELETE /api/labitems/:id cuando exista el endpoint
          onDeleted?.(item);
          return item;
        })();

        await notifyPromise(
          deletePromise,
          createDeletionToastMessages({
            mode: 'Immediate',
            entityPhrase: 'la tarea',
            itemName: item.title,
            actionPhrase: 'eliminada correctamente',
          }),
        );

        return true;
      } catch {
        return false;
      } finally {
        setIsDeleting(false);
      }
    },
    [onDeleted, notifyPromise]
  );

  return {
    handleDelete,
    isDeleting,
  };
}
