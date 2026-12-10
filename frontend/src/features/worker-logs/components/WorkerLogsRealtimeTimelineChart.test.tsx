// @vitest-environment jsdom

import { describe, expect, it } from 'vitest';
import { bucketTooltipPages, buildTimelineBuckets } from './WorkerLogsRealtimeTimelineChart';
import type { WorkerLogTimelineBucket } from '../domain/workerLog.types';

function makeBucket(timestamp: number, info = 1, error = 0): WorkerLogTimelineBucket {
  return {
    timestamp,
    values: { error, warning: 0, information: info, debug: 0, other: 0 },
    total: info + error,
  };
}

describe('WorkerLogsRealtimeTimelineChart — buildTimelineBuckets y tooltip paginado', () => {
  it('conserva únicamente los buckets con actividad consecutivos sin insertar huecos vacíos', () => {
    const base = Date.UTC(2026, 10, 27, 12, 58, 0);
    const input: WorkerLogTimelineBucket[] = [
      makeBucket(base, 1, 0),
      makeBucket(base + 20_000, 2, 1),
      makeBucket(base + 45_000, 0, 0),
      makeBucket(base + 52_000, 1, 3),
    ];

    const result = buildTimelineBuckets(input);

    expect(result).toHaveLength(3);
    expect(result.map(b => b.timestamp)).toEqual([
      base,
      base + 20_000,
      base + 52_000,
    ]);
    expect(result.every(b => b.total > 0)).toBe(true);
  });

  it('limita la ventana a los últimos 96 buckets con actividad', () => {
    const base = Date.UTC(2026, 10, 27, 12, 0, 0);
    const input = Array.from({ length: 120 }, (_, i) => makeBucket(base + i * 5_000, 1));

    const result = buildTimelineBuckets(input);

    expect(result).toHaveLength(96);
    expect(result[0].timestamp).toBe(base + 24 * 5_000);
    expect(result.at(-1)?.timestamp).toBe(base + 119 * 5_000);
  });

  it('arma páginas de tooltip con resumen del instante y detalle individual de cada evento del bucket', () => {
    const base = Date.UTC(2026, 10, 27, 12, 58, 52);
    const bucket: WorkerLogTimelineBucket = {
      timestamp: base,
      values: { error: 1, warning: 0, information: 1, debug: 0, other: 0 },
      total: 2,
      entries: [
        {
          level: 'information',
          queueName: 'AccessProvisioning',
          message: 'Trabajo tomado por worker',
          status: 'Running',
          workerName: 'WORKER-1',
          executionQueueItemId: '1741bc68-0000-0000-0000-000000000001',
        },
        {
          level: 'error',
          queueName: 'AccessProvisioning',
          message: 'Falló la operación externa',
          status: 'Failed',
          executionQueueItemId: 'b6f57b67-0000-0000-0000-000000000002',
        },
      ],
    };

    const pages = bucketTooltipPages(bucket, 'America/Argentina/Buenos_Aires');

    expect(pages).toHaveLength(3);
    expect(pages[0].title).toBe('2 registros');
    expect(pages[1].title).toBe('Trabajo tomado por worker');
    expect(pages[2].title).toBe('Falló la operación externa');
  });
});
