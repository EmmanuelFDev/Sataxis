import { useEffect } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useExecutionQueueRealtime } from '@/shared/governed-operations/ExecutionQueueRealtimeProvider';

export function useAccessDeviationsRealtime() {
  const client = useQueryClient();
  const subscribe = useExecutionQueueRealtime();
  useEffect(() => {
    let timer: ReturnType<typeof setTimeout> | undefined;
    const refresh = () => {
      if (timer) return;
      timer = setTimeout(() => {
        timer = undefined;
        void client.invalidateQueries({ queryKey: DOMAIN_QUERIES.accessDeviations.keys.domain, refetchType: 'active' });
      }, 2_000);
    };
    const unsubscribe = subscribe({ executionQueueJobsChanged: refresh, reconnected: refresh });
    return () => { unsubscribe(); if (timer) clearTimeout(timer); };
  }, [client, subscribe]);
}
