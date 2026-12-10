import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { api } from '@/services/api';
import { DOMAIN_QUERIES, SELECTOR_REFRESH_OPTIONS } from '@/shared/constants/queryKeys';
import { ListSelector } from '@/shared/ui/ItemListSelector/ListSelector';
import type { ApproverSearchItem, ApproverSearchPage } from './approvalTypes';

export function NotificationRecipientsSelector({ value, disabled, scheduledJobId, onChange }: {
  value: string[]; disabled?: boolean; scheduledJobId?: string; onChange: (ids: string[]) => void;
}) {
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);
  const query = useQuery({
    ...DOMAIN_QUERIES.approvers.list, queryKey: [...DOMAIN_QUERIES.approvers.keys.list, 'reportRecipients', search, page],
    enabled: !disabled,
    queryFn: ({ signal }) => api.raw<ApproverSearchPage>(`/api/mynotifications/approvers?${new URLSearchParams({ search, purpose: 'scheduled-report', type: 'User', page: String(page), pageSize: '20' })}`, { signal: signal }),
  });
  const selected = useQuery({
    ...SELECTOR_REFRESH_OPTIONS,
    ...DOMAIN_QUERIES.approvers.item, queryKey: DOMAIN_QUERIES.approvers.keys.item(`selection:${scheduledJobId ?? ''}:${[...value].sort().join(',')}`), enabled: value.length > 0,
    queryFn: ({ signal }) => api.post<ApproverSearchItem[]>('/api/mynotifications/approverselection', { ids: value, scheduledJobId }, { signal: signal, query: true }),
  });
  const map = (item: ApproverSearchItem) => ({ id: item.id, name: item.name, secondaryText: item.description, badge: item.isActive ? 'Usuario' : 'Inactivo' });
  return <ListSelector label="Destinatarios del resultado" items={(query.data?.items ?? []).map(map)} selectedItems={(selected.data ?? []).map(map)}
    selectedIds={value} onSelectionChange={onChange} disabled={disabled} remoteSearch search={search}
    onSearchChange={text => { setSearch(text); setPage(1); }}
    pagination={{ page, pageSize: 20, totalResults: query.data?.total ?? 0, onPageChange: setPage }}
    isLoading={query.isLoading} error={query.isError || selected.isError ? 'No se pudieron cargar los destinatarios.' : undefined} />;
}
