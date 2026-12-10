import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { accessChangeTasksApi } from '../api/accessChangeTasksApi';

export interface AccessChangeTaskGovernance {
  currentSysUserCanApprove: boolean;
}

export function useAccessChangeTaskGovernanceQuery(enabled = true) {
  const queries = DOMAIN_QUERIES.accessChangeTasks;

  return useQuery<AccessChangeTaskGovernance>({
    queryKey: queries.keys.governance,
    queryFn: async ({ signal }) => {
      const dto = await accessChangeTasksApi.getApprovalCapability(signal);
      return {
        currentSysUserCanApprove:
          (dto.currentSysUserCanApprove ?? dto.CurrentSysUserCanApprove) === true,
      };
    },
    ...queries.governance,
    enabled,
  });
}
