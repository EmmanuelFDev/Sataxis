import { useEffect, useRef, useState } from "react";

export interface UseAntiFlickerOptions {
  /**
   * Tiempo en ms que debe transcurrir de carga antes de mostrar el loader.
   * Si la operación termina antes de este tiempo, el loader no se muestra (evita parpadeo inicial).
   * @default 180
   */
  delayMs?: number;
  /**
   * Tiempo mínimo en ms que el loader debe permanecer visible una vez que se muestra,
   * garantizando una animación fluida antes de ocultarse.
   * @default 600
   */
  minDurationMs?: number;
}

/**
 * Hook de protección Anti-Flicker para spinners y estados de carga.
 *
 * 1. Espera `delayMs` antes de activar el loader (no lo muestra para peticiones instantáneas).
 * 2. Una vez mostrado, asegura que permanezca visible al menos `minDurationMs` antes de desaparecer.
 */
export function useAntiFlicker(
  isLoading: boolean,
  options: UseAntiFlickerOptions = {}
): boolean {
  const { delayMs = 180, minDurationMs = 600 } = options;
  const [showLoader, setShowLoader] = useState(false);

  const shownAtRef = useRef<number | null>(null);
  const delayTimerRef = useRef<ReturnType<typeof setTimeout> | null>(null);
  const minDurationTimerRef = useRef<ReturnType<typeof setTimeout> | null>(null);

  useEffect(() => {
    // Limpiar temporizador de duración mínima previo si existiera
    if (minDurationTimerRef.current) {
      clearTimeout(minDurationTimerRef.current);
      minDurationTimerRef.current = null;
    }

    if (isLoading) {
      // 1. Iniciar retraso antes de mostrar el loader
      delayTimerRef.current = setTimeout(() => {
        shownAtRef.current = Date.now();
        setShowLoader(true);
      }, delayMs);
    } else {
      // 2. La carga finalizó
      if (delayTimerRef.current) {
        clearTimeout(delayTimerRef.current);
        delayTimerRef.current = null;
      }

      if (shownAtRef.current !== null) {
        // El loader se estaba mostrando, verificar cuánto tiempo estuvo visible
        const elapsed = Date.now() - shownAtRef.current;
        const remaining = minDurationMs - elapsed;

        if (remaining > 0) {
          // Aún no cumplió el tiempo mínimo, mantener visible hasta completarlo
          minDurationTimerRef.current = setTimeout(() => {
            setShowLoader(false);
            shownAtRef.current = null;
          }, remaining);
        } else {
          // Ya cumplió el tiempo mínimo, ocultar inmediatamente
          setShowLoader(false);
          shownAtRef.current = null;
        }
      } else {
        // El loader nunca llegó a mostrarse (terminó antes del delay)
        setShowLoader(false);
      }
    }

    return () => {
      if (delayTimerRef.current) {
        clearTimeout(delayTimerRef.current);
      }
      if (minDurationTimerRef.current) {
        clearTimeout(minDurationTimerRef.current);
      }
    };
  }, [isLoading, delayMs, minDurationMs]);

  return showLoader;
}

export default useAntiFlicker;
