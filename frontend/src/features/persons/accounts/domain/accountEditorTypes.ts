import type { EntityId } from '@/shared/entityId';
import type { ApprovalPreview } from '@/shared/governed-operations/approvalPreview';
import type { ChangeMainAccountRequest, MainAccountSource } from './mainAccountTypes';
import type {
  AccountConnectorRow,
  PersonAccountItem,
  PersonAccountRecipientItem,
} from './personAccountRecipientTypes';

export interface PersonAccountDraft {
  username: string;
  source: string;
  domain: string;
  isPrivileged: boolean;
  isMainAccount?: boolean;
  notes: string;
}

export type PersonAccountDraftField = keyof PersonAccountDraft;

export type AccountConnectorChangeAction = 'add' | 'remove';

export interface AccountConnectorChange {
  action: AccountConnectorChangeAction;
  connectorId: string;
  connectorName: string;
  reason: string;
}

export interface AccountConnectorChangeReason {
  action: AccountConnectorChangeAction;
  connectorId: string;
  connectorName: string;
  reason: string;
}

export type AccountConnectorChangeReasons = Record<string, AccountConnectorChangeReason>;

export type AccountConnectorDecision = {
  action: 'Create' | 'UseFirst' | 'UseExisting' | 'Omit';
  accountId: string;
};

export interface AccountEditSubmission {
  draft: PersonAccountDraft;
  connectorChanges: AccountConnectorChange[];
  mainAccountChange?: Omit<ChangeMainAccountRequest, 'accountId' | 'rowVersion'>;
  baseChange?: {
    reason: string;
  };
}

export interface DerivedAccessGroup {
  connectorId: string;
  connectorName: string;
  targets: Array<{
    id: string;
    applicationName: string;
    accessNames: string[];
  }>;
}

interface AccountEditorCommonProps {
  open: boolean;
  onClose: () => void;
  disabled?: boolean;
  busy?: boolean;
  draft: PersonAccountDraft;
  onDraftChange: <Field extends PersonAccountDraftField>(
    field: Field,
    value: PersonAccountDraft[Field],
  ) => void;
}

export interface AccountCreateMode {
  type: 'create';
  reason: string;
  onReasonChange: (reason: string) => void;
  firstConnectorId: string;
  onFirstConnectorChange: (connectorId: string) => void;
  platforms: { id: string; name: string }[];
  firstConnectorOptions: AccountConnectorRow[];
  replicate: boolean;
  onReplicateChange: (replicate: boolean) => void;
  includedRows: AccountConnectorRow[];
  omittedRows: AccountConnectorRow[];
  orderedRows: AccountConnectorRow[];
  connectorRows: AccountConnectorRow[];
  expectedConnectorCount: number;
  visibleAccounts: PersonAccountItem[];
  decisions: Record<string, AccountConnectorDecision>;
  onDecisionChange: (connectorId: string, decision: AccountConnectorDecision) => void;
  allowAccountReuse: boolean;
  preparation?: {
    canUseExpected: boolean;
    applicationIds: string[] | null;
    onChange: (applicationIds: string[] | null) => void;
  };
  onPreviewApprovals?: () => Promise<ApprovalPreview>;
  onConfirm: (reason: string) => Promise<void> | void;
}

export interface AccountEditMode {
  type: 'edit';
  account: PersonAccountItem;
  accountItems: PersonAccountRecipientItem[];
  platformId: string;
  connectorRows: AccountConnectorRow[];
  deletionPending: boolean;
  mainAccount?: MainAccountSource;
  mainAccountStale?: boolean;
  onPreviewApprovals?: (submission: AccountEditSubmission) => Promise<ApprovalPreview>;
  onConfirm: (submission: AccountEditSubmission) => Promise<void> | void;
}

export type PersonAccountEditorModalProps = AccountEditorCommonProps & {
  mode: AccountCreateMode | AccountEditMode;
};

export interface RemovedAccountConnector {
  recipient: PersonAccountRecipientItem;
  connectorName: string;
  reason: string;
}

export interface AddedAccountConnector {
  connectorId: EntityId;
  connectorName: string;
  reason: string;
}
