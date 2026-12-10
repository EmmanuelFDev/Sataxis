import { useEffect } from 'react';
import { FeedbackMessages } from '@/shared/components/FeedbackMessages';
import { AccountsTable } from '@/features/accounts/components/AccountsTable';
import { AccountDetailDrawer } from '@/features/accounts/components/AccountDetailDrawer';
import { useAccountsTableQuery } from '@/features/accounts/hooks/useAccountsTableQuery';
import { useAccountGovernedDetail } from '@/features/accounts/hooks/useAccountGovernedState';
import type { OrgTreeNode } from '../../domain/orgTreeTypes';
import { useOrgTreeEntitySelection } from '../../hooks/useOrgTreeEntitySelection';

interface OrgTreeAccountsTableProps {
  node: OrgTreeNode;
  includeDescendants?: boolean;
  onTotalChange: (count: { nodeKey: string; total: number }) => void;
}

export function OrgTreeAccountsTable({ node, includeDescendants = true, onTotalChange }: OrgTreeAccountsTableProps) {
  const tableQuery = useAccountsTableQuery({ type: node.sourceType, id: node.id, includeDescendants });
  const selection = useOrgTreeEntitySelection(node.key, 'account');
  const accountId = selection.id === null ? null : String(selection.id);
  const detailQuery = useAccountGovernedDetail(accountId);
  useEffect(() => {
    if (!tableQuery.loading && !tableQuery.error)
      onTotalChange({ nodeKey: includeDescendants ? node.key : `${node.key}:direct`, total: tableQuery.total });
  }, [node.key, includeDescendants, onTotalChange, tableQuery.error, tableQuery.loading, tableQuery.total]);
  useEffect(() => {
    if (detailQuery.data?.account.isDeleted) selection.clearSelection(true);
  }, [detailQuery.data?.account.isDeleted, selection.clearSelection]);
  return <>
    <FeedbackMessages messages={[{ key: 'error', variant: 'error', value: tableQuery.error }]} />
    <AccountsTable controller={tableQuery} onView={account => selection.selectEntity(account.id)} />
    <AccountDetailDrawer accountId={accountId} onClose={() => selection.clearSelection()} />
  </>;
}
