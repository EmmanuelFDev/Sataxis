export interface PersonOrganizationalAssignmentSaveResult {
  saved: true;
  id: string;
  queued: boolean;
  executionQueueItemId: string | null;
}
