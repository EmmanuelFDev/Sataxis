import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { cn } from '@/lib/utils';
import { AlertCircle, AlertTriangle, Clock, KeyRound, Layers, Link2, Server, UserRound } from 'lucide-react';
import { Drawer, DrawerContent } from '@/components/ui/drawer';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { AdaptiveGrid } from '@/shared/ui/AdaptiveGrid';
import { DataTable, type DataTableColDef, type DataTableRowGrouping } from '@/shared/ui/DataTable';
import { nextColumnSort, SortableColumnButton, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { DetailHeader } from '@/shared/ui/DetailHeader';
import { FilterBar } from '@/shared/ui/FilterBar/FilterBar';
import { PillGroup } from '@/shared/ui/FilterBar/PillGroup';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import { normalizeSearchText } from '@/shared/utils/textSearch';
import { LabelAccordion, LinearPropertyRow } from '@/shared/ui/LabelAccordion/LabelAccordion';
import { Pagination } from '@/shared/ui/Pagination/Pagination';
import { Pill } from '@/shared/ui/Pill/Pill';
import { SplitDetailHeader } from '@/shared/ui/SplitLayout/SplitDetailHeader';
import { Tab } from '@/shared/ui/Tabs/Tabs';
import { DrawerTabs } from '@/shared/ui/Tabs/DrawerTabs';
import { TableFilters, type TableFilterDefinition } from '@/shared/ui/TableFilters';
import type { CertificationEvidenceSourceDto } from '@/features/certification-process/domain/certificationExecution.types';
import type { UnclassifiedExternalAccessRow } from '../domain/campaignTypes';
import { useUnclassifiedExternalAccesses } from '../hooks/useUnclassifiedExternalAccesses';
import { useRememberedViewState } from '@/shared/hooks/useRememberedViewState';
import { CertificationTableMessage, CertificationTableNoRowsOverlay } from './CertificationTableMessage';
import { useTechnicalAccessScopeSelectCatalog } from '@/features/catalog/hooks/useTechnicalAccessScopeSelectCatalog';

type ExternalAccessDetailTab = 'summary' | 'traceability';

const CANONICAL_CLASSIFICATIONS = [
  'Sin correspondencia',
  'Correspondencia ambigua',
  'Clasificación pendiente',
] as const;
type ExternalAccessClassification = typeof CANONICAL_CLASSIFICATIONS[number];
type ExternalAccessClassificationFilter = 'all' | ExternalAccessClassification;
const externalAccessCollator = new Intl.Collator('es', { numeric: true, sensitivity: 'base' });

function externalAccessSortValue(row: UnclassifiedExternalAccessRow, field: string): string {
  switch (field) {
    case 'accountName':
      return row.accountName || row.externalReference || '';
    case 'technicalPlatformName':
      return row.technicalPlatformName || row.connectorName || '';
    case 'accessCode':
      return row.accessCode || '';
    case 'classification':
      return row.classification || '';
    case 'personName':
    default:
      return row.personName || '';
  }
}

function compareExternalAccessRows(left: UnclassifiedExternalAccessRow, right: UnclassifiedExternalAccessRow, sort: ColumnSort): number {
  const result = externalAccessCollator.compare(
    externalAccessSortValue(left, sort.field),
    externalAccessSortValue(right, sort.field),
  );
  return sort.direction === 'asc' ? result : -result;
}

function externalAccessClassificationGlow(classification?: string): 'amber' | 'rose' | 'slate' {
  switch (classification) {
    case 'Sin correspondencia':
      return 'amber';
    case 'Correspondencia ambigua':
      return 'rose';
    case 'Clasificación pendiente':
    default:
      return 'slate';
  }
}

function externalAccessGroupVisual(classification: string) {
  if (classification === 'Sin correspondencia') return {
    icon: <AlertTriangle className="size-3.5 text-amber-500" />,
  };
  if (classification === 'Correspondencia ambigua') return {
    icon: <AlertCircle className="size-3.5 text-rose-500" />,
  };
  return {
    icon: <Clock className="size-3.5 text-secondary-color" />,
  };
}

export function UnclassifiedExternalAccessesPanel({ runId, tabPanel = false }: {
  runId: string;
  evidenceSources: CertificationEvidenceSourceDto[];
  tabPanel?: boolean;
}) {
  const viewStateScope = `certification-run:${runId}:external-accesses`;
  const [connectorId, setConnectorId] = useRememberedViewState(`${viewStateScope}:connector`, 'all');
  const [classification, setClassification] = useRememberedViewState<ExternalAccessClassificationFilter>(`${viewStateScope}:classification`, 'all');
  const connectors = useTechnicalAccessScopeSelectCatalog('connectors', connectorId === 'all' ? '' : connectorId);
  const [search, setSearch] = useRememberedViewState(`${viewStateScope}:search`, '');
  const [page, setPage] = useRememberedViewState(`${viewStateScope}:page`, 1);
  const [pageSize, setPageSize] = useRememberedViewState(`${viewStateScope}:page-size`, 25);
  const [selectedId, setSelectedId] = useState('');
  const [sort, setSort] = useRememberedViewState<ColumnSort | null>(
    `${viewStateScope}:sort`,
    { field: 'personName', direction: 'asc' },
  );
  const previousConnectorIdRef = useRef(connectorId);
  const changeSort = useCallback((field: string) => setSort(current => nextColumnSort(current, field)), [setSort]);
  const queryConnectorId = connectorId === 'all' ? '' : connectorId;
  const { data: result, error, isPending, isFetching } = useUnclassifiedExternalAccesses(runId, queryConnectorId, page, pageSize, true);
  const selected = result?.items.find(row => row.id === selectedId) ?? null;

  useEffect(() => {
    if (previousConnectorIdRef.current === connectorId) return;
    previousConnectorIdRef.current = connectorId;
    setPage(1);
    setSelectedId('');
  }, [connectorId, setPage]);

  const columns = useMemo<DataTableColDef<UnclassifiedExternalAccessRow>[]>(() => {
    const ordering = (field: string, label: string): Partial<DataTableColDef<UnclassifiedExternalAccessRow>> => ({
      sortable: false,
      renderHeader: () => <SortableColumnButton label={label} field={field} sort={sort} onSort={changeSort} />,
    });
    return [
    {
      field: 'personName',
      headerName: 'Identidad',
      ...ordering('personName', 'Identidad'),
      flex: 0.9,
      minWidth: 140,
      renderCell: ({ row }) => <CellTextStack primary={row.personName || 'Sin identidad asociada'} />,
    },
    {
      field: 'accountName',
      headerName: 'Cuenta externa',
      ...ordering('accountName', 'Cuenta externa'),
      flex: 1.25,
      minWidth: 170,
      renderCell: ({ row }) => <CellTextStack primary={row.accountName || 'Cuenta no informada'} secondary={row.externalReference} />,
    },
    {
      field: 'technicalPlatformName',
      headerName: 'Origen',
      ...ordering('technicalPlatformName', 'Origen'),
      flex: 1,
      minWidth: 150,
      renderCell: ({ row }) => <CellTextStack primary={row.technicalPlatformName || 'Plataforma no informada'} secondary={row.connectorName} />,
    },
    {
      field: 'accessCode',
      headerName: 'Código de acceso',
      ...ordering('accessCode', 'Código de acceso'),
      flex: 1,
      minWidth: 150,
      renderCell: ({ row }) => <div className='text-primary-color text-sm font-normal'>{row.accessCode || 'Código no informado'}</div>,
    },
    {
      field: 'classification',
      headerName: 'Estado',
      ...ordering('classification', 'Estado'),
      flex: 0.8,
      minWidth: 150,
      renderCell: ({ row }) => (
        <Pill
          size="sm"
          variant="slate"
          showIcon
          glowColor={externalAccessClassificationGlow(row.classification)}
        >
          {row.classification || 'Sin clasificación'}
        </Pill>
      ),
    },
  ];
  }, [changeSort, sort]);
  const rows = result?.items ?? [];
  const classificationOptions = useMemo(() => [
    { value: 'all', label: 'Todos' },
    ...CANONICAL_CLASSIFICATIONS.map(value => ({ value, label: value })),
  ], []);
  const tableFilters = useMemo<TableFilterDefinition[]>(() => [{
    kind: 'single-select',
    id: 'external-access-connector',
    label: 'Conector',
    icon: <Server />,
    value: connectorId,
    emptyValue: 'all',
    options: [
      { value: 'all', label: 'Todos los conectores' },
      ...connectors.options.map(connector => ({ value: connector.value, label: connector.label })),
    ],
    buscador: true,
    searchValue: connectors.search,
    onSearchChange: connectors.setSearch,
    searchPlaceholder: 'Buscar conector...',
    isLoading: connectors.isLoading || connectors.isDebouncing,
    hasNextPage: connectors.hasNextPage,
    isFetchingNextPage: connectors.isFetchingNextPage,
    fetchNextPage: connectors.fetchNextPage,
    onValueChange: setConnectorId,
  }], [connectorId, connectors, setConnectorId]);
  const visibleRows = useMemo(() => {
    const normalizedSearch = normalizeSearchText(search);
    const filteredRows = rows.filter(row => {
      if (classification !== 'all' && row.classification !== classification) return false;
      if (!normalizedSearch) return true;
      return [row.personName, row.accountName, row.technicalPlatformName, row.connectorName, row.accessCode, row.externalReference, row.classification]
        .some(value => normalizeSearchText(value).includes(normalizedSearch));
    });
    return sort ? filteredRows.sort((left, right) => compareExternalAccessRows(left, right, sort)) : filteredRows;
  }, [rows, classification, search, sort]);
  const rowGrouping = useMemo<DataTableRowGrouping<UnclassifiedExternalAccessRow>>(() => {
    const classifications = Array.from(new Set(visibleRows.map(row => row.classification || 'Sin clasificación')))
      .sort((left, right) => {
        const leftOrder = CANONICAL_CLASSIFICATIONS.indexOf(left as typeof CANONICAL_CLASSIFICATIONS[number]);
        const rightOrder = CANONICAL_CLASSIFICATIONS.indexOf(right as typeof CANONICAL_CLASSIFICATIONS[number]);
        if (leftOrder !== rightOrder) return (leftOrder < 0 ? Number.MAX_SAFE_INTEGER : leftOrder) - (rightOrder < 0 ? Number.MAX_SAFE_INTEGER : rightOrder);
        return left.localeCompare(right, 'es');
      });
    return {
      getRowType: row => row.classification || 'Sin clasificación',
      groups: classifications.map(value => ({
        type: value,
        title: value,
        ...externalAccessGroupVisual(value),
      })),
      collapsible: true,
      groupHeadersWithColumns: false,
    };
  }, [visibleRows]);

  return (
    <section className={cn('flex h-full min-h-0 min-w-0 flex-1 flex-col', tabPanel ? 'gap-0' : 'gap-3')} aria-label="Accesos externos no catalogados">
      <FilterBar variant={tabPanel ? 'tab-header' : 'default'} className="!flex-row !items-center justify-between gap-2">
        <div className="flex min-w-0 items-center gap-2 overflow-x-auto overflow-y-hidden pb-0.5">
          <PillGroup
            maxVisible={3}
            wrap={false}
            groups={{
              id: 'external-access-classification',
              value: classification,
              onChange: value => {
                if (value === 'all' || CANONICAL_CLASSIFICATIONS.includes(value as ExternalAccessClassification)) {
                  setClassification(value as ExternalAccessClassificationFilter);
                }
              },
              options: classificationOptions,
            }}
          />
          <TableFilters filters={tableFilters} />
        </div>
        <SearchInput value={search} onSearchChange={setSearch} placeholder="Buscar en esta página..." />
      </FilterBar>

      {error && <CertificationTableMessage role="alert">{error instanceof Error ? error.message : 'No se pudieron consultar los accesos externos.'}</CertificationTableMessage>}
      {!error && !isPending && result?.totalCount === 0 && <CertificationTableMessage>No se detectaron accesos externos no catalogados para el alcance seleccionado.</CertificationTableMessage>}
      {!error && (isPending || (result?.totalCount ?? 0) > 0) && <>
        <div className="min-h-[280px] min-w-0 w-full flex-1">
          <DataTable
            size="full"
            emphasizedHeader={tabPanel}
            rows={visibleRows}
            columns={columns}
            getRowId={row => row.id}
            loading={isPending}
            slots={{ noRowsOverlay: CertificationTableNoRowsOverlay }}
            rowHeight={64}
            rowDividers
            rowGrouping={rowGrouping}
            showColumnHeaders
            virtualization="off"
            disableHorizontalScroll
            onRowClick={row => setSelectedId(row.id)}
            className="min-h-0 flex-1 !border-0 !rounded-none !bg-transparent"
          />
        </div>
        {(result?.totalCount ?? 0) > 0 ? (
          <div className={cn(tabPanel && 'px-4 pb-3 pt-2')}>
            <Pagination
              page={result?.page ?? page}
              pageSize={result?.pageSize ?? pageSize}
              total={result?.totalCount ?? 0}
              loading={isFetching}
              itemLabel="accesos externos"
              onPageChange={(nextPage, nextPageSize) => { setPage(nextPage); setPageSize(nextPageSize); setSelectedId(''); }}
            />
          </div>
        ) : null}
      </>}

      <UnclassifiedExternalAccessDrawer row={selected} onClose={() => setSelectedId('')} />
    </section>
  );
}

function UnclassifiedExternalAccessDrawer({ row, onClose }: { row: UnclassifiedExternalAccessRow | null; onClose: () => void }) {
  const [activeTab, setActiveTab] = useState<ExternalAccessDetailTab>('summary');
  const [maximized, setMaximized] = useState(false);

  useEffect(() => {
    setActiveTab('summary');
    setMaximized(false);
  }, [row?.id]);

  if (!row) return null;

  return (
    <Drawer open onOpenChange={open => { if (!open) onClose(); }} swipeDirection="right">
      <DrawerContent
        style={{ width: maximized ? 'calc(100vw - 1rem)' : '54rem', maxWidth: maximized ? 'calc(100vw - 1rem)' : '94vw' }}
        className="m-2 flex flex-col overflow-hidden rounded-2xl border border-soft bg-[#fffefe] p-0 shadow-2xl outline-none dark:bg-background"
      >
        <SplitDetailHeader title="Detalle del acceso externo" isDrawer isMaximized={maximized} layoutMode={maximized ? 'split' : 'drawer'} onToggleExpand={() => setMaximized(value => !value)} onClose={onClose} borderBottom />
        <div className="flex min-h-0 flex-1 flex-col bg-background">
          <DetailHeader>
            <DetailHeader.Top>
              <DetailHeader.Identity>
                <DetailHeader.Avatar gradient="from-amber-500 via-orange-500 to-rose-500" />
                <DetailHeader.Headings>
                  <DetailHeader.Title>{row.accountName || 'Cuenta externa'}</DetailHeader.Title>
                  <DetailHeader.Subtitle><span>{row.personName || 'Sin identidad asociada'} · {row.connectorName || 'Conector no informado'}</span></DetailHeader.Subtitle>
                </DetailHeader.Headings>
              </DetailHeader.Identity>
            </DetailHeader.Top>
          </DetailHeader>
          <DrawerTabs<ExternalAccessDetailTab>
            value={activeTab}
            onValueChange={setActiveTab}
            ariaLabel="Detalle del acceso externo"
            className="min-h-0 flex-1"
            contentClassName="min-h-0 flex-1 overflow-y-auto sataxis-custom-scrollbar"
          >
            <Tab name="summary" label="Resumen" icon={KeyRound}>
              <div className="mx-auto w-full max-w-[880px]">
                <AdaptiveGrid cols={{ base: 1, md: 2 }} breakpoints={{ md: 660 }} gap="gap-x-10 gap-y-6" className="items-start">
                  <LabelAccordion title="Identidad y Cuenta" defaultOpen className="border-b border-soft pb-5 md:border-b-0 md:pb-0">
                    <LinearPropertyRow label="Identidad" icon={<UserRound className="size-3.5" />}><span>{row.personName || 'Sin identidad asociada'}</span></LinearPropertyRow>
                    <LinearPropertyRow label="Cuenta" icon={<UserRound className="size-3.5" />}><span>{row.accountName || 'Cuenta no informada'}</span></LinearPropertyRow>
                  </LabelAccordion>
                  <LabelAccordion title="Origen y acceso" defaultOpen>
                    <LinearPropertyRow label="Estado" icon={<Layers className="size-3.5" />}>
                      <Pill size="xs" variant="slate" showIcon glowColor={externalAccessClassificationGlow(row.classification)}>
                        {row.classification || 'Sin clasificación'}
                      </Pill>
                    </LinearPropertyRow>
                    <LinearPropertyRow label="Plataforma" icon={<Layers className="size-3.5" />}><span>{row.technicalPlatformName || 'No informada'}</span></LinearPropertyRow>
                    <LinearPropertyRow label="Conector" icon={<Server className="size-3.5" />}><span>{row.connectorName || 'No informado'}</span></LinearPropertyRow>
                    <LinearPropertyRow label="Código externo" icon={<KeyRound className="size-3.5" />}><span>{row.accessCode || 'No informado'}</span></LinearPropertyRow>
                  </LabelAccordion>
                </AdaptiveGrid>
              </div>
            </Tab>
            <Tab name="traceability" label="Trazabilidad" icon={Link2}>
              <div className="mx-auto w-full max-w-[880px]">
                <LabelAccordion title="Identificadores conservados" defaultOpen>
                  <p className="m-0 mb-3 text-xs text-secondary-color">Valores exactos de la evidencia para rastrear este registro sin alterar su significado.</p>
                  <LinearPropertyRow label="Identificador exacto" icon={<Link2 className="size-3.5" />}><span className="break-all">{row.externalReference || 'No informado'}</span></LinearPropertyRow>
                  <LinearPropertyRow label="Registro" icon={<KeyRound className="size-3.5" />}><span className="break-all">{row.id}</span></LinearPropertyRow>
                  <LinearPropertyRow label="Identidad pública" icon={<UserRound className="size-3.5" />}><span className="break-all">{row.personPublicId == null ? 'Sin identidad asociada' : String(row.personPublicId)}</span></LinearPropertyRow>
                </LabelAccordion>
              </div>
            </Tab>
          </DrawerTabs>
        </div>
      </DrawerContent>
    </Drawer>
  );
}
