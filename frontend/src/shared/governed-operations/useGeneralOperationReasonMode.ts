import { useGeneralOperationReasonMode as useReasonMode } from '@/features/access-approval-policy/hooks/useGeneralOperationReasonMode';

export function useGeneralOperationReasonMode() {
  return useReasonMode().mode;
}
