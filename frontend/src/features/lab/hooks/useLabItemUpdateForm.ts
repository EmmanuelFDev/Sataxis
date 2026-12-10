import { useCallback } from 'react';
import { useEditableForm, type UseEditableFormReturn } from '@/shared/hooks/useEditableForm';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import type { LabItem } from './useLabItemsQuery';
import type { LabItemFormState } from '../types/labItem.types';
import { useLabItemValidation } from './useLabItemValidation';

/**
 * Mapea un LabItem a su LabItemFormState inicial.
 * Cuando lleguen las APIs reales, este mapping se aplicará sobre la respuesta
 * de GET /api/labitems/:id en lugar del objeto del listado.
 */
function itemToFormState(item: LabItem): LabItemFormState {
  return {
    title: item.title,
    subtitle: item.subtitle,
    description: item.description,
    priority: item.priority,
    badge: item.badge,
    notifyTeam: true,
    isCritical: item.priority === 'Alta',
    selectedPeopleIds: item.selectedPeopleIds ?? [],
    selectedOrgIds: item.selectedOrgIds ?? [],
    selectedDualIds: item.selectedDualIds ?? [],
  };
}

export type UseLabItemUpdateFormReturn = UseEditableFormReturn<LabItemFormState>;

/**
 * Hook de dominio para la edición de un LabItem existente.
 *
 * Encapsula:
 * - useEditableForm (estado del form, isDirty, validación vía Zod, discard dialog, X-button)
 * - Lógica de guardado (hoy: mutación local; mañana: PATCH /api/labitems/:id)
 * - useLabItemValidation (esquema y validador centralizado)
 *
 * Se monta con key={item.id} desde el componente padre para garantizar que
 * cada ítem diferente tiene su propia instancia y snapshot inicial.
 */
export function useLabItemUpdateForm(
  item: LabItem,
  options: {
    defaultIsEditing?: boolean;
    isEditing?: boolean;
    onIsEditingChange?: (val: boolean) => void;
  } = {}
): UseLabItemUpdateFormReturn {
  const { notifyPromise } = useToastNotification();
  const { schema } = useLabItemValidation();

  const onSubmit = useCallback(async (data: LabItemFormState) => {
    const savePromise = (async () => {
      // Fake delay de 1000ms simulando petición de red al servidor
      await new Promise((resolve) => setTimeout(resolve, 1000));

      // TODO: reemplazar con PATCH /api/labitems/:id cuando exista el endpoint
      item.title = data.title;
      item.subtitle = data.subtitle;
      item.description = data.description;
      item.priority = data.priority;
      item.badge = data.badge;
      item.selectedPeopleIds = data.selectedPeopleIds;
      item.selectedOrgIds = data.selectedOrgIds;
      item.selectedDualIds = data.selectedDualIds;
      return data;
    })();

    await notifyPromise(savePromise, {
      loading: 'Guardando cambios...',
      success: `Cambios en "${data.title}" guardados correctamente`,
      errorMessage: 'Error al guardar los cambios',
    });
  }, [item, notifyPromise]);

  return useEditableForm<LabItemFormState>({
    initialValues: itemToFormState(item),
    onSubmit,
    schema,
    defaultIsEditing: options.defaultIsEditing ?? false,
    isEditing: options.isEditing,
    onIsEditingChange: options.onIsEditingChange,
    mode: 'edit',
  });
}
