import type { GovernedModelTaskResult } from '@/shared/governed-operations/governedModelChangeFeedback';
import type { EntityId } from '@/shared/entityId';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';

export type JsonValue =
  | string
  | number
  | boolean
  | null
  | JsonValue[]
  | { [key: string]: JsonValue };

export type ScheduleType =
  | 'Manual'
  | 'Once'
  | 'Hourly'
  | 'Daily'
  | 'Weekly'
  | 'Monthly'
  | 'Quarterly'
  | 'Cron';

export type ScheduledJobStatus =
  | 'Idle'
  | 'Queued'
  | 'Scheduled'
  | 'Ready'
  | 'Running'
  | 'Completed'
  | 'CompletedWithWarnings'
  | 'Failed'
  | 'Paused'
  | 'Disabled'
  | 'Cancelled'
  | 'Retry';

export type WeekDay = 'MON' | 'TUE' | 'WED' | 'THU' | 'FRI' | 'SAT' | 'SUN';

export interface ScheduledJob {
  canConfigureReport?: boolean;
  governedTask?: GovernedModelTaskResult | null;
  notificationRecipientUserIds?: string[];
  id: EntityId;
  code: string;
  name: string;
  jobType: string;
  scheduleType: ScheduleType;
  cronExpression: string;
  parametersJson: string;
  connectorId: EntityId | null;
  connectorName: string;
  isEnabled: boolean;
  status: ScheduledJobStatus;
  lastRunAt: string | null;
  nextRunAt: string | null;
  lastResultMessage: string;
  createdAt: string;
  updatedAt: string | null;
  deletedAt: string | null;
  isDeleted: boolean;
  deletionPending: boolean;
  deletionTaskId: EntityId | null;
  governedOperations: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
  rowVersion: string;
}

export interface ScheduledJobParameters {
  startDate?: string;
  startTime?: string;
  daysOfWeek?: WeekDay[];
  dayOfMonth?: number;
  scheduleBuiltBy?: string;
  connectorId?: EntityId | '';
  dryRun?: boolean;
  [key: string]: JsonValue | undefined;
}

export interface ScheduledJobFormValues {
  notificationRecipientUserIds?: string[];
  name: string;
  connectorId: EntityId | '';
  scheduleType: ScheduleType;
  isEnabled: boolean;
  startDate: string;
  startTime: string;
  weekDays: WeekDay[];
  monthDay: string;
  cronExpression: string;
}

export interface ScheduledJobCreateRequest {
  operationReason?: string | null;
  notificationRecipientUserIds?: string[];
  code: string;
  name: string;
  jobType: string;
  scheduleType: ScheduleType;
  cronExpression: string;
  parametersJson: string;
  isEnabled: boolean;
  nextRunAt: string | null;
}

export interface ScheduledJobRun {
  pendingOperations?: GovernedOperationSummary[];
  id: EntityId | string;
  startedAt: string;
  finishedAt: string | null;
  status: string;
  resultMessage: string | null;
  detailsJson: string | null;
}

export interface ScheduledJobRunHistory {
  jobId: EntityId;
  name: string;
  module: string;
  status: string;
  items: ScheduledJobRun[];
  total: number;
  page: number;
  pageSize: number;
}
