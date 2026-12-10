import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { useAgileStatusMutation } from '../../../shared/hooks/useAgileStatusMutation';
import { getChapter, updateChapter } from '../api/chaptersRepository';
import type { ChapterSummary } from '../domain/chapter.types';

const queryKeys = [
  DOMAIN_QUERIES.agileStructures.keys.domain,
  DOMAIN_QUERIES.agileRoleConfigurations.keys.domain,
];

export function useChapterStatusMutation() {
  return useAgileStatusMutation<ChapterSummary>({
    entityType: 'AgileChapter',
    label: item => `Chapter “${item.name}”`,
    queryKeys,
    changeStatus: async (item, status, reason) => {
      const current = await getChapter(item.id);
      if (current.status !== item.status || current.governedOperations.some(hasActiveGovernedOperationWork)) {
        throw new Error('La estructura cambió o tiene una operación pendiente. Actualice el listado.');
      }
      return updateChapter(current, {
        rowVersion: current.rowVersion,
        operationReason: reason,
        changes: { status },
      });
    },
  });
}
