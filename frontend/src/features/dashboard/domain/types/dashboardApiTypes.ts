import type { z } from 'zod';
import type {
  DashboardAccessSchema,
  DashboardCampaignSchema,
  DashboardCatalogSchema,
  DashboardConnectorRunSchema,
  DashboardConnectorSchema,
  DashboardDataQualitySchema,
  DashboardDeviationSeveritySchema,
  DashboardDeviationTypeSchema,
  DashboardErrorsSchema,
  DashboardKpisSchema,
  DashboardPeopleSchema,
  DashboardRangeSchema,
  DashboardRemediationTaskSchema,
  DashboardScheduledJobRunSchema,
  DashboardScheduledJobSchema,
  DashboardTaskPipelineSchema,
  DashboardTaskProgressSchema,
  WorkbenchDashboardSchema,
  WorkerQueueMetricsSchema,
  WorkerQueueItemSchema,
  WorkerQueueLogSchema,
  WorkerNodeSchema,
} from '../schemas/dashboardSchemas';

export type DashboardRange = z.infer<typeof DashboardRangeSchema>;
export type DashboardCampaign = z.infer<typeof DashboardCampaignSchema>;
export type DashboardRemediationTask = z.infer<typeof DashboardRemediationTaskSchema>;
export type DashboardConnectorRun = z.infer<typeof DashboardConnectorRunSchema>;
export type DashboardConnector = z.infer<typeof DashboardConnectorSchema>;
export type DashboardDeviationType = z.infer<typeof DashboardDeviationTypeSchema>;
export type DashboardDeviationSeverity = z.infer<typeof DashboardDeviationSeveritySchema>;
export type DashboardScheduledJob = z.infer<typeof DashboardScheduledJobSchema>;
export type DashboardScheduledJobRun = z.infer<typeof DashboardScheduledJobRunSchema>;
export type DashboardKpis = z.infer<typeof DashboardKpisSchema>;
export type DashboardErrors = z.infer<typeof DashboardErrorsSchema>;
export type DashboardPeople = z.infer<typeof DashboardPeopleSchema>;
export type DashboardAccess = z.infer<typeof DashboardAccessSchema>;
export type DashboardCatalog = z.infer<typeof DashboardCatalogSchema>;
export type DashboardDataQuality = z.infer<typeof DashboardDataQualitySchema>;
export type DashboardTaskPipeline = z.infer<typeof DashboardTaskPipelineSchema>;
export type DashboardTaskProgress = z.infer<typeof DashboardTaskProgressSchema>;

export type WorkbenchDashboard = z.infer<typeof WorkbenchDashboardSchema>;
export type WorkerQueueMetrics = z.infer<typeof WorkerQueueMetricsSchema>;
export type WorkerQueueItem = z.infer<typeof WorkerQueueItemSchema>;
export type WorkerQueueLog = z.infer<typeof WorkerQueueLogSchema>;
export type WorkerNode = z.infer<typeof WorkerNodeSchema>;
