import { useEffect, useState } from 'react';

// Separar locks, journal y canal de pestañas que todavía usan el protocolo anterior.
// Cambiar sólo cuando se modifica el contrato de coordinación, no en cada build.
const realtimeProtocolVersion = 'governed-delta-v3';

async function digestSession(userId: string): Promise<string> {
  const input = new TextEncoder().encode(userId);
  const digest = await crypto.subtle.digest('SHA-256', input);
  return [...new Uint8Array(digest)]
    .slice(0, 16)
    .map(value => value.toString(16).padStart(2, '0'))
    .join('');
}

export function useRealtimeSessionScope(
  userId: string | undefined,
  sessionExpired: boolean,
  directorySessionId?: string | null,
  resourcePermissionKeys?: readonly string[],
): string | null {
  const identity = userId && !sessionExpired
    ? JSON.stringify([userId, directorySessionId ?? null, [...(resourcePermissionKeys ?? [])].sort()]) : null;
  const [scope, setScope] = useState<{ identity: string; key: string } | null>(null);

  useEffect(() => {
    let cancelled = false;
    if (!identity) {
      setScope(null);
      return () => { cancelled = true; };
    }
    // El token puede renovarse en una pestaña sin que la pestaña que lo
    // escribió reciba el evento storage. El canal debe permanecer estable
    // durante toda la sesión lógica del mismo usuario.
    void digestSession(identity).then(next => {
      if (!cancelled) setScope({ identity, key: realtimeProtocolVersion + ':' + next });
    });
    return () => { cancelled = true; };
  }, [identity]);

  return scope && scope.identity === identity ? scope.key : null;
}
