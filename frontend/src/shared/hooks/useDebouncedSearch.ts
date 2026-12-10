import { useEffect, useRef, useState, type KeyboardEvent } from "react";

export interface UseDebouncedSearchOptions {
  value?: string;
  onSearchChange?: (value: string) => void;
  delay?: number;
  searchMode?: "debounce" | "submit";
}

/**
 * Hook canónico para búsqueda con debounce en inputs de texto.
 *
 * Arquitectura de eventos:
 *   keydown  → marca que hay una tecla presionada, cancela cualquier timer.
 *   onChange → actualiza el estado visual inmediatamente.
 *              NO programa el debounce si hay una tecla presionada.
 *   keyup   → marca que la tecla se soltó, AHORA programa el debounce.
 *
 * Esto garantiza que mientras el usuario mantenga presionada una tecla
 * (ej. Backspace) no se emita ninguna petición intermedia; el timer
 * solo comienza a correr al soltar la tecla.
 *
 * Casos especiales:
 *   - Enter:  dispara búsqueda inmediata (sin esperar debounce).
 *   - "":     al vaciar el input, emite "" de forma inmediata.
 *   - Paste con ratón / autofill: onChange detecta que no hay tecla
 *     presionada y programa el debounce directamente.
 */
export function useDebouncedSearch({
  value,
  onSearchChange,
  delay = 400,
  searchMode = "debounce",
}: UseDebouncedSearchOptions = {}) {
  const [localValue, setLocalValue] = useState(value ?? "");
  const onSearchRef = useRef(onSearchChange);
  const timerRef = useRef<number | null>(null);
  const latestValueRef = useRef(localValue);
  const isKeyHeldRef = useRef(false);

  // Mantener la ref siempre actualizada con el último valor
  latestValueRef.current = localValue;

  useEffect(() => {
    onSearchRef.current = onSearchChange;
  }, [onSearchChange]);

  // Limpiar timer al desmontar
  useEffect(() => {
    return () => {
      if (timerRef.current !== null) {
        window.clearTimeout(timerRef.current);
      }
    };
  }, []);

  // Sincronizar cuando el valor controlado cambia desde el exterior
  const lastExternalValueRef = useRef(value);
  useEffect(() => {
    if (value !== undefined && value !== lastExternalValueRef.current) {
      lastExternalValueRef.current = value;
      setLocalValue(value);
      latestValueRef.current = value;
    }
  }, [value]);

  // ── Helpers internos ──────────────────────────────────────────────

  const clearPendingTimer = () => {
    if (timerRef.current !== null) {
      window.clearTimeout(timerRef.current);
      timerRef.current = null;
    }
  };

  const scheduleSearch = (text: string) => {
    clearPendingTimer();
    if (searchMode === "debounce") {
      timerRef.current = window.setTimeout(() => {
        onSearchRef.current?.(text);
        timerRef.current = null;
      }, delay);
    }
  };

  // ── Handlers públicos ─────────────────────────────────────────────

  /**
   * Conectar a `onChange` del input.
   * Actualiza la UI inmediatamente. Solo programa el debounce si
   * NO hay una tecla sostenida (cubre paste con ratón, autofill, etc).
   */
  const handleChange = (nextValue: string) => {
    setLocalValue(nextValue);
    latestValueRef.current = nextValue;

    clearPendingTimer();

    // String vacío → emitir de inmediato siempre
    if (nextValue === "") {
      onSearchRef.current?.("");
      return;
    }

    // Solo programar si no hay tecla sostenida;
    // si la hay, handleKeyUp se encargará al soltar.
    if (!isKeyHeldRef.current) {
      scheduleSearch(nextValue);
    }
  };

  /**
   * Conectar a `onKeyDown` del input.
   * Marca la tecla como sostenida y cancela cualquier timer pendiente.
   * Enter dispara búsqueda inmediata.
   */
  const handleKeyDown = (event: KeyboardEvent<HTMLInputElement>) => {
    if (event.key === "Enter") {
      event.preventDefault();
      clearPendingTimer();
      isKeyHeldRef.current = false;
      onSearchRef.current?.(latestValueRef.current);
      return;
    }

    isKeyHeldRef.current = true;
    clearPendingTimer();
  };

  /**
   * Conectar a `onKeyUp` del input.
   * Al soltar la tecla, programa el debounce con el valor actual.
   */
  const handleKeyUp = (event: KeyboardEvent<HTMLInputElement>) => {
    isKeyHeldRef.current = false;

    if (event.key === "Enter") return;

    // Al soltar, si queda texto, programar la búsqueda
    if (latestValueRef.current !== "") {
      scheduleSearch(latestValueRef.current);
    }
  };

  /**
   * Conectar al botón de limpiar (X).
   * Vacía el input y emite "" de forma inmediata.
   */
  const handleClear = () => {
    clearPendingTimer();
    isKeyHeldRef.current = false;
    setLocalValue("");
    latestValueRef.current = "";
    onSearchRef.current?.("");
  };

  return {
    searchTerm: localValue,
    setSearchTerm: handleChange,
    handleKeyDown,
    handleKeyUp,
    clearSearch: handleClear,
  };
}
