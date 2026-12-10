import { useNavigate } from 'react-router-dom';
import { ExternalOperationDiagnosticDetails } from '@/shared/diagnostics/ExternalOperationDiagnosticDetails';
import type { GridColDef } from '@mui/x-data-grid';
import { Button } from '@/components/ui/button';
import { accessDeviationNavigation } from '@/features/access-deviations/domain/accessDeviationsNavigation';
import { accessComparisonGlow, CERTIFICATION_ACCESS_COMPARISON_LABELS } from '@/features/campaigns/domain/certificationPersonResultsPresentation';
import { AdaptiveGrid } from '@/shared/ui/AdaptiveGrid';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { DataGrid } from '@/shared/ui/DataGrid/DataGrid';
import { DetailHeader } from '@/shared/ui/DetailHeader';
import { FilterBar } from '@/shared/ui/FilterBar/FilterBar';
import { PillGroup } from '@/shared/ui/FilterBar/PillGroup';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import { LabelAccordion, LinearPropertyRow } from '@/shared/ui/LabelAccordion/LabelAccordion';
import { Pagination } from '@/shared/ui/Pagination/Pagination';
import { Pill } from '@/shared/ui/Pill/Pill';
import { DetailPanel } from '@/shared/ui/SplitLayout/DetailPanel';
import { Tab } from '@/shared/ui/Tabs/Tabs';
import { DrawerTabs } from '@/shared/ui/Tabs/DrawerTabs';
import { Layers } from 'lucide-react';
import type { EntityId } from '@/shared/entityId';
import { useCertificationIncidentDetailQuery } from '../../../hooks/useCertificationIncidentDetailQuery';
import type { CertificationEvaluationDto, CertificationRunIncidentSummaryDto } from '../../../domain/certificationExecution.types';

const columns: GridColDef<CertificationEvaluationDto>[] = [
  { field: 'accessDisplayName', headerName: 'Acceso', flex: 1, minWidth: 180,
    renderCell: ({ row }) => <CellTextStack primary={row.accessDisplayName} secondary={row.accessCode} /> },
  { field: 'accountName', headerName: 'Cuenta', flex: 1, minWidth: 150,
    renderCell: ({ row }) => <CellTextStack primary={row.accountName || 'Cuenta sin resolver'}
      secondary={row.expected ? 'Acceso esperado' : 'Acceso observado'} /> },
  { field: 'applicationName', headerName: 'Aplicación / Conector', flex: 1, minWidth: 180,
    renderCell: ({ row }) => <CellTextStack primary={row.applicationName || 'Sin Aplicación'}
      secondary={row.connectorName || row.technicalPlatformName || 'Sin Conector'} /> },
  { field: 'accessComparisonResult', headerName: 'Resultado', flex: 1, minWidth: 145,
    renderCell: ({ row }) => <Pill size="sm" variant="slate" showIcon glowColor={accessComparisonGlow(row.accessComparisonResult)}>
      {CERTIFICATION_ACCESS_COMPARISON_LABELS[row.accessComparisonResult] ?? row.accessComparisonResult}
    </Pill> },
  { field: 'evidenceAvailable', headerName: 'Evidencia', flex: 0.75, minWidth: 120,
    renderCell: ({ row }) => <Pill size="sm" variant="slate" showIcon glowColor={row.evidenceAvailable ? 'success' : 'neutral'}>
      {row.evidenceAvailable ? 'Disponible' : 'Sin evidencia'}
    </Pill> },
];

