import { useCallback, useEffect, useRef, useState } from 'react';
import type { ExecutionQueueItemLogDto } from '@/features/worker-operations/api/workerOperations.dto';
import type {
  WorkerLogTimelineEntry,
  WorkerLogTimelineSnapshot,
  WorkerLogTimelineValues,
} from '../domain/workerLog.types';

const SECOND_MS = 1_000;
const MAX_ENTRIES_PER_BUCKET = 8;
const EMPTY_TIMELINE: WorkerLogTimelineSnapshot = { total: 0, buckets: [] };

interface MutableTimelineBucket {
  values: WorkerLogTimelineValues;
  entries: WorkerLogTimelineEntry[];
}

function emptyValues(): WorkerLogTimelineValues {
  return { error: 0, warning: 0, information: 0, debug: 0, other: 0 };
}

function timelineLevel(level: string): keyof WorkerLogTimelineValues {
  const normalized = level.trim().toLowerCase();
  if (normalized === 'error' || normalized === 'critical') return 'error';
  if (normalized === 'warning') return 'warning';
  if (normalized === 'information') return 'information';
  if (normalized === 'debug') return 'debug';
  return 'other';
}

export function useWorkerLogsTimeline(filterKey: string) {
  const bucketsRef = useRef(new Map<number, MutableTimelineBucket>());
  const totalRef = useRef(0);
  const [timeline, setTimeline] = useState<WorkerLogTimelineSnapshot>(EMPTY_TIMELINE);

  useEffect(() => {
    bucketsRef.current.clear();
    totalRef.current = 0;
    setTimeline(EMPTY_TIMELINE);
  }, [filterKey]);

  const appendLogs = useCallback((logs: readonly ExecutionQueueItemLogDto[]) => {
    if (logs.length === 0) return;

    let added = 0;
    for (const log of logs) {
      const timestamp = new Date(log.timestamp).getTime();
      if (!Number.isFinite(timestamp)) continue;
      const bucketTimestamp = Math.floor(timestamp / SECOND_MS) * SECOND_MS;
      const bucket = bucketsRef.current.get(bucketTimestamp) ?? {
        values: emptyValues(),
        entries: [],
      };
      const level = timelineLevel(log.level);
      bucket.values[level] += 1;
      if (bucket.entries.length < MAX_ENTRIES_PER_BUCKET) {
        bucket.entries.push({
          level,
          message: log.message ?? '',
          queueName: log.queueName,
          status: log.status,
          workerName: log.lockedByWorkerName,
          executionQueueItemId: log.executionQueueItemId ? String(log.executionQueueItemId) : null,
        });
      }
      bucketsRef.current.set(bucketTimestamp, bucket);
      added += 1;
    }
    if (added === 0) return;

    totalRef.current += added;
    setTimeline({
      total: totalRef.current,
      buckets: Array.from(bucketsRef.current.entries())
        .sort(([left], [right]) => left - right)
        .map(([timestamp, bucket]) => ({
          timestamp,
          values: { ...bucket.values },
          total: Object.values(bucket.values).reduce((sum, count) => sum + count, 0),
          entries: [...bucket.entries],
        })),
    });
  }, []);

  return { timeline, appendLogs };
}
