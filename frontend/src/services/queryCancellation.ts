const activeQueries = new Set<() => void>();
if (typeof window !== 'undefined')
  window.addEventListener('pagehide', event => {
    // Una página conservada para Atrás/Adelante todavía puede consumir su respuesta.
    if (!event.persisted) activeQueries.forEach(cancel => cancel());
  });

export function isQueryCancellation(error: unknown): boolean {
  return error instanceof DOMException && error.name === 'AbortError';
}

export function trackQueryCancellation(baseUrl: string, token: string | null, signal: AbortSignal, timeoutMs: number) {
  const id = crypto.randomUUID();
  let cancelled = false;
  const cancel = () => {
    if (cancelled) return;
    cancelled = true;
    // La conexión original puede seguir abierta en IIS. Esta llamada sólo cancela
    // la lectura del mismo usuario; no cancela operaciones enviadas al Worker.
    if (token) void fetch(`${baseUrl}/api/querycancellations/${id}`, {
      method: 'POST', keepalive: true,
      headers: { Authorization: `Bearer ${token}` },
      signal: AbortSignal.timeout(5_000),
    }).catch(() => undefined);
  };
  activeQueries.add(cancel);
  signal.addEventListener('abort', cancel, { once: true });
  return {
    cancel,
    headers: {
      'X-SATAxis-Query-Id': id,
      'X-SATAxis-Query-Timeout-Ms': String(Math.max(1_000, Math.min(300_000, timeoutMs - 1_000))),
    },
    dispose() { signal.removeEventListener('abort', cancel); activeQueries.delete(cancel); },
  };
}
