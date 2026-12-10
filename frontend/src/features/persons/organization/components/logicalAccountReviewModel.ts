import type { OperationReasonMode } from '@/features/access-approval-policy/domain/accessApprovalPolicyTypes';
import type { LogicalAccountRequirementPreview } from '@/shared/governed-operations/approvalPreview';
import type {
  LogicalAccountRequirementDecision,
  ManualLogicalAccountDraft,
} from '@/shared/governed-operations/logicalAccountRequirement';

export type LogicalAccountChoiceMode = LogicalAccountRequirementDecision['mode'] | '';

export function logicalAccountChoiceModes(
  row: LogicalAccountRequirementPreview,
  allowDeferred: boolean,
): Exclude<LogicalAccountChoiceMode, ''>[] {
  const modes: Exclude<LogicalAccountChoiceMode, ''>[] = [];
  if (row.candidates?.length) modes.push('Reuse');
  if (row.proposedName && !row.reusableAccountId) modes.push('Automatic');
  if (row.status !== 'UnavailableRecipient') modes.push('Manual');
  if (allowDeferred) modes.push('Deferred');
  return modes;
}

export interface ManualAccountInlineDraft {
  username: string;
  domain: string;
  notes: string;
  isPrivileged: boolean;
  isMainAccount: boolean;
  reason: string;
}

export interface LogicalAccountEntryState {
  mode: LogicalAccountChoiceMode;
  existingAccountId: string;
  assignedUserId: string;
  assignedUserLabel?: string;
  manual: ManualAccountInlineDraft;
}

export interface LogicalAccountConnectorGroup {
  id: string;
  connectorId: string;
  connectorName: string;
  technicalConnectionId: string | null;
  technicalConnectionName: string | null;
  isReturn: boolean;
  rows: LogicalAccountRequirementPreview[];
  representative: LogicalAccountRequirementPreview;
}

export interface LogicalAccountReviewState {
  groupChoices: Record<string, LogicalAccountEntryState>;
  rowChoices: Record<string, LogicalAccountEntryState>;
  splitByApp: Record<string, boolean>;
}

const MISSING_MAIN_ACCOUNT_ISSUE = 'La Identidad no tiene una Cuenta principal definida.';

export function rowKey(row: LogicalAccountRequirementPreview): string {
  return `${row.applicationId}::${row.connectorId}::${row.isReturn ? 'return' : 'start'}`;
}

export function groupLogicalAccountRows(rows: LogicalAccountRequirementPreview[]): LogicalAccountConnectorGroup[] {
  const map = new Map<string, LogicalAccountConnectorGroup>();
  for (const row of rows) {
    const isolated = row.status === 'UnavailableDestination' || row.status === 'UnavailableRecipient';
    const id = isolated
      ? `isolated::${rowKey(row)}`
      : `${row.connectorId}::${row.isReturn ? 'return' : 'start'}::${row.technicalConnectionId ?? ''}`;
    const existing = map.get(id);
    if (existing) {
      existing.rows.push(row);
    } else {
      map.set(id, {
        id,
        connectorId: row.connectorId,
        connectorName: row.connectorName,
        technicalConnectionId: row.technicalConnectionId ?? null,
        technicalConnectionName: row.technicalConnectionName ?? null,
        isReturn: row.isReturn,
        rows: [row],
        representative: row,
      });
    }
  }
  return Array.from(map.values());
}

export function shouldShowNameIssue(row: LogicalAccountRequirementPreview): boolean {
  if (!row.nameIssue) return false;
  if (row.status === 'UnavailableDestination' || row.status === 'UnavailableRecipient') return true;
  if (row.nameIssue.trim() === MISSING_MAIN_ACCOUNT_ISSUE && !row.proposedName && !row.candidates?.length) {
    return false;
  }
  return true;
}

export function formatCandidateName(username: string, domain?: string | null): string {
  const cleanUser = username.trim();
  const cleanDomain = domain?.trim();
  return cleanDomain ? `${cleanDomain}\\${cleanUser}` : cleanUser;
}

function createManualDraft(
  row: LogicalAccountRequirementPreview,
  saved?: ManualLogicalAccountDraft,
): ManualAccountInlineDraft {
  return {
    username: saved?.username ?? (!row.reusableAccountId ? row.proposedName ?? '' : ''),
    domain: saved?.domain ?? '',
    notes: saved?.notes ?? '',
    isPrivileged: saved?.isPrivileged ?? false,
    isMainAccount: saved?.isMainAccount ?? false,
    reason: saved?.reason ?? '',
  };
}

