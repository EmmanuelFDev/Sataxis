import { sataxisConfirm } from '@/features/dialogs/SataxisDialogs';

/** Confirmación única para descartar un borrador de alta o edición. */
export function confirmDiscardUnsavedChanges(): Promise<boolean> {
  return sataxisConfirm('Tiene cambios sin guardar. ¿Quiere descartar los cambios?', {
    title: 'Cambios sin guardar',
    confirmLabel: 'Descartar',
    cancelLabel: 'Seguir editando',
    tone: 'danger',
  });
}
