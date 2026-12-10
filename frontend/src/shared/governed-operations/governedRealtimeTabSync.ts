import type {
  GovernedOperationsDelta,
  GovernedOperationsResolution,
} from './governedOperationsRealtimeReconciler';
import { governedOperationsDeltaSchema } from './governedOperationsRealtimeReconciler';

interface GovernedRealtimeJournalEntry {
  id: string;
  publishedAt: number;
  delta: GovernedOperationsDelta;
}

export interface GovernedRealtimeTabSync {
  publish(delta: GovernedOperationsDelta): void;
  publishResolution(resolution: GovernedOperationsResolution): void;
  consumePending(): GovernedOperationsDelta | null;
  replayPendingResolutions(): void;
  subscribe(listener: () => void): () => void;
  subscribeResolution(listener: (resolution: GovernedOperationsResolution) => void): () => void;
  subscribeRecovery(listener: () => void): () => void;
  dispose(): void;
}

interface ResolutionMessage {
  type: 'resolution';
  id: string;
  publishedAt: number;
  resolution: GovernedOperationsResolution;
}

const journalLifetimeMs = 5 * 60_000;
const journalLimit = 100;
const resolutionJournalLimit = 100;
const resolvedChangeLimit = 1_000;

function changeKey(change: GovernedOperationsDelta['changes'][number]): string {
  return `${change.operationId ?? ''}:${change.entityType}:${change.entityId ?? ''}:${change.changeKind}`;
}

function isJournalEntry(value: unknown): value is GovernedRealtimeJournalEntry {
  if (typeof value !== 'object' || value === null) return false;
  const candidate = value as Partial<GovernedRealtimeJournalEntry>;
  return typeof candidate.id === 'string'
    && typeof candidate.publishedAt === 'number'
    && governedOperationsDeltaSchema.safeParse(candidate.delta).success;
}

function isResolutionMessage(value: unknown): value is ResolutionMessage {
  if (typeof value !== 'object' || value === null) return false;
  const candidate = value as Partial<ResolutionMessage>;
  const resolution = candidate.resolution as Partial<GovernedOperationsResolution> | undefined;
  return candidate.type === 'resolution'
    && typeof candidate.id === 'string'
    && typeof candidate.publishedAt === 'number'
    && typeof resolution?.cursor === 'number'
    && governedOperationsDeltaSchema.safeParse({
      cursor: resolution.cursor,
      changes: resolution.changes,
    }).success
    && Array.isArray(resolution.states)
    && Array.isArray(resolution.records);
}

function readResolutionJournal(storageKey: string): ResolutionMessage[] {
  try {
    const stored = localStorage.getItem(storageKey);
    if (!stored) return [];
    const parsed: unknown = JSON.parse(stored);
    if (isResolutionMessage(parsed)) return [parsed];
    return Array.isArray(parsed) ? parsed.filter(isResolutionMessage) : [];
  } catch {
    return [];
  }
}

function readJournal(storageKey: string): GovernedRealtimeJournalEntry[] {
  try {
    const stored = localStorage.getItem(storageKey);
    if (!stored) return [];
    const parsed: unknown = JSON.parse(stored);
    return Array.isArray(parsed) ? parsed.filter(isJournalEntry) : [];
  } catch {
    return [];
  }
}

function compactJournal(entries: readonly GovernedRealtimeJournalEntry[], now: number) {
  return entries
    .filter(entry => now - entry.publishedAt <= journalLifetimeMs)
    .slice(-journalLimit);
}

function compactResolutionJournal(entries: readonly ResolutionMessage[], now: number) {
  return entries
    .filter(entry => now - entry.publishedAt <= journalLifetimeMs)
    .sort((left, right) => left.resolution.cursor - right.resolution.cursor
      || left.publishedAt - right.publishedAt)
    .slice(-resolutionJournalLimit);
}

/**
 * Comparte deltas y resoluciones entre pestañas. Sólo la pestaña visible
 * consulta el estado autoritativo; las demás aplican el journal resuelto sobre
 * su propia caché sin repetir HTTP.
 */
