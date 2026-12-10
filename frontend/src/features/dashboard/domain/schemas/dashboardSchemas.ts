import { z } from 'zod';

/**
 * Schema compartido para timestamps reales en formato ISO 8601 con zona horaria/offset.
 */
export const dashboardDateTimeSchema = z.string().datetime({ offset: true });

/**
 * Schema compartido para identificadores únicos universales (UUID).
 */
export const dashboardIdSchema = z.string().uuid();
// La proyección pública de la API omite los identificadores cuyo valor es nulo.
const nullableDashboardIdSchema = dashboardIdSchema.nullish().transform(value => value ?? null);

export const DashboardRangeSchema = z.object({
  key: z.string(),
  label: z.string(),
  from: dashboardDateTimeSchema,
  to: dashboardDateTimeSchema,
});

export const DashboardCampaignSchema = z.object({
  id: dashboardIdSchema,
  code: z.string(),
  name: z.string(),
  type: z.string(),
  status: z.string(),
  currentStage: z.string().nullable(),
  startDate: dashboardDateTimeSchema.nullable(),
  endDate: dashboardDateTimeSchema.nullable(),
  createdAt: dashboardDateTimeSchema,
  updatedAt: dashboardDateTimeSchema.nullable(),
  totalItems: z.number(),
  evaluatedItems: z.number(),
  compliantItems: z.number(),
  findingItems: z.number(),
  notEvaluableItems: z.number(),
  highRiskItems: z.number(),
  technicalProgressPercentage: z.number(),
});

export const DashboardRemediationTaskSchema = z.object({
  id: dashboardIdSchema,
  taskNumber: z.string(),
  certificationCampaignId: nullableDashboardIdSchema,
  certificationItemId: nullableDashboardIdSchema,
  accessDeviationId: nullableDashboardIdSchema,
  remediationType: z.string(),
  status: z.string(),
  recommendedAction: z.string().nullable(),
  isAutomatic: z.boolean(),
  dueDate: dashboardDateTimeSchema.nullable(),
  executedAt: dashboardDateTimeSchema.nullable(),
  verifiedAt: dashboardDateTimeSchema.nullable(),
  resultSummary: z.string().nullable(),
  evidenceReference: z.string().nullable(),
  errorMessage: z.string().nullable(),
  createdAt: dashboardDateTimeSchema,
  updatedAt: dashboardDateTimeSchema.nullable(),
});

export const DashboardConnectorRunSchema = z.object({
  id: dashboardIdSchema,
  runNumber: z.string(),
  connectorId: nullableDashboardIdSchema,
  status: z.string(),
  triggeredBy: z.string().nullable(),
  dryRun: z.boolean(),
  startedAt: dashboardDateTimeSchema,
  finishedAt: dashboardDateTimeSchema.nullable(),
  recordsRead: z.number(),
  recordsNormalized: z.number(),
  errorCount: z.number(),
  warningCount: z.number(),
  summary: z.string().nullable(),
});

export const DashboardConnectorSchema = z.object({
  id: dashboardIdSchema,
  code: z.string(),
  name: z.string(),
  type: z.string(),
  technicalPlatformId: nullableDashboardIdSchema,
  status: z.string(),
  readOnlyMode: z.boolean(),
  supportsRemediation: z.boolean(),
  configurationJson: z.string().nullable(),
  description: z.string().nullable(),
});

export const DashboardDeviationTypeSchema = z.object({
  type: z.string(),
  count: z.number(),
});

export const DashboardDeviationSeveritySchema = z.object({
  severity: z.string(),
  count: z.number(),
});

export const DashboardScheduledJobSchema = z.object({
  id: dashboardIdSchema,
  code: z.string(),
  name: z.string(),
  jobType: z.string(),
  scheduleType: z.string(),
  isEnabled: z.boolean(),
  status: z.string(),
  lastRunAt: dashboardDateTimeSchema.nullable(),
  nextRunAt: dashboardDateTimeSchema.nullable(),
  lastResultMessage: z.string().nullable(),
  queueState: z.string(),
});

