import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import { fetchScheduledQueueState, toggleQueuePause } from '../api/scheduledJobsRepository';

export function useScheduledQueueControl() {
  const queryClient = useQueryClient();
  const { notifySuccess, notifyError } = useToastNotification();

  const queueQuery = useQuery({
    queryKey: [...DOMAIN_QUERIES.scheduledJobs.keys.queue, 'state'],
    queryFn: fetchScheduledQueueState,
    select: data => Boolean(data?.paused),
  });

  const isPaused = Boolean(queueQuery.data);

  const mutation = useMutation({
    mutationFn: (pause: boolean) => toggleQueuePause(pause),
    onSuccess: async (_, pause) => {
      notifySuccess(`La cola de trabajo fue ${pause ? 'pausada' : 'reactivada'}.`);
      await queryClient.invalidateQueries({
        queryKey: DOMAIN_QUERIES.scheduledJobs.keys.domain,
      });
    },
    onError: (err: unknown) => {
      notifyError(
        err instanceof Error ? err.message : 'No se pudo cambiar el estado de la cola.',
      );
    },
  });

  return {
    isPaused,
    isLoading: queueQuery.isLoading,
    isPending: mutation.isPending,
    toggleQueue: () => mutation.mutate(!isPaused),
    toggleQueueAsync: (pause: boolean) => mutation.mutateAsync(pause),
  };
}
