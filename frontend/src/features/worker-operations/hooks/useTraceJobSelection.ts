import { useEffect, useState } from 'react';
import type { EntityId } from '@/shared/entityId';
import type { ExecutionQueueTraceItem, ExecutionQueueTraceSection } from '../executionQueueTraceTypes';
import type { TraceFilters } from './useExecutionQueueTrace';
import type { QueueAction } from '../api/workerOperations.dto';

export type TraceQueueAction = Exclude<QueueAction, 'observe'>;
export const TRACE_BATCH_LIMIT = 200;
export const TRACE_JOB_ACTIONS = [
  { action: 'retry', capability: 'canRetry', label: 'Reintentar' },
  { action: 'pause', capability: 'canPause', label: 'Pausar' },
  { action: 'resume', capability: 'canResume', label: 'Reanudar' },
  { action: 'cancel', capability: 'canCancel', label: 'Cancelar' },
] as const;

export const traceJobSelectable = (row: ExecutionQueueTraceItem) => row.kind === 'job'
  && !row.isHistoricalFailure
  && TRACE_JOB_ACTIONS.some(action => row.actionCapabilities?.[action.capability].allowed === true);

export function useTraceJobSelection(id: EntityId, section: ExecutionQueueTraceSection, filters: TraceFilters,
  rows: ExecutionQueueTraceItem[]) {
  const [selected, setSelected] = useState<ExecutionQueueTraceItem[]>([]);
  const scope = JSON.stringify([id, section, filters.search, filters.status, Boolean(filters.directChildrenOnly)]);
  useEffect(() => { setSelected([]); }, [scope]);
  useEffect(() => {
    setSelected(current => {
      const updated = current.map(item => rows.find(row => row.id === item.id) ?? item);
      return updated.every((item, index) => item === current[index]) ? current : updated;
    });
  }, [rows]);
  const changeSelectedIds = (ids: (string | number)[]) => setSelected(current => {
    const knownRows = new Map([...current, ...rows].map(row => [row.id, row]));
    const previousIds = new Set(current.map(row => row.id));
    return ids.flatMap(value => {
      const row = typeof value === 'string' ? knownRows.get(value) : undefined;
      return row && (previousIds.has(row.id) || traceJobSelectable(row)) ? [row] : [];
    }).slice(0, TRACE_BATCH_LIMIT);
  });
  return { selected, changeSelectedIds, clear: () => setSelected([]) };
}