export function CertificationIncidentDetail({ row, runId }: {
  row: CertificationRunIncidentSummaryDto; runId: EntityId;
}) {
  const navigate = useNavigate();
  const table = useCertificationIncidentDetailQuery(runId, row);
  const { activeTab, setActiveTab, preview, accesses, deviations, selection } = table;
  const affected = preview.data?.items ?? [];
  const related = deviations.data;
  const incident = row.incident;
  return <DetailPanel fillAvailableHeight>
    <DetailHeader>
      <DetailHeader.Top>
        <DetailHeader.Identity>
          <DetailHeader.Avatar gradient="from-amber-400 via-orange-500 to-rose-500" />
          <DetailHeader.Headings>
            <DetailHeader.Title>{incident.title}</DetailHeader.Title>
            <DetailHeader.Subtitle>{row.personName || 'Sin Persona atribuida'}</DetailHeader.Subtitle>
          </DetailHeader.Headings>
        </DetailHeader.Identity>
      </DetailHeader.Top>
    </DetailHeader>

    <DrawerTabs
      value={activeTab}
      onValueChange={setActiveTab}
      alwaysShowHeader
      ariaLabel="Detalle de la incidencia"
      className="min-h-0 flex-1"
      contentClassName="min-h-0 flex-1 overflow-hidden"
    >
      <Tab name="summary" label="Resumen" icon={<Layers className="size-3.5" />}>
        <div className="min-h-0 flex-1 overflow-y-auto sataxis-custom-scrollbar">
          <AdaptiveGrid
            cols={{ base: 1, md: 2 }}
            breakpoints={{ md: 660 }}
            gap="gap-x-10 gap-y-6"
            className="items-start"
          >
            <LabelAccordion title="Detalle de la incidencia" defaultOpen>
              <LinearPropertyRow label="Persona">{row.personName || 'Sin Persona atribuida'}</LinearPropertyRow>
              {row.employeeNumber && <LinearPropertyRow label="Legajo">{row.employeeNumber}</LinearPropertyRow>}
              <LinearPropertyRow label="Cuenta">{incident.accountName || 'Cuenta receptora sin resolver'}</LinearPropertyRow>
              <LinearPropertyRow label="Conector">{incident.connectorName || 'Sin Conector identificado'}</LinearPropertyRow>
              <LinearPropertyRow label="Aplicaciones" alignTop>{incident.applications.join(', ') || 'Sin Aplicación identificada'}</LinearPropertyRow>
              <LinearPropertyRow label="Resultado">{incident.affectsResult ? 'Afecta el resultado' : 'Advertencia informativa'}</LinearPropertyRow>
              <LinearPropertyRow label="Motivo" alignTop>{incident.message}</LinearPropertyRow>
              <LinearPropertyRow label="Siguiente paso" alignTop>{row.nextStep}</LinearPropertyRow>
            </LabelAccordion>

            <div className="flex min-w-0 flex-col gap-6">
              {incident.diagnostic && <ExternalOperationDiagnosticDetails diagnostic={incident.diagnostic} />}
              <LabelAccordion title={`Accesos afectados (${incident.affectedAccessCount})`} defaultOpen>
                {preview.isFetching ? <p role="status" className="text-sm text-secondary-color">Cargando accesos...</p>
                  : preview.error ? <Button variant="outline" onClick={() => void preview.refetch()}>Reintentar accesos</Button>
                  : affected.length > 0
                  ? <div>
                    {affected.slice(0, 3).map(item => (
                      <div key={item.canonicalKey} className="flex min-w-0 items-center justify-between gap-3 border-b border-soft py-2 first:pt-0 last:border-b-0 last:pb-0">
                        <CellTextStack
                          className="min-w-0"
                          primary={item.accessDisplayName || item.accessCode || 'Acceso sin nombre'}
                          secondary={[item.accountName, item.applicationName].filter(Boolean).join(' · ') || 'Sin Cuenta atribuida'}
                        />
                        <Pill size="sm" variant="slate" showIcon glowColor={accessComparisonGlow(item.accessComparisonResult)}>
                          {CERTIFICATION_ACCESS_COMPARISON_LABELS[item.accessComparisonResult] ?? item.accessComparisonResult}
                        </Pill>
                      </div>
                    ))}
                    {incident.affectedAccessCount > 3 && (
                      <Button type="button" variant="link" size="sm" className="mt-2 px-0" onClick={() => setActiveTab('affected-accesses')}>
                        Ver todos
                      </Button>
                    )}
                  </div>
                  : <p className="text-sm text-secondary-color">No hay accesos conocidos vinculados. La incidencia conserva su impacto en la evaluación.</p>}
              </LabelAccordion>
              {row.relatedDeviationCount > 0 && <LabelAccordion title="Casos relacionados" defaultOpen>
                <p className="text-sm text-secondary-color">La evidencia de esta ejecución es histórica. El caso muestra su estado de gestión actual.</p>
                {deviations.isFetching && <p role="status">Cargando casos...</p>}
                {deviations.error && <Button variant="outline" onClick={() => void deviations.refetch()}>Reintentar casos</Button>}
                {(related?.items ?? []).map((id, index) => <Button key={String(id)} type="button" variant="outline"
                  onClick={() => {
                    const target = accessDeviationNavigation(id);
                    navigate(target.to, { state: target.state });
                  }}>Ver caso{row.relatedDeviationCount > 1 ? ` ${((related?.page ?? 1) - 1) * 20 + index + 1}` : ''}</Button>)}
                {related && related.total > related.pageSize && <Pagination minimal page={related.page}
                  pageSize={related.pageSize} total={related.total} itemLabel="casos" onPageChange={table.setDeviationPage} />}
              </LabelAccordion>}
            </div>
          </AdaptiveGrid>
        </div>
      </Tab>
      <Tab
        name="affected-accesses"
        label={`Accesos afectados (${incident.affectedAccessCount})`}
        icon={<Layers className="size-3.5" />}
        hidden={incident.affectedAccessCount === 0}
        contentLayout="edge-to-edge"
      >
        <div className="flex min-h-0 flex-1 flex-col">
          <FilterBar variant="tab-header" className="!flex-row !items-center justify-between gap-2">
            <PillGroup
              maxVisible={3}
              wrap={false}
              groups={{
                id: 'certification-incident-affected-access-filter',
                value: selection.resultFilter,
                onChange: table.changeFilter,
                options: [
                  { label: 'Todos', value: 'all' },
                  { label: 'Conformes', value: 'compliant' },
                  { label: 'Con desvío', value: 'deviation' },
                  { label: 'No evaluables', value: 'not-evaluable' },
                ],
              }}
            />
            <SearchInput
              value={selection.search}
              onSearchChange={table.changeSearch}
              placeholder="Buscar acceso, Cuenta, Aplicación o Conector..."
            />
          </FilterBar>
          {accesses.error && <Button variant="outline" onClick={() => void accesses.refetch()}>Reintentar accesos</Button>}
          <DataGrid
            size="full"
            rows={accesses.data?.items ?? []}
            loading={accesses.isFetching}
            sortingMode="server"
            sortModel={selection.sortBy ? [{ field: selection.sortBy, sort: selection.sortDir }] : []}
            onSortModelChange={table.changeSort}
            columns={columns}
            getRowId={item => item.canonicalKey}
            getRowHeight={() => 'auto'}
            getEstimatedRowHeight={() => 56}
            disableRowSelectionOnClick
            hideFooter
            className="min-h-0 flex-1"
            sx={{
              '& .MuiDataGrid-row, & .MuiDataGrid-cell': { minHeight: '56px !important' },
              '& .MuiDataGrid-cell': { py: 1, display: 'flex', alignItems: 'center' },
            }}
          />
          <div className="flex shrink-0 justify-end border-t border-soft px-3">
            <div className="w-32 shrink-0">
              <Pagination
                minimal
                page={accesses.data?.page ?? selection.page}
                pageSize={selection.pageSize}
                total={accesses.data?.total ?? 0}
                itemLabel="accesos"
                onPageChange={table.changePage}
              />
            </div>
          </div>
        </div>
      </Tab>
    </DrawerTabs>
  </DetailPanel>;
}
