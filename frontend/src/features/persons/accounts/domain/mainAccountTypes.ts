export interface MainAccountSource {
  personId: string;
  accountId: string | null;
  username: string | null;
  identityRevision: string | null;
  status: string;
  error: string | null;
  pendingTaskIds: string[];
  canUse: boolean;
  accountStatus?: string | null;
  pendingChanges?: { taskId: string; summary: string; reason: string; proposedAccountId: string | null;
    proposedUsername: string | null; proposedIsMainAccount: boolean | null }[];
}

export interface ChangeMainAccountRequest {
  accountId: string;
  isMainAccount: boolean;
  rowVersion: string;
  currentMainAccountId: string | null;
  currentMainAccountRevision: string | null;
  operationReason?: string | null;
}
