import { useCallback, useContext, useEffect, useMemo, useRef, useState } from 'react';
import { z } from 'zod';
import { confirmDiscardUnsavedChanges } from '@/shared/forms/confirmDiscardUnsavedChanges';
import { SplitLayoutContext } from '../ui/SplitLayout/SplitLayoutContext';
import { setModalInProgress$, setModalLoading$ } from '../ui/Modal/modalSignals';
import { isDeepEqual } from '../utils/isDeepEqual';
import {
  confirmFormSubmission,
  type FormSubmissionConfirmation,
} from '../forms/confirmFormSubmission';
import { submissionFieldErrors } from '../forms/FormSubmissionError';
import { useUnsavedChangesBeforeUnload } from './useUnsavedChangesBeforeUnload';
import useToastNotification from './useToastNotification';

export interface FormSubmissionConfirmationHandler<TData> {
  (data: TData, mode: 'create' | 'edit', confirmation: FormSubmissionConfirmation | undefined,
    updateDraft: React.Dispatch<React.SetStateAction<TData>>): Promise<TData | null>;
  /** Vuelve a validar con las reglas vigentes después de una confirmación asíncrona. */
  validateConfirmedData?: (data: TData) => string | undefined;
}

export interface UseEditableFormOptions<TData extends object> {
  blockStateChanges?: boolean;
  /** Desactivar cuando un guard del agregado protege campos y relaciones juntos. */
  registerBeforeClose?: boolean;
  /** Valores iniciales del formulario (snapshot del dato en el momento de montar). */
  initialValues: TData;
  /**
   * Función ejecutada al guardar.
   * Hoy puede ser una mutación local; mañana una llamada real a la API.
   */
  onSubmit: (data: TData) => Promise<void> | void;
  /** Sustituye la confirmación estándar y puede completar el borrador antes del envío. */
  confirmSubmission?: FormSubmissionConfirmationHandler<TData>;
  /** Verifica los permisos del borrador vigente antes de confirmar y antes de enviarlo. */
  canSubmit?: (data: TData) => boolean;
  hasSubmissionChanges?: (data: TData, initial: TData) => boolean;
  /** Borradores relacionados que forman parte del mismo guardado y cierre. */
  hasAdditionalChanges?: boolean;
  /**
   * Schema de Zod para validación frontend antes de llamar a `onSubmit`.
   * Opcional — si no se provee, se omite la validación.
   */
  schema?: z.ZodType<TData>;
  /**
   * Si es true el formulario arranca en modo edición (ej: pantalla de creación).
   * @default false
   */
  defaultIsEditing?: boolean;
  /** Estado de edición controlado desde el componente o manager superior. */
  isEditing?: boolean;
  /** Callback para notificar cambios en el modo de edición cuando está controlado. */
  onIsEditingChange?: (val: boolean) => void;
  /** El cierre conserva el modo de la entrada del historial hasta que el contenedor cierre. */
  preserveEditingModeOnClose?: boolean;
  /**
   * Modo del formulario: 'create' | 'edit'.
   * En modo 'create', siempre valida y ejecuta el submit.
   * En modo 'edit', si no hay cambios sin guardar, simplemente sale de edición y cierra.
   * @default 'edit'
   */
  mode?: 'create' | 'edit';
  isCreate?: boolean;
}

export interface UseEditableFormReturn<TData> {
  formData: TData;
  setFormData: React.Dispatch<React.SetStateAction<TData>>;

  isEditing: boolean;
  setIsEditing: (val: boolean) => void;

  /** True si el usuario modificó algún campo respecto al snapshot inicial. */
  hasUnsavedChanges: boolean;
  /** Alias de compatibilidad para hasUnsavedChanges. */
  isDirty: boolean;
  isSaving: boolean;
  /** Errores de validación (Zod) o de la mutación (onSubmit throw). */
  errors: string[];
  /** Errores de validación indexados por nombre de campo para feedback en inputs. */
  fieldErrors: Record<string, string>;
  /** Se incrementa en cada intento rechazado por el schema para reenfocar errores persistentes. */
  validationAttempt: number;
  clearErrors: () => void;

