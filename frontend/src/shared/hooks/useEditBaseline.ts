import { useCallback, useReducer, useRef, useState } from 'react';

function rowVersionOf(value: unknown): unknown {
  return value && typeof value === 'object' && 'rowVersion' in value
    ? value.rowVersion
    : undefined;
}

/** Conserva la versión y los valores leídos al comenzar la edición, incluso ante un refresco o error. */
export function useEditBaseline<T extends { id: string }>(
  item: T | null | undefined,
  options: { isEditing?: boolean; defaultIsEditing?: boolean; onIsEditingChange?: (value: boolean) => void } = {},
) {
  const [localEditing, setLocalEditing] = useState(options.defaultIsEditing ?? false);
  const editing = options.isEditing ?? localEditing;
  const baselineRef = useRef<T | null | undefined>(item);
  const acceptedSavedRef = useRef<T | null>(null);
  const preparedEditingRef = useRef(false);
  const [, forceBaselineRender] = useReducer((version: number) => version + 1, 0);

  const acceptedSaved = acceptedSavedRef.current;
  const selectedIdentityChanged = baselineRef.current?.id !== item?.id && (!editing || Boolean(item));
  if (selectedIdentityChanged) {
    baselineRef.current = item;
    acceptedSavedRef.current = null;
    preparedEditingRef.current = false;
  } else if (editing) {
    preparedEditingRef.current = false;
  } else if (!preparedEditingRef.current) {
    if (acceptedSaved && acceptedSaved.id === item?.id) {
      const acceptedVersion = rowVersionOf(acceptedSaved);
      const currentVersion = rowVersionOf(item);
      const acceptedAlreadyObserved = item === acceptedSaved
        || (acceptedVersion !== undefined && acceptedVersion === currentVersion);
      if (acceptedAlreadyObserved) {
        baselineRef.current = item;
        acceptedSavedRef.current = null;
      } else {
        // La mutación confirmó este valor. No volver a una lectura anterior mientras
        // React Query propaga la nueva ficha al detalle todavía montado.
        baselineRef.current = acceptedSaved;
      }
    } else {
      baselineRef.current = item;
    }
  }

  const acceptSaved = useCallback((value: T) => {
    baselineRef.current = value;
    acceptedSavedRef.current = value;
    forceBaselineRender();
  }, []);

  // Fija los valores y la versión mostrados al comenzar la edición.
  const prepareEditing = useCallback((value: T) => {
    baselineRef.current = value;
    // La lectura previa a editar no es un guardado confirmado. Al salir de
    // edición, la ficha debe adoptar cualquier versión nueva del servidor.
    acceptedSavedRef.current = null;
    preparedEditingRef.current = true;
  }, []);

  const onIsEditingChange = useCallback((value: boolean) => {
    if (value && !editing) {
      // prepareEditing puede fijar el snapshot antes del siguiente render.
      // No reemplazarlo por el item capturado en este render anterior.
      if (!preparedEditingRef.current) baselineRef.current = acceptedSavedRef.current ?? item;
    }
    if (!value) preparedEditingRef.current = false;
    setLocalEditing(value);
    options.onIsEditingChange?.(value);
  }, [editing, item, options.onIsEditingChange]);

  return {
    baseline: baselineRef.current,
    isEditing: editing,
    // Un guardado parcial puede confirmar la ficha aunque falle luego un subrecurso.
    acceptSaved,
    prepareEditing,
    onIsEditingChange,
  };
}
