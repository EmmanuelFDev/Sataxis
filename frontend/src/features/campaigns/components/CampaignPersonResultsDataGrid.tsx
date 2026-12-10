import { useCallback, useMemo, useState } from 'react';
import { DataTable } from '@/shared/ui/DataTable';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { FilterBar } from '@/shared/ui/FilterBar/FilterBar';
import PillGroup from '@/shared/ui/FilterBar/PillGroup';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import { Pagination } from '@/shared/ui/Pagination/Pagination';
import { resolveDisplayTimeZone } from '@/services/displayTimeZone';
import type { CertificationPersonResult, CertificationPersonResultStatus } from '../domain/campaignTypes';
import { useCertificationPersonResults } from '../hooks/useCertificationPersonResults';
import { getCertificationPersonResultColumns } from './certificationPersonResultColumns';
import { CertificationPersonAccessDrawer, type CertificationPersonAccessDrawerTab } from './CertificationPersonAccessDrawer';
import { CertificationTableMessage, CertificationTableNoRowsOverlay } from './CertificationTableMessage';

export interface CampaignPersonResultsDataGridProps {
  runId: string;
  ianaTimeZone?: string;
  tabPanel?: boolean;
  onPersonOpen?: (person: CertificationPersonResult, initialTab: CertificationPersonAccessDrawerTab) => void;
}

export function CampaignPersonResultsDataGrid({
  runId,
  ianaTimeZone = resolveDisplayTimeZone(),
  tabPanel = false,
  onPersonOpen,
}: CampaignPersonResultsDataGridProps) {
  const controller = useCertificationPersonResults(runId);
  const [drawerInitialTab, setDrawerInitialTab] = useState<CertificationPersonAccessDrawerTab>('resumen');
  const openPerson = useCallback((person: CertificationPersonResult, initialTab: CertificationPersonAccessDrawerTab) => {
    if (onPersonOpen) {
      onPersonOpen(person, initialTab);
      return;
    }
    setDrawerInitialTab(initialTab);
    void controller.loadDetail(person);
  }, [controller.loadDetail, onPersonOpen]);
  const openDefault = useCallback((person: CertificationPersonResult) => openPerson(person, 'resumen'), [openPerson]);
  const columns = useMemo(
    () => getCertificationPersonResultColumns({
      sort: controller.sort,
      onSort: controller.changeSort,
      onOpen: openDefault,
      ianaTimeZone,
    }),
    [controller.changeSort, controller.sort, ianaTimeZone, openDefault],
  );
  const counts = controller.counts;
  const statusValue = controller.status || 'all';

  const filterOptions = useMemo(() => [
    { label: <>Todos <span className="ml-1 opacity-60">{counts?.total ?? controller.total}</span></>, value: 'all' },
    { label: <>Sin desvíos <span className="ml-1 opacity-60">{counts?.certifiedWithoutFindings ?? 0}</span></>, value: 'CertifiedWithoutFindings' },
    { label: <>Con desvíos <span className="ml-1 opacity-60">{counts?.withFindings ?? 0}</span></>, value: 'WithFindings' },
    { label: <>Cobertura incompleta <span className="ml-1 opacity-60">{counts?.coverageIncomplete ?? 0}</span></>, value: 'CoverageIncomplete' },
    { label: <>Sin accesos aplicables <span className="ml-1 opacity-60">{counts?.noApplicableAccess ?? 0}</span></>, value: 'NoApplicableAccess' },
  ], [controller.total, counts]);

  return (
    <section
      className={`flex min-h-0 w-full flex-1 flex-col overflow-hidden ${tabPanel ? 'gap-0' : 'gap-3'}`}
      aria-label="Resultados nominales por Identidad"
      data-certification-tour="nominal-results"
    >

      <FilterBar variant={tabPanel ? 'tab-header' : 'default'} className="!flex-row !items-center justify-between gap-2">
        <PillGroup
          maxVisible={3}
          wrap={false}
          groups={{
            id: 'certification-person-status',
            options: filterOptions,
            value: statusValue,
            onChange: value => controller.setStatus(
              value === 'all' ? '' : value as CertificationPersonResultStatus,
            ),
          }}
        />
        <div className="flex items-center gap-1.5">
          <SearchInput
            value={controller.search}
            onSearchChange={controller.setSearch}
            placeholder="Buscar por nombre, legajo, posición, unidad o rol..."
          />
          <RefreshButton onRefresh={controller.refresh} loading={controller.loading} />
        </div>
      </FilterBar>

      {controller.error && (
        <CertificationTableMessage role="alert" className="flex flex-col gap-1">
          <strong>No se pudieron cargar los resultados nominales</strong>
          <span>{controller.error}</span>
        </CertificationTableMessage>
      )}

      <DataTable
        rows={controller.rows}
        columns={columns}
        emphasizedHeader={tabPanel}
        getRowId={row => row.person.personPublicId}
        onRowClick={openDefault}
        rowHeight={64}
        loading={controller.loading}
        search={controller.search}
        slots={{ noRowsOverlay: CertificationTableNoRowsOverlay }}
        className="min-h-0 flex-1"
      />

      <div className={tabPanel ? 'px-4 pb-3 pt-2' : undefined}>
        <Pagination
          page={controller.page}
          pageSize={controller.pageSize}
          total={controller.total}
          loading={controller.loading}
          itemLabel="identidades"
          pageSizeOptions={[10, 25, 50, 100]}
          onPageChange={controller.changePage}
        />
      </div>

      {!onPersonOpen && <CertificationPersonAccessDrawer
        key={`${controller.selectedPerson?.person.personPublicId ?? 'closed'}:${drawerInitialTab}`}
        ianaTimeZone={ianaTimeZone}
        person={controller.selectedPerson}
        detail={controller.detail}
        loading={controller.detailLoading}
        error={controller.detailError}
        onRetry={controller.retryDetail}
        onClose={controller.closeDetail}
        onBeforeCloseChange={controller.registerDetailBeforeClose}
        initialTab={drawerInitialTab}
      />}
    </section>
  );
}