export function createGovernedRealtimeTabSync(sessionScope: string): GovernedRealtimeTabSync {
  const storageKey = `sataxis:governed-realtime:${sessionScope}`;
  const resolutionStorageKey = `${storageKey}:resolution`;
  const cursorStorageKey = `${storageKey}:cursor`;
  const channel = typeof BroadcastChannel === 'undefined'
    ? null
    : new BroadcastChannel(storageKey);
  const initialJournal = readJournal(storageKey);
  let currentStreamId = initialJournal.at(-1)?.delta.streamId;
  let storedCursor = 0;
  try {
    const storedStream = sessionStorage.getItem(`${cursorStorageKey}:stream`) || undefined;
    if (initialJournal.length === 0) currentStreamId = storedStream;
    if (storedStream === currentStreamId) storedCursor = Number(sessionStorage.getItem(cursorStorageKey));
  } catch { /* El canal sigue disponible sin almacenamiento. */ }
  let consumedCursor = Number.isSafeInteger(storedCursor) && storedCursor >= 0
    ? storedCursor
    : Math.max(0, ...initialJournal.map(entry => entry.delta.cursor));
  const saveCursor = () => {
    try {
      sessionStorage.setItem(cursorStorageKey, String(consumedCursor));
      sessionStorage.setItem(`${cursorStorageKey}:stream`, currentStreamId ?? '');
    } catch { /* Se conserva en memoria. */ }
  };
  saveCursor();
  const memoryJournal = new Map(initialJournal.map(entry => [entry.id, entry]));
  const retiredStreams = new Set(initialJournal.map(entry => entry.delta.streamId)
    .filter(streamId => streamId !== currentStreamId));
  const resolvedChanges = new Map<string, number>();
  const latestResolutionCursorByEntity = new Map<string, number>();
  const seenResolutions = new Set<string>();
  const listeners = new Set<() => void>();
  const resolutionListeners = new Set<(resolution: GovernedOperationsResolution) => void>();
  const recoveryListeners = new Set<() => void>();
  const pendingResolutions: GovernedOperationsResolution[] = [];

  const rememberCursor = (cursor: number) => {
    consumedCursor = Math.max(consumedCursor, cursor);
    saveCursor();
  };
  const acceptStream = (streamId: string | undefined) => {
    if (currentStreamId === streamId) return true;
    if (retiredStreams.has(streamId)) return false;
    const needsRecovery = currentStreamId !== undefined || consumedCursor > 0;
    if (needsRecovery) retiredStreams.add(currentStreamId);
    currentStreamId = streamId;
    consumedCursor = 0;
    saveCursor();
    resolvedChanges.clear();
    latestResolutionCursorByEntity.clear();
    pendingResolutions.splice(0);
    if (needsRecovery) recoveryListeners.forEach(listener => listener());
    return true;
  };
  const resolutionEntityKey = (resourceType: string, entityId: string) =>
    `${resourceType}:${entityId}`;
  const filterStaleResolutionValues = (
    resolution: GovernedOperationsResolution,
  ): GovernedOperationsResolution => {
    const acceptedKeys = new Set<string>();
    for (const group of resolution.states) {
      for (const value of group.values) {
        const key = resolutionEntityKey(group.resourceType, value.entityId);
        if (resolution.cursor >= (latestResolutionCursorByEntity.get(key) ?? 0)) {
          acceptedKeys.add(key);
        }
      }
    }
    for (const group of resolution.records) {
      for (const value of group.values) {
        const entityId = String(value.id ?? '');
        if (!entityId) continue;
        const key = resolutionEntityKey(group.resourceType, entityId);
        if (resolution.cursor >= (latestResolutionCursorByEntity.get(key) ?? 0)) {
          acceptedKeys.add(key);
        }
      }
    }
    acceptedKeys.forEach(key => latestResolutionCursorByEntity.set(key, resolution.cursor));
    return {
      ...resolution,
      states: resolution.states.flatMap(group => {
        const values = group.values.filter(value => acceptedKeys.has(
          resolutionEntityKey(group.resourceType, value.entityId),
        ));
        return values.length > 0 ? [{ ...group, values }] : [];
      }),
      records: resolution.records.flatMap(group => {
        const values = group.values.filter(value => acceptedKeys.has(
          resolutionEntityKey(group.resourceType, String(value.id ?? '')),
        ));
        return values.length > 0 ? [{ ...group, values }] : [];
      }),
    };
  };
  const receiveResolution = (message: ResolutionMessage) => {
    if (seenResolutions.has(message.id)
      || Date.now() - message.publishedAt > journalLifetimeMs) return;
    if (!acceptStream(message.resolution.streamId)) return;
    seenResolutions.add(message.id);
    // Una resolución puede cubrir sólo parte del lote. No consumir aquí el
    // cursor completo: las otras entidades todavía necesitan reconciliarse.
    message.resolution.changes.forEach(change => {
      const key = changeKey(change);
      const cursor = Math.max(
        resolvedChanges.get(key) ?? 0,
        message.resolution.cursor,
      );
      resolvedChanges.delete(key);
      resolvedChanges.set(key, cursor);
    });
    while (resolvedChanges.size > resolvedChangeLimit) {
      const oldest = resolvedChanges.keys().next().value;
      if (oldest === undefined) break;
      resolvedChanges.delete(oldest);
    }
    const resolution = filterStaleResolutionValues(message.resolution);
    if (resolution.states.length === 0 && resolution.records.length === 0) return;
    if (resolutionListeners.size === 0) pendingResolutions.push(resolution);
    else resolutionListeners.forEach(listener => listener(resolution));
  };

  if (channel) {
    channel.onmessage = event => {
      if (isResolutionMessage(event.data)) {
        receiveResolution(event.data);
        return;
      }
      if (!isJournalEntry(event.data) || !acceptStream(event.data.delta.streamId)
        || event.data.delta.cursor <= consumedCursor) return;
      memoryJournal.set(event.data.id, event.data);
      listeners.forEach(listener => listener());
    };
  }
  const onStorage = (event: StorageEvent) => {
    if (event.key === storageKey) {
      const entries = readJournal(storageKey);
      const latest = entries.at(-1);
      if (latest && acceptStream(latest.delta.streamId)) listeners.forEach(listener => listener());
      return;
    }
    if (event.key !== resolutionStorageKey || !event.newValue) return;
    try {
      const parsed: unknown = JSON.parse(event.newValue);
      const messages = isResolutionMessage(parsed)
        ? [parsed]
        : Array.isArray(parsed) ? parsed.filter(isResolutionMessage) : [];
      messages.forEach(receiveResolution);
    } catch {
      // El BroadcastChannel o una resolución posterior conservarán la sincronización.
    }
  };
  window.addEventListener('storage', onStorage);

  const replayPendingResolutions = () => {
    readResolutionJournal(resolutionStorageKey).forEach(receiveResolution);
  };
  replayPendingResolutions();

  return {
    publish(delta) {
      if (!acceptStream(delta.streamId)) return;
      const now = Date.now();
      const entry: GovernedRealtimeJournalEntry = {
        id: crypto.randomUUID(),
        publishedAt: now,
        delta,
      };
      rememberCursor(delta.cursor);
      memoryJournal.set(entry.id, entry);
      while (memoryJournal.size > journalLimit) memoryJournal.delete(memoryJournal.keys().next().value!);
      try {
        localStorage.setItem(
          storageKey,
          JSON.stringify(compactJournal([...readJournal(storageKey), entry], now)),
        );
      } catch {
        // BroadcastChannel sigue cubriendo pestañas activas si el almacenamiento
        // del navegador está deshabilitado o agotado.
      }
      channel?.postMessage(entry);
    },
    publishResolution(resolution) {
      if (!acceptStream(resolution.streamId)) return;
      if (resolution.states.length === 0 && resolution.records.length === 0) return;
      const message: ResolutionMessage = {
        type: 'resolution',
        id: crypto.randomUUID(),
        publishedAt: Date.now(),
        resolution,
      };
      seenResolutions.add(message.id);
      rememberCursor(resolution.cursor);
      filterStaleResolutionValues(resolution);
      try {
        localStorage.setItem(
          resolutionStorageKey,
          JSON.stringify(compactResolutionJournal([
            ...readResolutionJournal(resolutionStorageKey),
            message,
          ], message.publishedAt)),
        );
      } catch {
        // BroadcastChannel mantiene la entrega inmediata si el almacenamiento falla.
      }
      channel?.postMessage(message);
    },
    consumePending() {
      const available = compactJournal([...new Map([
        ...memoryJournal, ...readJournal(storageKey).map(entry => [entry.id, entry] as const),
      ]).values()].sort((left, right) => left.publishedAt - right.publishedAt), Date.now());
      memoryJournal.clear();
      available.forEach(entry => memoryJournal.set(entry.id, entry));
      const latest = available.at(-1);
      if (latest) acceptStream(latest.delta.streamId);
      const pending = available.filter(entry => entry.delta.streamId === currentStreamId
        && entry.delta.cursor > consumedCursor);
      if (pending.length === 0) return null;
      rememberCursor(Math.max(...pending.map(entry => entry.delta.cursor)));
      const changes = new Map<string, GovernedOperationsDelta['changes'][number]>();
      for (const entry of pending) {
        for (const change of entry.delta.changes) {
          const key = changeKey(change);
          if ((resolvedChanges.get(key) ?? 0) < entry.delta.cursor) changes.set(key, change);
        }
      }
      if (changes.size === 0) return null;
      return {
        ...(currentStreamId ? { streamId: currentStreamId } : {}),
        cursor: Math.max(...pending.map(entry => entry.delta.cursor)),
        changes: [...changes.values()],
      };
    },
    replayPendingResolutions,
    subscribe(listener) {
      listeners.add(listener);
      return () => listeners.delete(listener);
    },
    subscribeResolution(listener) {
      resolutionListeners.add(listener);
      pendingResolutions.splice(0).forEach(listener);
      return () => resolutionListeners.delete(listener);
    },
    subscribeRecovery(listener) {
      recoveryListeners.add(listener);
      return () => recoveryListeners.delete(listener);
    },
    dispose() {
      listeners.clear();
      resolutionListeners.clear();
      recoveryListeners.clear();
      window.removeEventListener('storage', onStorage);
      channel?.close();
    },
  };
}
