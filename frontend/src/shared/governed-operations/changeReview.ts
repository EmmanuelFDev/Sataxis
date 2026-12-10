import type { NotificationResourceLink } from '@/features/notifications/notificationTypes';

export interface ChangeReviewField {
  field: string;
  before: string;
  after: string;
  afterHasValue?: boolean;
  valueType?: 'Text' | 'DateTime';
  isNewValue?: boolean;
  beforeValue?: ChangeValuePresentation | null;
  afterValue?: ChangeValuePresentation | null;
}

export interface ChangeValuePresentation {
  kind: 'References' | 'Records';
  items: ChangeValueItem[];
}

export interface ChangeValueItem {
  key: string | null;
  text: string;
  properties: { label: string; value: string; valueType: 'Text' | 'DateTime' }[];
  hasProtectedContent: boolean;
  heading?: string;
}

export interface ChangeReviewContext {
  operation: string;
  resource: string;
  resourceType?: string;
  primaryResource?: NotificationResourceLink | null;
  resourceParts?: ChangeReviewResourcePart[];
  requestedBy: string;
  requestReason: string;
  operationReasonAuthor?: string | null;
  operationReasonInitiator?: string | null;
  taskActors?: ChangeReviewTaskActors | null;
  observations: string;
  changes: ChangeReviewField[];
  requestedEffect?: string | null;
  eventSummary?: string | null;
  changePresentation?: 'Comparison' | 'Removal' | 'Values';
  isRequestedScope?: boolean;
}

export interface ChangeReviewTaskActor {
  userId?: string | null;
  username: string;
  personName: string;
  accountDisplayName?: string | null;
  isSystem: boolean;
}

export interface ChangeReviewTaskActors {
  requester?: ChangeReviewTaskActor | null;
  initiator?: ChangeReviewTaskActor | null;
  reasonAuthor?: ChangeReviewTaskActor | null;
}

export interface ChangeReviewResourcePart {
  resourceType: string;
  resource: string;
  link: NotificationResourceLink | null;
}