function createEntryState(
  row: LogicalAccountRequirementPreview,
  saved?: LogicalAccountRequirementDecision,
  allowDeferred = true,
): LogicalAccountEntryState {
  const availableModes = logicalAccountChoiceModes(row, allowDeferred);
  const configuredMode: LogicalAccountChoiceMode = saved?.mode
    ?? (row.automaticExistingLink && row.candidates?.length === 1 ? 'Reuse' : '');
  const mode = configuredMode || (!allowDeferred && availableModes.length === 1 ? availableModes[0] : '');
  const existingAccountId = saved?.mode === 'Reuse'
    ? saved.existingAccountId
    : row.candidates?.length === 1
      ? row.candidates[0].accountId
      : '';
  const assignedUserId = saved?.mode === 'Deferred'
    ? (saved.assignedUserId ?? row.suggestedAssignee?.id ?? '')
    : (row.suggestedAssignee?.id ?? '');
  return {
    mode,
    existingAccountId,
    assignedUserId,
    assignedUserLabel: assignedUserId === row.suggestedAssignee?.id ? row.suggestedAssignee?.label : undefined,
    manual: createManualDraft(row, saved?.mode === 'Manual' ? saved.manualAccount : undefined),
  };
}

function areEntriesEquivalent(a: LogicalAccountEntryState, b: LogicalAccountEntryState): boolean {
  if (a.mode !== b.mode) return false;
  if (a.mode === 'Reuse') return a.existingAccountId === b.existingAccountId;
  if (a.mode === 'Deferred') return a.assignedUserId === b.assignedUserId;
  if (a.mode === 'Manual') {
    return a.manual.username === b.manual.username
      && a.manual.domain === b.manual.domain
      && a.manual.notes === b.manual.notes
      && a.manual.isPrivileged === b.manual.isPrivileged
      && a.manual.isMainAccount === b.manual.isMainAccount
      && a.manual.reason === b.manual.reason;
  }
  return true;
}

export function createInitialReviewState(
  groups: LogicalAccountConnectorGroup[],
  previous: LogicalAccountRequirementDecision[],
  allowDeferred = true,
): LogicalAccountReviewState {
  const groupChoices: Record<string, LogicalAccountEntryState> = {};
  const rowChoices: Record<string, LogicalAccountEntryState> = {};
  const splitByApp: Record<string, boolean> = {};

  for (const group of groups) {
    const entries = group.rows.map((row) => {
      const saved = previous.find(
        (choice) => choice.applicationId === row.applicationId
          && choice.connectorId === row.connectorId
          && choice.isReturn === row.isReturn,
      );
      const entry = createEntryState(row, saved, allowDeferred);
      rowChoices[rowKey(row)] = entry;
      return entry;
    });

    const allSame = entries.length <= 1 || entries.every((entry) => areEntriesEquivalent(entry, entries[0]));
    splitByApp[group.id] = group.rows.length > 1 && !allSame;
    groupChoices[group.id] = {
      ...entries[0],
      manual: { ...entries[0].manual },
    };
  }

  return { groupChoices, rowChoices, splitByApp };
}

export function isEntryResolved(
  row: LogicalAccountRequirementPreview,
  entry: LogicalAccountEntryState | undefined,
  accountReasonMode: OperationReasonMode | undefined,
  accountPolicyReady: boolean,
): boolean {
  if (row.status === 'UnavailableDestination') return true;
  if (!entry || !entry.mode) return false;
  if (entry.mode === 'Reuse') {
    return Boolean(row.candidates?.some((c) => c.accountId === entry.existingAccountId));
  }
  if (entry.mode === 'Automatic') {
    return Boolean(row.proposedName) && !row.reusableAccountId;
  }
  if (entry.mode === 'Manual') {
    if (row.status === 'UnavailableRecipient') return false;
    const username = entry.manual.username.trim();
    if (!username || username.length > 450) return false;
    if (!accountPolicyReady || !accountReasonMode) return false;
    if (accountReasonMode === 'Required' && !entry.manual.reason.trim()) return false;
    return true;
  }
  if (entry.mode === 'Deferred') return true;
  return false;
}

