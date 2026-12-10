export interface PersonPrimaryAssignmentChangeResult {
  changed: boolean;
  id?: string;
  primaryAssignmentId?: string;
  previousPrimaryAssignmentId?: string | null;
  queued?: boolean;
  executionQueueItemId?: string | null;
}
