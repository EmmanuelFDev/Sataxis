import { useContext, useEffect, useState } from 'react';
import { UnsavedChangesNavigationContext } from '@/shared/hooks/UnsavedChangesNavigationContext';
import { FilterBar } from '@/shared/ui/FilterBar/FilterBar';
import PillGroup from '@/shared/ui/FilterBar/PillGroup';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import type { CertificationReviewAccess } from '../domain/certificationAccessReview.types';
import { CertificationAccessesTable } from './CertificationAccessesTable';
import { CertificationAnnotations } from './CertificationAnnotations';
import { CertificationTableMessage } from './CertificationTableMessage';
import type { EntityId } from '@/shared/entityId';
import { Button } from '@/components/ui/button';
import type { CertificationPersonAccessFilter } from '../domain/certificationPersonRead.types';
import { useCertificationPersonAccessPage } from '../hooks/useCertificationPersonAccessPage';

export interface CertificationAccessReviewPanelProps {
  scopeKey: string;
  runId: EntityId;
  personId: EntityId;
  nodeKey?: string;
  maxEvidenceAttachmentBytes: number;
  ianaTimeZone: string;
  onOpenIncident?: (incidentId: string) => void;
  emptyTitle: string;
  emptyDescription: string;
}

export function CertificationAccessReviewPanel({
  scopeKey,
  runId,
  personId,
  nodeKey,
  maxEvidenceAttachmentBytes,
  ianaTimeZone,
  onOpenIncident,
  emptyTitle,
  emptyDescription,
}: CertificationAccessReviewPanelProps) {
  const [selectedAccess, setSelectedAccess] = useState<CertificationReviewAccess | null>(null);
  const table = useCertificationPersonAccessPage({ runId, personId, nodeKey });
  const navigation = useContext(UnsavedChangesNavigationContext);
  async function closeAnnotation() {
    if (navigation?.confirmDeparture && !await navigation.confirmDeparture()) return;
    setSelectedAccess(null);
  }

  useEffect(() => {
    setSelectedAccess(null);
  }, [scopeKey]);

  if (selectedAccess?.certificationItemId) {
    return (
      <div className="flex-1 min-h-0 w-full overflow-y-auto overscroll-contain p-3 sataxis-custom-scrollbar animate-in fade-in slide-in-from-right-2 duration-200">
        <CertificationAnnotations
          runId={runId}
          itemId={String(selectedAccess.certificationItemId)}
          access={selectedAccess}
          maxEvidenceAttachmentBytes={maxEvidenceAttachmentBytes}
          ianaTimeZone={ianaTimeZone}
          onClose={() => { void closeAnnotation(); }}
        />
      </div>
    );
  }

  if (table.query.isSuccess && table.unfilteredTotal === 0) {
    return (
      <CertificationTableMessage className="m-4 w-auto">
        <strong className="block text-primary-color">{emptyTitle}</strong>
        <span className="mt-1 block">{emptyDescription}</span>
      </CertificationTableMessage>
    );
  }

  return (
    <div className="flex min-h-0 flex-1 flex-col overflow-hidden">
      <FilterBar variant="tab-header" className="!flex-row !items-center justify-between gap-2">
        <PillGroup
          maxVisible={3}
          wrap={false}
          groups={{
            id: `certification-access-filter-${scopeKey}`,
            value: table.resultFilter,
            onChange: value => table.changeFilter(value as CertificationPersonAccessFilter),
            options: [
              { label: 'Todos', value: 'all' },
              { label: 'Conformes', value: 'compliant' },
              { label: 'Con desvío', value: 'deviation' },
              { label: 'No evaluables', value: 'not-evaluable' },
            ],
          }}
        />
        <SearchInput
          value={table.search}
          onSearchChange={table.changeSearch}
          placeholder="Buscar acceso, Cuenta, Aplicación o Conector..."
        />
      </FilterBar>
      {table.query.isError && <div role="alert" className="px-4 text-sm text-secondary-color">
        <p>{table.query.error.message}</p><Button variant="outline" onClick={() => { void table.query.refetch(); }}>Reintentar</Button>
      </div>}
      <CertificationAccessesTable
        key={scopeKey}
        accesses={table.rows}
        selectedAccess={selectedAccess}
        onSelectAccess={setSelectedAccess}
        onOpenIncident={onOpenIncident}
        page={table.page}
        pageSize={table.pageSize}
        total={table.total}
        sort={table.sort}
        onSort={table.changeSort}
        onPageChange={table.changePage}
        loading={table.query.isFetching}
      />
    </div>
  );
}
