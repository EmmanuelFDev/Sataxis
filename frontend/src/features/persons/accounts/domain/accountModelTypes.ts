import type { GovernedModelTaskResult } from '@/shared/governed-operations/governedModelChangeFeedback';
import type { AccountEditSubmission } from './accountEditorTypes';
import type { PersonAccountRecipientRetirement } from './personAccountRecipientTypes';

export interface SaveAccountModelRequest {
  rowVersion: string;
  username: string;
  domain: string | null;
  isPrivileged: boolean;
  notes: string;
  status: 'Active' | 'Inactive';
  mainAccountChange: Omit<NonNullable<AccountEditSubmission['mainAccountChange']>, 'operationReason'> | null;
  addedConnectorIds: string[];
  preparation?: { connectorId: string; applicationIds: string[] };
  removedRecipients: Array<{ businessApplicationId: string; connectorId: string; rowVersion: string }>;
  operationReason: string;
}

export interface AccountModelSaveResponse {
  accountId: string;
  changed: boolean;
  task: GovernedModelTaskResult | null;
  retirement?: PersonAccountRecipientRetirement | null;
}
