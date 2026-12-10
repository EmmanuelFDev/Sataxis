import { useCallback } from 'react';
import { useEditableForm, type UseEditableFormReturn } from '@/shared/hooks/useEditableForm';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import type { LabItem } from './useLabItemsQuery';
import type { LabItemFormState } from '../types/labItem.types';
import { useLabItemValidation } from './useLabItemValidation';

const EMPTY_FORM: LabItemFormState = {
  title: '',
  subtitle: '',
  description: '',
  priority: 'Media',
  badge: 'Feature',
  notifyTeam: true,
  isCritical: false,
  selectedPeopleIds: [],
  selectedOrgIds: [],
  selectedDualIds: [],
};

export type UseLabItemCreateFormReturn = UseEditableFormReturn<LabItemFormState>;

/**
 * Hook de dominio para la creación de un nuevo LabItem.
 *
 * Siempre arranca en modo edición (defaultIsEditing=true).
 * El discard dialog y el X-button están integrados igual que en el update.
 * Utiliza useLabItemValidation para validación centralizada vía Zod.
 *
 * @param onCreated  Callback con el objeto listo para persistirse.
 *                   Hoy: addItem(newItem); Mañana: POST /api/labitems.
 */
export function useLabItemCreateForm(
  onCreated: (item: Omit<LabItem, 'id'>) => void,
): UseLabItemCreateFormReturn {
  const { notifyPromise } = useToastNotification();
  const { schema } = useLabItemValidation();

  const onSubmit = useCallback(async (data: LabItemFormState) => {
    const createPromise = (async () => {
      // Fake delay de 1000ms simulando petición de red al servidor
      await new Promise((resolve) => setTimeout(resolve, 1000));

      // TODO: reemplazar con POST /api/labitems cuando exista el endpoint
      onCreated({
        title: data.title,
        subtitle: data.subtitle,
        description: data.description,
        priority: data.priority,
        badge: data.badge,
        status: 'Active',
        tags: ['SATAxis-Lab', 'Nueva'],
        selectedPeopleIds: data.selectedPeopleIds,
        selectedOrgIds: data.selectedOrgIds,
        selectedDualIds: data.selectedDualIds,
      });
      return data;
    })();

    await notifyPromise(createPromise, {
      loading: 'Creando tarea...',
      success: `Tarea "${data.title}" creada correctamente`,
      errorMessage: 'Error al crear la tarea',
    });
  }, [onCreated, notifyPromise]);

  return useEditableForm<LabItemFormState>({
    initialValues: EMPTY_FORM,
    onSubmit,
    schema,
    defaultIsEditing: true,
    mode: 'create',
  });
}
