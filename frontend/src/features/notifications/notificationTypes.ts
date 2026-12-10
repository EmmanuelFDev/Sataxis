import type { ApprovalFlow, ApprovalStep } from '@/shared/governed-operations/approvalFlow';
import type { ChangeReviewContext } from '@/shared/governed-operations/changeReview';
import type { EntityListNavigationKind } from '@/shared/navigation/entityListNavigation';

export type NotificationReadFilter = 'All' | 'Read' | 'Unread';
export type NotificationBulkAction = 'Read' | 'Unread' | 'Archive' | 'Restore';
export const notificationKinds = ['ApprovalPending', 'ApprovalResolved', 'ProcessResult', 'ProcessStarted', 'ProcessControl', 'ProcessAttention', 'ConnectorFailure',
  'ConnectorRecovery', 'AccessExecutionResult', 'AccessVerificationResult', 'AccessReasonPending', 'OrganizationalEvent'] as const;
export type NotificationKind = typeof notificationKinds[number];
export type NotificationSeverity = 'Information' | 'Attention' | 'Success' | 'Warning' | 'Error';

export interface NotificationEventState {
  code: string; label: string; severity: NotificationSeverity; description: string;
  decidedAt: string | null; decidedBy: string | null;
  changedAt?: string | null; resolutionEventId?: string | null;
}

export interface UserNotification {
  id: string; kind: string; title: string; summary: string; severity: string;
  occurredAt: string; receivedAt: string; isRead: boolean; readAt: string | null; isArchived: boolean;
  reference: string; sourceType: string; sourceId: string; resourceType: string; resourceId: string | null;
  rowVersion: string; resourceDeleted: boolean; canApprove: boolean; canReject: boolean; requiresAction: boolean;
  approvalWorkflowId: string | null; approvalLevel: number | null;
  receiptReason?: string;
  event?: NotificationEventSummary | null;
  state?: NotificationEventState | null;
  eventDateLabel?: string;
  processSummary?: string | null;
  summaryEmphasis?: string[];
}
export interface NotificationFilter {
  search: string; read: NotificationReadFilter; kind: NotificationKind | ''; severity: NotificationSeverity | '';
  archived: boolean; requiresAction: boolean;
}
export interface OperationNotification {
  taskId: string;
  outcome: 'Completed' | 'Failed' | 'Rejected' | 'Cancelled';
  modelApplied: boolean;
  notification: UserNotification;
}
export interface NotificationListRequest extends NotificationFilter {
  page: number; pageSize: number; cursor?: string; sortBy?: string; sortDir?: 'asc' | 'desc';
}
export interface NotificationPage {
  items: UserNotification[]; total: number; page: number; pageSize: number; nextCursor: string | null;
}
export interface NotificationSummary { totalCount: number; inboxCount: number; archivedCount: number; unreadCount: number; actionRequiredCount: number; recent: UserNotification[]; serverTime: string; }
export interface NotificationResourceLink {
  kind: EntityListNavigationKind | 'accessDeviation' | 'certificationCampaign' | 'certificationRun' | 'certificationItem' | 'connectorRun' | 'reportRun' | 'reportDefinition' | 'scheduledJob';
  id: string; label: string; parentId: string | null;
}
export interface NotificationEventFact { label: string; value: string; valueType: 'Text' | 'DateTime'; }
export interface NotificationEventSummary {
  operation: string; resource: string; facts: NotificationEventFact[]; primaryResource: NotificationResourceLink | null; outcome: string;
}
export interface NotificationContext extends ChangeReviewContext { event?: NotificationEventSummary | null; isPublicEventSnapshot?: boolean; }
export interface RelatedNotification { id: string; title: string; kind: string; occurredAt: string; }
export interface NotificationMetricGroup {
  label: string; total: number; completed: number | null; failed: number | null; warnings: number | null;
  rejected: number | null; cancelled: number | null; pending: number | null;
}
export interface NotificationAccessResolution { taskId: string; description: string; }
export interface NotificationDetail { approvalFlow?: ApprovalFlow | null; notification: UserNotification; currentStatus: string | null; approvalSteps: ApprovalStep[]; context?: NotificationContext; businessReference: string; resources?: NotificationResourceLink[]; accessReasonTaskRowVersion?: string | null; canOpenOrigin?: boolean; relatedNotifications?: RelatedNotification[]; resultMetrics?: NotificationMetricGroup[]; resultResolutions?: NotificationAccessResolution[]; processDetails?: string | null; }
export interface NotificationReasonDraft { text: string; rowVersion: string; }

export function notificationReasonVersion(detail: NotificationDetail | undefined): string | null {
  return detail?.notification.kind === 'AccessReasonPending' && detail.notification.requiresAction
    && !detail.notification.resourceDeleted ? detail.accessReasonTaskRowVersion ?? null : null;
}
export interface NotificationBulkRequest {
  operationId: string; action: NotificationBulkAction; ids?: string[]; selection?: NotificationFilter; excludedIds?: string[];
}
export interface NotificationBulkResult {
  operationId: string; action: string; selected: number; modified: number; omitted: number; pending: number; isCompleted: boolean;
}
export interface NotificationSettings {
  generalTechnicalOwnerPersonId: string | null; retentionDays: number; rowVersion: string;
}
export const initialNotificationFilter: NotificationFilter = { search: '', read: 'All', kind: '', severity: '', archived: false, requiresAction: false };
