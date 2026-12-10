import { useEffect, useRef, useState } from 'react';
import type { LogicalAccountRequirementPreview } from '@/shared/governed-operations/approvalPreview';
import type { LogicalAccountRequirementDecision } from '@/shared/governed-operations/logicalAccountRequirement';
import { logicalAccountResolutionSummary } from '@/shared/governed-operations/logicalAccountRequirement';

export type ReviewFormalLogicalAccounts = (
  rows: LogicalAccountRequirementPreview[], forceReview?: boolean,
) => Promise<LogicalAccountRequirementDecision[] | null>;

export function useFormalLogicalAccountReview() {
  const [rows, setRows] = useState<LogicalAccountRequirementPreview[] | null>(null);
  const pending = useRef<((value: LogicalAccountRequirementDecision[] | null) => void) | null>(null);
  const confirmed = useRef<LogicalAccountRequirementDecision[]>([]);
  const reviewed = useRef<LogicalAccountRequirementPreview[]>([]);
  const [hasReviewedAccounts, setHasReviewedAccounts] = useState(false);
  const [hasChanges, setHasChanges] = useState(false);

  useEffect(() => () => pending.current?.(null), []);

  const remember = (choices: LogicalAccountRequirementDecision[]) => {
    confirmed.current = choices;
    setHasChanges(choices.some(choice => {
      const row = reviewed.current.find(row => row.previewVersion === choice.previewVersion);
      return choice.mode !== 'Reuse' || !row?.automaticExistingLink || row.candidates?.[0]?.accountId !== choice.existingAccountId;
    }));
  };

  const review: ReviewFormalLogicalAccounts = (requirements, forceReview = false) => {
    if (pending.current) return Promise.resolve(null);
    reviewed.current = requirements;
    setHasReviewedAccounts(requirements.length > 0);
    const actionable = requirements.filter(row => row.status !== 'UnavailableDestination');
    if (!actionable.length) { remember([]); return Promise.resolve([]); }
    const hasChangedChoice = actionable.some(row => confirmed.current.some(choice => choice.applicationId === row.applicationId
      && choice.connectorId === row.connectorId && choice.isReturn === row.isReturn && choice.previewVersion !== row.previewVersion));
    if (!forceReview && !hasChangedChoice && actionable.every(row => row.automaticExistingLink && row.candidates?.length === 1)) {
      const choices: LogicalAccountRequirementDecision[] = actionable.map(row => confirmed.current.find(choice => choice.previewVersion === row.previewVersion)
        ?? { applicationId: row.applicationId, connectorId: row.connectorId, isReturn: row.isReturn,
          previewVersion: row.previewVersion, mode: 'Reuse', existingAccountId: row.candidates![0].accountId });
      remember(choices);
      return Promise.resolve(choices);
    }
    return new Promise(resolve => {
      pending.current = resolve;
      setRows(requirements);
    });
  };

  const complete = (value: LogicalAccountRequirementDecision[] | null) => {
    if (value) remember(value);
    const resolve = pending.current;
    pending.current = null;
    setRows(null);
    resolve?.(value);
  };

  return { rows, previous: confirmed.current, review, complete,
    describe: (decisions: LogicalAccountRequirementDecision[]) => logicalAccountResolutionSummary(reviewed.current, decisions),
    reconsider: () => review(reviewed.current, true),
    hasReviewedAccounts, hasChanges,
    clear: () => { confirmed.current = []; reviewed.current = []; setHasChanges(false); setHasReviewedAccounts(false); } };
}
