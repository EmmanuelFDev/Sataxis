import { useState } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import { workerOperationsApi } from '../api/workerOperationsApi';
import { useGeneralOperationReasonMode } from '@/features/access-approval-policy/hooks/useGeneralOperationReasonMode';

const queries = DOMAIN_QUERIES.executionQueue;

export interface UseWorkerProcessingToggleProps {
  isPaused: boolean;
  settingsLoaded: boolean;
}

export function useWorkerProcessingToggle({ isPaused, settingsLoaded }: UseWorkerProcessingToggleProps) {
  const queryClient = useQueryClient();
  const { notifySuccess, notifyError } = useToastNotification();
  const [isDialogOpen, setIsDialogOpen] = useState(false);
  const [reason, setReason] = useState('');
  const reasonMode = useGeneralOperationReasonMode(settingsLoaded);

  const targetStatePaused = !isPaused;

  const mutation = useMutation({
    mutationFn: async (operativeReason?: string) => {
      return workerOperationsApi.setProcessingState(targetStatePaused, operativeReason);
    },
    onSuccess: async () => {
      await queryClient.invalidateQueries({ queryKey: queries.keys.domain });
      const successMessage = targetStatePaused
        ? 'Se pausó el procesamiento global del Worker de forma segura.'
        : 'Se reanudó el procesamiento global del Worker de forma segura.';
      notifySuccess(successMessage);
      setIsDialogOpen(false);
      setReason('');
    },
    onError: (error) => {
      const errorMessage = error instanceof Error
        ? error.message
        : 'No se pudo modificar el estado de procesamiento del Worker.';
      notifyError(errorMessage);
    },
  });

  const requestToggle = () => {
    if (!settingsLoaded || mutation.isPending) return;
    if (!reasonMode.isReady) return;
    setReason('');
    setIsDialogOpen(true);
  };

  const cancelToggle = () => {
    setIsDialogOpen(false);
    setReason('');
  };

  const confirmToggle = async () => {
    if (!reasonMode.isReady || (reasonMode.mode === 'Required' && !reason.trim())) return;
    await mutation.mutateAsync(reason.trim());
  };

  return {
    isActive: !isPaused,
    isPaused,
    isProcessing: mutation.isPending,
    isDialogOpen,
    reason,
    reasonMode: reasonMode.mode,
    targetStatePaused,
    canToggle: settingsLoaded && reasonMode.isReady && !mutation.isPending,
    setReason,
    requestToggle,
    cancelToggle,
    confirmToggle,
  };
}
