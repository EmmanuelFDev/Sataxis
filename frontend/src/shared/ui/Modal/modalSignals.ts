import { SubjectManager } from '@/shared/utils/SubjectManager';

/**
 * Señales reactivas globales para control y sincronización del sistema de modales.
 * Permiten abrir, cerrar e informar estado de formulario sucio (inProgress) o guardando (loading)
 * desde cualquier componente o servicio desacoplado.
 */
export const setModalInProgress$ = new SubjectManager<boolean>();
export const setModalLoading$ = new SubjectManager<boolean>();
export const setOpenModal$ = new SubjectManager<boolean | any>();
export const setCloseModal$ = new SubjectManager<void | boolean>();

export const openGlobalModal = (payload: any = true) => {
  setOpenModal$.setSubject = payload;
};

export const closeGlobalModal = (force: boolean = false) => {
  setCloseModal$.setSubject = force;
};
