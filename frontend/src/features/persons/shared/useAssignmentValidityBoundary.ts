import { useEffect, useRef } from 'react';

/** Refresca al próximo límite conocido. Sin sondeo permanente cuando no hay vigencias pendientes. */
export function useAssignmentValidityBoundary(instants: (string | null | undefined)[], refresh: () => void, enabled = true) {
  const callback = useRef(refresh);
  callback.current = refresh;
  const key = instants.filter(Boolean).join('|');
  useEffect(() => {
    if (!enabled) return;
    const future = [...new Set(key.split('|').map(Date.parse)
      .filter(value => Number.isFinite(value) && value > Date.now()))].sort((a, b) => a - b);
    if (!future.length) return;
    let next = 0;
    let timer: ReturnType<typeof setTimeout>;
    const check = () => {
      clearTimeout(timer);
      const previous = next;
      while (next < future.length && Date.now() >= future[next]) next++;
      if (next !== previous) callback.current();
      if (next < future.length) timer = setTimeout(check, Math.min(future[next] - Date.now() + 25, 2_147_483_647));
      else document.removeEventListener('visibilitychange', check);
    };
    check();
    document.addEventListener('visibilitychange', check);
    return () => { clearTimeout(timer); document.removeEventListener('visibilitychange', check); };
  }, [key, enabled]);
}
