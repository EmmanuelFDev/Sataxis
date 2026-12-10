import { useEffect, useState } from 'react';

export interface UseCurrentTimeOptions {
  intervalMs?: number;
  pauseWhenHidden?: boolean;
}

/**
 * Hook reactivo para obtener el timestamp actual con intervalo y pausa por visibilidad de documento.
 * No genera llamadas de red y optimiza la reactividad de frescura de datos.
 */
export function useCurrentTime({
  intervalMs = 30_000,
  pauseWhenHidden = true,
}: UseCurrentTimeOptions = {}): number {
  const [now, setNow] = useState<number>(() => Date.now());

  useEffect(() => {
    let timerId: ReturnType<typeof setInterval> | null = null;

    const tick = () => {
      if (pauseWhenHidden && typeof document !== 'undefined' && document.visibilityState === 'hidden') {
        return;
      }
      setNow(Date.now());
    };

    timerId = setInterval(tick, intervalMs);

    const handleVisibilityChange = () => {
      if (typeof document !== 'undefined' && document.visibilityState === 'visible') {
        setNow(Date.now());
      }
    };

    if (typeof document !== 'undefined') {
      document.addEventListener('visibilitychange', handleVisibilityChange);
    }

    return () => {
      if (timerId) clearInterval(timerId);
      if (typeof document !== 'undefined') {
        document.removeEventListener('visibilitychange', handleVisibilityChange);
      }
    };
  }, [intervalMs, pauseWhenHidden]);

  return now;
}

export default useCurrentTime;