export const DashboardScheduledJobRunSchema = z.object({
  id: dashboardIdSchema,
  scheduledJobId: nullableDashboardIdSchema,
  startedAt: dashboardDateTimeSchema,
  finishedAt: dashboardDateTimeSchema.nullable(),
  status: z.string(),
  resultMessage: z.string().nullable(),
});

export const DashboardKpisSchema = z.object({
  campaignsActive: z.number(),
  campaignsTotal: z.number(),
  campaignsCompleted: z.number(),
  certificationsExecuted: z.number(),
  certificationExecutions: z.number(),
  certificationRunsRunning: z.number(),
  technicalEvaluationProgress: z.number(),
  runsPendingVerification: z.number(),
  deviationsOpen: z.number(),
  accessDeviationsOpen: z.number().optional(),
  accountDeviationsOpen: z.number().optional(),
  deviationsCritical: z.number(),
  connectorsDefined: z.number(),
  connectorRuns: z.number(),
  remediationsTotal: z.number(),
  remediationsPending: z.number(),
  remediationsClosed: z.number(),
  remediationProgress: z.number(),
  personsTotal: z.number(),
  personsActive: z.number(),
  personsInactive: z.number(),
  tribesActive: z.number(),
  squadsActive: z.number(),
  tribeAssignments: z.number(),
  accountsTotal: z.number(),
  privilegedAccounts: z.number(),
  orphanAccounts: z.number(),
  rolesTotal: z.number(),
  permissionsTotal: z.number(),
  criticalPermissions: z.number(),
  technicalPlatformsTotal: z.number(),
  applicationsTotal: z.number(),
  generatedAtUtc: dashboardDateTimeSchema,
  rangeKey: z.string(),
  rangeLabel: z.string(),
});

export const DashboardErrorsSchema = z.object({
  scheduled: z.array(DashboardScheduledJobRunSchema),
  connectors: z.array(DashboardConnectorRunSchema),
  accessRemediationTasks: z.array(DashboardRemediationTaskSchema),
});

export const DashboardPeopleSchema = z.object({
  totalPersons: z.number(),
  activePersons: z.number(),
  inactivePersons: z.number(),
});

export const DashboardAccessSchema = z.object({
  accounts: z.number(),
  roles: z.number(),
  permissions: z.number(),
  privilegedAccounts: z.number(),
  orphanAccounts: z.number(),
  criticalPermissions: z.number(),
});

export const DashboardCatalogSchema = z.object({
  technicalPlatforms: z.number(),
  applications: z.number(),
});

export const DashboardDataQualitySchema = z.object({
  accountsWithoutPerson: z.number(),
  systemsWithoutOwner: z.number(),
});

export const DashboardTaskPipelineSchema = z.object({
  total: z.number(),
  pending: z.number(),
  running: z.number(),
  verifying: z.number(),
  completed: z.number(),
  failed: z.number(),
  cancelledOrRejected: z.number(),
  completionPercentage: z.number(),
});

export const DashboardTaskProgressSchema = z.object({
  accessOperations: DashboardTaskPipelineSchema,
  modelChanges: DashboardTaskPipelineSchema,
});

export const WorkbenchDashboardSchema = z.object({
  status: z.string(),
  source: z.string(),
  generatedAtUtc: dashboardDateTimeSchema,
  range: DashboardRangeSchema,
  activeCampaigns: z.array(DashboardCampaignSchema),
  campaigns: z.array(DashboardCampaignSchema),
  scheduledCampaigns: z.array(DashboardScheduledJobSchema),
  scheduledJobs: z.array(DashboardScheduledJobSchema),
  scheduledJobRuns: z.array(DashboardScheduledJobRunSchema),
  accessRemediationTasks: z.array(DashboardRemediationTaskSchema),
  connectorRuns: z.array(DashboardConnectorRunSchema),
  connectors: z.array(DashboardConnectorSchema),
  deviationsByType: z.array(DashboardDeviationTypeSchema),
  deviationsBySeverity: z.array(DashboardDeviationSeveritySchema),
  accessTaskProgress: DashboardTaskProgressSchema,
  kpis: DashboardKpisSchema,
  errors: DashboardErrorsSchema,
  people: DashboardPeopleSchema,
  access: DashboardAccessSchema,
  catalog: DashboardCatalogSchema,
  dataQuality: DashboardDataQualitySchema,
});