  /**
   * Valida (si hay schema), ejecuta onSubmit, y sale del modo edición.
   * Si no hay cambios, sale del modo edición sin ejecutar submit y retorna true.
   */
  handleSave: (confirmation?: FormSubmissionConfirmation, dataOverride?: TData) => Promise<boolean>;

  /**
   * Si hay cambios sin guardar, pregunta via sataxisConfirm antes de resetear.
   * Si el usuario confirma, resetea al valor inicial y sale del modo edición.
   */
  handleCancel: () => Promise<boolean>;
}

/**
 * Hook genérico para formularios editables con validación Zod y confirmación
 * de descarte de cambios via sataxisConfirm (imperativo, sin JSX extra).
 *
 * Integración con SplitLayout:
 * Los hooks de dominio (useLabItemUpdateForm, etc.) usan `registerBeforeClose`
 * del contexto para que el botón X del panel también consulte antes de cerrar.
 */
export function useEditableForm<TData extends object>({
  initialValues,
  onSubmit,
  confirmSubmission,
  canSubmit,
  hasSubmissionChanges,
  hasAdditionalChanges = false,
  schema,
  defaultIsEditing = false,
  isEditing: controlledIsEditing,
  onIsEditingChange,
  preserveEditingModeOnClose = false,
  mode = 'edit',
  isCreate = false,
  blockStateChanges = false,
  registerBeforeClose = true,
}: UseEditableFormOptions<TData>): UseEditableFormReturn<TData> {
  const isCreateMode = mode === 'create' || Boolean(isCreate);
  const { notifyError } = useToastNotification();

  const [formData, setFormDataState] = useState<TData>(initialValues);
  const [uncontrolledIsEditing, setUncontrolledIsEditing] = useState(defaultIsEditing);
  const isEditing = controlledIsEditing !== undefined ? controlledIsEditing : uncontrolledIsEditing;
  const [isSaving, setIsSaving] = useState(false);
  const [errors, setErrors] = useState<string[]>([]);
  const [fieldErrors, setFieldErrors] = useState<Record<string, string>>({});
  const [validationAttempt, setValidationAttempt] = useState(0);
  const submitInProgressRef = useRef(false);
  const confirmedSubmissionRef = useRef<TData | null>(null);
  const confirmationHandlerRef = useRef(confirmSubmission);
  confirmationHandlerRef.current = confirmSubmission;
  const canSubmitRef = useRef(canSubmit);
  canSubmitRef.current = canSubmit;
  const mounted = useRef(false);

  useEffect(() => {
    mounted.current = true;
    return () => { mounted.current = false; };
  }, []);

  // Sincronización pura y declarativa: cuando initialValues cambia (ej: tras resolverse la query asíncrona),
  // se actualiza tanto el snapshot de referencia como el estado del formulario en el mismo ciclo.
  const [syncedInitialValues, setSyncedInitialValues] = useState<TData>(initialValues);
  if (!isDeepEqual(syncedInitialValues, initialValues)) {
    setSyncedInitialValues(initialValues);
    setFormDataState(initialValues);
  }

  // Dirty checking determinista: compara el estado actual con el snapshot base
  const hasUnsavedChanges = useMemo(
    () => hasAdditionalChanges || !isDeepEqual(formData, syncedInitialValues),
    [formData, syncedInitialValues, hasAdditionalChanges]
  );

  // Wrapper de setFormData que limpia errores del campo modificado
  const setFormData: React.Dispatch<React.SetStateAction<TData>> = useCallback(
    (action) => {
      confirmedSubmissionRef.current = null;
      setFormDataState((prev) => {
        const next = typeof action === 'function' ? (action as (prev: TData) => TData)(prev) : action;
        setFieldErrors((prevFieldErrors) => {
          if (Object.keys(prevFieldErrors).length === 0) return prevFieldErrors;
          const nextFieldErrors = { ...prevFieldErrors };
          let changed = false;
          for (const key of Object.keys(nextFieldErrors)) {
            if (
              (next as Record<string, unknown>)[key]
              !== (prev as Record<string, unknown>)[key]
            ) {
              delete nextFieldErrors[key];
              changed = true;
            }
          }
          return changed ? nextFieldErrors : prevFieldErrors;
        });
        return next;
      });
    },
    []
  );

  const setIsEditing = useCallback((val: boolean) => {
    if (onIsEditingChange) {
      onIsEditingChange(val);
    } else {
      setUncontrolledIsEditing(val);
    }
    if (!val) {
      setErrors([]);
      setFieldErrors({});
    }
  }, [onIsEditingChange]);

  const ctx = useContext(SplitLayoutContext);
  const discardForNavigation = useCallback(() => {
    setFormDataState(syncedInitialValues);
    setErrors([]);
    setFieldErrors({});
  }, [syncedInitialValues]);
  const markNavigationClean = useUnsavedChangesBeforeUnload(
    hasUnsavedChanges, isSaving, false, !ctx && (blockStateChanges || isCreateMode),
    true, discardForNavigation,
  );

  /**
   * Descarta cambios y resetea el formulario al snapshot inicial.
   * Si tiene cambios pendientes (y no está en proceso de guardado), solicita confirmación vía sataxisConfirm.
   * Retorna `false` mientras guarda o si se rechaza el descarte. Una respuesta
   * autoritativa exitosa permite el cierre previsto aun antes del siguiente render.
   */
  const discardChanges = useCallback(async (exitEditing = true): Promise<boolean> => {
    // El cierre del panel puede ejecutarse antes del render posterior al guardado.
    if (!hasAdditionalChanges && confirmedSubmissionRef.current && isDeepEqual(formData, confirmedSubmissionRef.current)) return true;
    if (isSaving || submitInProgressRef.current) return false;
    // Un formulario limpio puede cerrarse cuando no hay un guardado pendiente.
    if (!hasUnsavedChanges) {
      setFormDataState(syncedInitialValues);
      setErrors([]);
      setFieldErrors({});
      if (exitEditing) setIsEditing(false);
      setModalInProgress$.setSubject = false;
      return true;
    }

    const confirmed = await confirmDiscardUnsavedChanges();
    if (submitInProgressRef.current) return false;

    if (confirmed) {
      // La navegación puede empezar antes del render que refleja el descarte.
      markNavigationClean();
      setFormDataState(syncedInitialValues);
      setErrors([]);
      setFieldErrors({});
      if (exitEditing) setIsEditing(false);
      setModalInProgress$.setSubject = false;
    }

    return confirmed;
  }, [formData, hasAdditionalChanges, hasUnsavedChanges, isSaving, markNavigationClean, setIsEditing, syncedInitialValues]);

  // ─── Ref para beforeClose (patrón stable-callback sin extra renders) ─────────
  // Siempre apunta a la función más reciente sin necesitar re-registrar en el ctx.
  const beforeCloseFnRef = useRef<() => Promise<boolean>>(() => discardChanges(!preserveEditingModeOnClose));
  beforeCloseFnRef.current = () => discardChanges(!preserveEditingModeOnClose);

  // Stable wrapper — misma referencia en todos los renders
  const stableBeforeClose = useCallback(() => beforeCloseFnRef.current!(), []);

  // ─── Sincronización reactiva con SubjectManager (setModalInProgress$ y setModalLoading$) ───
  useEffect(() => {
    setModalInProgress$.setSubject = hasUnsavedChanges && !isSaving;
    return () => {
      setModalInProgress$.setSubject = false;
    };
  }, [hasUnsavedChanges, isSaving]);

  useEffect(() => {
    setModalLoading$.setSubject = isSaving;
    return () => {
      setModalLoading$.setSubject = false;
    };
  }, [isSaving]);

  // ─── Registro en SplitLayoutContext ──────────────────────────────────────────
  useEffect(() => {
    if (!registerBeforeClose) return;
    ctx?.registerBeforeClose(stableBeforeClose);
    return () => ctx?.registerBeforeClose(null);
  }, [ctx, stableBeforeClose, registerBeforeClose]);

  // ─── handleSave ──────────────────────────────────────────────────────────────
  const handleSave = useCallback(async (
    confirmation?: FormSubmissionConfirmation,
    dataOverride?: TData,
  ): Promise<boolean> => {
    const dataToSave = dataOverride ?? formData;
    // En modo edición ('edit'): si no hay cambios respecto al snapshot inicial,
    // no hace submit ni valida: simplemente sale del modo edición / cierra.
    if (!isCreateMode && !hasUnsavedChanges) {
      setIsEditing(false);
      setErrors([]);
      setFieldErrors({});
      return true;
    }
    if (!isCreateMode && hasSubmissionChanges && !hasSubmissionChanges(dataToSave, syncedInitialValues)) {
      notifyError('No hay cambios para guardar.');
      return false;
    }
    if (canSubmitRef.current?.(dataToSave) === false) {
      notifyError('Ya no tenés permiso para guardar estos cambios.');
      return false;
    }

    // Validación Zod (si hay schema)
    if (schema) {
      const result = schema.safeParse(dataToSave);
      if (!result.success) {
        const errorMessages = result.error.errors.map((e) => e.message);
        const map: Record<string, string> = {};
        for (const issue of result.error.errors) {
          const fieldKey = issue.path[0];
          if (fieldKey !== undefined && typeof fieldKey === 'string' && !map[fieldKey]) {
            map[fieldKey] = issue.message;
          }
        }
        console.error('[useEditableForm] Validación rechazada', {
          issues: result.error.issues,
          fieldErrors: map,
        });
        setFieldErrors(map);
        setValidationAttempt(current => current + 1);
        setErrors(errorMessages);
        notifyError(errorMessages[0] ?? 'Error de validación en el formulario.');
        return false;
      }
    }

    if (submitInProgressRef.current) return false;
    submitInProgressRef.current = true;

    let confirmedData: TData | null;
    try {
      confirmedData = confirmSubmission
        ? await confirmSubmission(dataToSave, isCreateMode ? 'create' : 'edit', confirmation, setFormData)
        : await confirmFormSubmission(isCreateMode ? 'create' : 'edit', confirmation) ? dataToSave : null;
      if (!mounted.current) return false;
      if (confirmedData && canSubmitRef.current?.(confirmedData) === false) {
        submitInProgressRef.current = false;
        notifyError('Ya no tenés permiso para guardar estos cambios.');
        return false;
      }
      const confirmationError = confirmedData
        ? confirmationHandlerRef.current?.validateConfirmedData?.(confirmedData) : undefined;
      if (confirmationError) {
        submitInProgressRef.current = false;
        notifyError(confirmationError);
        return false;
      }
    } catch (error) {
      submitInProgressRef.current = false;
      notifyError(error, 'No se pudo confirmar la operación');
      return false;
    }
    if (!confirmedData) {
      submitInProgressRef.current = false;
      return false;
    }
    setIsSaving(true);
    setErrors([]);
    setFieldErrors({});
    try {
      await onSubmit(confirmedData);
      confirmedSubmissionRef.current = confirmedData;
      markNavigationClean();
      // Sincronizamos el snapshot antes para que hasUnsavedChanges sea false al cerrar
      setFormDataState(confirmedData);
      setSyncedInitialValues(confirmedData);
      setIsEditing(false);
      return true;
    } catch (err) {
      // Si falla la petición, restauramos isEditing para permitir reintentar o corregir
      setIsEditing(true);
      const submittedFieldErrors = submissionFieldErrors(err);
      if (submittedFieldErrors) setFieldErrors(submittedFieldErrors);
      setErrors([err instanceof Error ? err.message : 'Error al guardar.']);
      return false;
    } finally {
      setIsSaving(false);
      submitInProgressRef.current = false;
    }
  }, [confirmSubmission, formData, hasSubmissionChanges, hasUnsavedChanges, isCreateMode, notifyError, onSubmit, schema, setFormData, setIsEditing, markNavigationClean, syncedInitialValues]);

  // ─── handleCancel ─────────────────────────────────────────────────────────────
  const handleCancel = useCallback(async (): Promise<boolean> => {
    return await discardChanges();
  }, [discardChanges]);

  return {
    formData,
    setFormData,
    isEditing,
    setIsEditing,
    hasUnsavedChanges,
    isDirty: hasUnsavedChanges,
    isSaving,
    errors,
    fieldErrors,
    validationAttempt,
    clearErrors: () => {
      setErrors([]);
      setFieldErrors({});
    },
    handleSave,
    handleCancel,
  };
}
