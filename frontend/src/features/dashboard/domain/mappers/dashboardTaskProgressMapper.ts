import type { DashboardTaskProgress } from '../types/dashboardApiTypes';
import type {
  DashboardTaskPipelineData,
  DashboardTaskProgressData,
} from '../types/dashboardViewModels';

function mapPipeline(pipeline: DashboardTaskProgress['accessOperations']): DashboardTaskPipelineData {
  return {
    total: pipeline.total,
    pending: pipeline.pending,
    running: pipeline.running,
    verifying: pipeline.verifying,
    completed: pipeline.completed,
    failed: pipeline.failed,
    cancelledOrRejected: pipeline.cancelledOrRejected,
    completionPercentage: pipeline.completionPercentage,
  };
}

export function mapToDashboardTaskProgress(
  progress: DashboardTaskProgress,
): DashboardTaskProgressData {
  return {
    accessOperations: mapPipeline(progress.accessOperations),
    modelChanges: mapPipeline(progress.modelChanges),
  };
}