export const WorkerQueueSettingSchema = z.object({
  queueName: z.string(),
  enabled: z.boolean(),
  maxConcurrency: z.number(),
  priorityWeight: z.number(),
  maxAttempts: z.number(),
  retryDelaySeconds: z.number(),
  timeoutMinutes: z.number(),
});

export const WorkerSettingsSchema = z.object({
  threads: z.number(),
  pollIntervalSeconds: z.number(),
  lockMinutes: z.number(),
  paused: z.boolean(),
  logLevel: z.string(),
  configVersion: z.number(),
  queues: z.array(WorkerQueueSettingSchema),
});

export const WorkerQueueItemSchema = z.object({
  id: dashboardIdSchema,
  queueName: z.string(),
  jobType: z.string(),
  operationType: z.string(),
  operationVersion: z.number(),
  status: z.string(),
  priority: z.string(),
  priorityWeight: z.number(),
  payloadJson: z.string(),
  requestSource: z.string(),
  entityType: z.string(),
  entitySequence: z.number().nullable(),
  correlationId: z.string(),
  availableAt: dashboardDateTimeSchema,
  startedAt: dashboardDateTimeSchema.nullable(),
  finishedAt: dashboardDateTimeSchema.nullable(),
  lockedUntil: dashboardDateTimeSchema.nullable(),
  lockedByWorkerName: z.string(),
  attempts: z.number(),
  maxAttempts: z.number(),
  lastHeartbeatAt: dashboardDateTimeSchema.nullable(),
  progressPercent: z.number(),
  progressCurrent: z.number(),
  progressTotal: z.number(),
  progressMessage: z.string(),
  waitingForResource: z.string(),
  waitingReasonCode: z.string(),
  lastProgressAt: dashboardDateTimeSchema.nullable(),
  pauseRequested: z.boolean(),
  pausedAt: dashboardDateTimeSchema.nullable(),
  pauseReason: z.string(),
  cancelRequested: z.boolean(),
  cancelRequestedAt: dashboardDateTimeSchema.nullable(),
  cancelReason: z.string(),
  resultJson: z.string(),
  errorMessage: z.string(),
});

export const WorkerQueueLogSchema = z.object({
  executionQueueItemId: nullableDashboardIdSchema,
  timestamp: dashboardDateTimeSchema,
  level: z.string(),
  message: z.string(),
  detailsJson: z.string(),
  queueName: z.string(),
  jobType: z.string(),
  status: z.string(),
  lockedByWorkerName: z.string(),
  correlationId: z.string(),
});

export const WorkerNodeSchema = z.object({
  workerName: z.string(),
  machineName: z.string(),
  serviceVersion: z.string(),
  status: z.string(),
  configuredThreads: z.number(),
  activeThreads: z.number(),
  configVersion: z.number(),
  lastHeartbeatAt: dashboardDateTimeSchema,
  startedAt: dashboardDateTimeSchema,
  detailsJson: z.string(),
});

export const WorkerQueueMetricsSchema = z.object({
  utc: dashboardDateTimeSchema,
  settings: WorkerSettingsSchema.nullable(),
  processingPaused: z.boolean().nullish(),
  disabledQueues: z.array(z.string()).nullish(),
  total: z.number(),
  pending: z.number(),
  running: z.number(),
  paused: z.number(),
  completedToday: z.number(),
  failedToday: z.number(),
  retry: z.number(),
  cancelledToday: z.number(),
  workersOnline: z.number(),
  lastHeartbeatAt: dashboardDateTimeSchema.nullable(),
  averageDurationSeconds: z.number(),
  byQueue: z.array(z.object({ queueName: z.string(), status: z.string(), count: z.number() })),
  byType: z.array(z.object({ key: z.string(), count: z.number() })),
  byStatus: z.array(z.object({ status: z.string(), count: z.number() })),
  runningItems: z.array(WorkerQueueItemSchema),
  pendingItems: z.array(WorkerQueueItemSchema),
  lastLogs: z.array(WorkerQueueLogSchema),
  workers: z.array(WorkerNodeSchema),
});