export function isGroupResolved(
  group: LogicalAccountConnectorGroup,
  state: LogicalAccountReviewState,
  accountReasonMode: OperationReasonMode | undefined,
  accountPolicyReady: boolean,
): boolean {
  if (state.splitByApp[group.id]) {
    return group.rows.every((row) =>
      isEntryResolved(row, state.rowChoices[rowKey(row)], accountReasonMode, accountPolicyReady));
  }
  return isEntryResolved(
    group.representative,
    state.groupChoices[group.id],
    accountReasonMode,
    accountPolicyReady,
  );
}

export function hasAnyManualSelection(
  groups: LogicalAccountConnectorGroup[],
  state: LogicalAccountReviewState,
): boolean {
  return groups.some((group) => {
    if (state.splitByApp[group.id]) {
      return group.rows.some((row) => state.rowChoices[rowKey(row)]?.mode === 'Manual');
    }
    return state.groupChoices[group.id]?.mode === 'Manual';
  });
}

export function buildLogicalAccountDecisions(
  groups: LogicalAccountConnectorGroup[],
  state: LogicalAccountReviewState,
): LogicalAccountRequirementDecision[] {
  const decisions: LogicalAccountRequirementDecision[] = [];

  for (const group of groups) {
    const isSplit = Boolean(state.splitByApp[group.id]);
    for (const row of group.rows) {
      if (row.status === 'UnavailableDestination') continue;
      const entry = isSplit ? state.rowChoices[rowKey(row)] : state.groupChoices[group.id];
      if (!entry || !entry.mode) continue;

      const base = {
        applicationId: row.applicationId,
        connectorId: row.connectorId,
        isReturn: row.isReturn,
        previewVersion: row.previewVersion,
      };

      if (entry.mode === 'Manual') {
        const username = entry.manual.username.trim();
        if (!username) continue;
        decisions.push({
          ...base,
          mode: 'Manual',
          manualAccount: {
            username,
            domain: entry.manual.domain.trim() || null,
            notes: entry.manual.notes.trim() || null,
            isPrivileged: entry.manual.isPrivileged,
            isMainAccount: entry.manual.isMainAccount,
            reason: entry.manual.reason.trim(),
          },
        });
      } else if (entry.mode === 'Reuse') {
        decisions.push({
          ...base,
          mode: 'Reuse',
          existingAccountId: entry.existingAccountId,
        });
      } else if (entry.mode === 'Deferred') {
        const explicitUser = entry.assignedUserId && entry.assignedUserId !== row.suggestedAssignee?.id
          ? entry.assignedUserId
          : undefined;
        decisions.push({
          ...base,
          mode: 'Deferred',
          assignedUserId: explicitUser,
        });
      } else {
        decisions.push({
          ...base,
          mode: 'Automatic',
        });
      }
    }
  }

  return decisions;
}

export function hasReviewStateChanges(
  groups: LogicalAccountConnectorGroup[],
  current: LogicalAccountReviewState,
  initial: LogicalAccountReviewState,
): boolean {
  for (const group of groups) {
    if (Boolean(current.splitByApp[group.id]) !== Boolean(initial.splitByApp[group.id])) {
      return true;
    }
    if (current.splitByApp[group.id]) {
      for (const row of group.rows) {
        const key = rowKey(row);
        if (!areEntriesEquivalent(current.rowChoices[key], initial.rowChoices[key])) {
          return true;
        }
      }
    } else if (!areEntriesEquivalent(current.groupChoices[group.id], initial.groupChoices[group.id])) {
      return true;
    }
  }
  return false;
}

export function statusPillLabel(row: LogicalAccountRequirementPreview, resolved: boolean): {
  label: string;
  glow: 'info' | 'warning' | 'success';
} {
  if (row.status === 'UnavailableDestination' || row.status === 'UnavailableRecipient') {
    return { label: 'Requiere revisión', glow: 'warning' };
  }
  if (resolved) {
    return { label: 'Definida', glow: 'success' };
  }
  switch (row.status) {
    case 'MissingAccount':
      return { label: 'Sin cuenta', glow: 'warning' };
    case 'UnlinkedAccount':
    case 'ReusableAccount':
      return { label: 'Cuenta sin vincular', glow: 'info' };
    case 'AmbiguousAccount':
      return { label: 'Varias candidatas', glow: 'warning' };
    default:
      return { label: 'Pendiente', glow: 'warning' };
  }
}
