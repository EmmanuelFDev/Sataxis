import { useMemo } from 'react';
import { MessageSquare } from 'lucide-react';
import { cn } from '@/lib/utils';
import { Button } from '@/components/ui/button';
import { Pagination } from '@/shared/ui/Pagination/Pagination';
import { SortableColumnButton, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { DataTable, type DataTableColDef } from '@/shared/ui/DataTable/DataTable';
import { Pill } from '@/shared/ui/Pill/Pill';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { ExpandableResultCell } from '@/shared/ui/ExpandableResultCell/ExpandableResultCell';
import { t } from '@/utils/display';
import type { CertificationReviewAccess } from '../domain/certificationAccessReview.types';
import {
  accessComparisonGlow,
  CERTIFICATION_ACCESS_COMPARISON_LABELS,
} from '../domain/certificationPersonResultsPresentation';
import { CertificationTableNoRowsOverlay } from './CertificationTableMessage';

export interface CertificationAccessesTableProps {
  accesses: CertificationReviewAccess[];
  selectedAccess: CertificationReviewAccess | null;
  onSelectAccess: (access: CertificationReviewAccess) => void;
  onOpenIncident?: (incidentId: string) => void;
  page: number;
  pageSize: number;
  total: number;
  sort: ColumnSort | null;
  onSort: (field: string) => void;
  onPageChange: (page: number, pageSize: number) => void;
  loading?: boolean;
}

function isRecipientCoverageIssue(reasonCode?: string) {
  return (
    reasonCode === 'MissingRecipientAccount' ||
    reasonCode === 'AmbiguousRecipientAccount' ||
    reasonCode === 'MissingApplicationConnector'
  );
}

function accessCoveragePresentation(access: CertificationReviewAccess) {
  if (access.evaluationReasonCode === 'UnverifiedExternalIdentity') {
    return { label: 'Identidad no verificada', glowColor: 'danger' };
  }
  if (isRecipientCoverageIssue(access.evaluationReasonCode)) {
    return {
      label: access.evaluationReasonCode === 'AmbiguousRecipientAccount' ? 'Receptor ambiguo' : 'Receptor incompleto',
      glowColor: 'danger',
    };
  }
  return access.evidenceAvailable
    ? { label: 'Evidencia disponible', glowColor: 'success' }
    : { label: 'Evidencia incompleta', glowColor: 'warning' };
}

export function CertificationAccessesTable({
  accesses,
  selectedAccess,
  onSelectAccess,
  onOpenIncident,
  page: currentAccessPage,
  pageSize: accessPageSize,
  total,
  sort: accessSort,
  onSort: handleSort,
  onPageChange,
  loading = false,
}: CertificationAccessesTableProps) {
  const columns = useMemo<DataTableColDef<CertificationReviewAccess>[]>(() => [
    {
      field: 'access',
      headerName: 'Acceso evaluado',
      flex: 1.3,
      minWidth: 200,
      sortable: false,
      responsive: { priority: 1 },
      renderHeader: () => (
        <SortableColumnButton
          label="Acceso evaluado"
          field="access"
          sort={accessSort}
          onSort={handleSort}
        />
      ),
      renderCell: ({ row }) => (
        <CellTextStack
          primary={row.accessDisplayName || row.accessCode || '-'}
          secondary={[
            row.accountName || (isRecipientCoverageIssue(row.evaluationReasonCode)
              ? 'Sin Cuenta receptora'
              : 'Sin Cuenta asociada'),
            row.connectorName,
            t(row.accessKind),
            row.accessCode !== row.accessDisplayName ? row.accessCode : undefined,
            row.criticality ? `Criticidad ${row.criticality}` : undefined,
            row.effectiveCapabilities?.length
              ? `${row.effectiveCapabilities.length} ${row.effectiveCapabilities.length === 1 ? 'capacidad' : 'capacidades'
              }`
              : undefined,
          ]
            .filter(Boolean)
            .join(' · ')}
        />
      ),
    },
    {
      flex: 1,
      field: 'comparison',
      headerName: 'Comparación',
      minWidth: 190,
      renderHeader: () => (
        <SortableColumnButton
          label="Comparación"
          field="comparison"
          sort={accessSort}
          onSort={handleSort}
        />
      ),
      renderCell: ({ row }) => (
        <CellTextStack
          className="py-1.5"
          primary={(
            <Pill size="sm" variant="slate" glowColor={accessComparisonGlow(row.accessComparisonResult)} showIcon>
              {CERTIFICATION_ACCESS_COMPARISON_LABELS[row.accessComparisonResult] ?? row.accessComparisonResult}
            </Pill>
          )}
          secondary={row.incidentId && onOpenIncident ? (
            <Button
              variant="link"
              size="xs"
              onClick={event => {
                event.stopPropagation();
                onOpenIncident(row.incidentId!);
              }}
            >
              Ir a incidencia
            </Button>
          ) : undefined}
        />
      ),
    },
    {
      field: 'explanation',
      headerName: 'Resultado',
      renderHeader: () => (
        <SortableColumnButton
          label="Resultado"
          field="explanation"
          sort={accessSort}
          onSort={handleSort}
        />
      ),
      minWidth: 220,
      flex: 1.4,
      responsive: { minContainerWidth: 720 },
      renderCell: ({ row }) => {
        const resultLines = [
          row.evaluationExplanation || 'Sin resultado',
          row.recommendation ? t(row.recommendation) : '',
        ].filter((line): line is string => Boolean(line));

        return (
          <ExpandableResultCell lines={resultLines} />
        );
      },
    },
    {
      field: 'coverage',
      headerName: 'Cobertura',
      flex: 1,
      minWidth: 130,
      sortable: false,
      responsive: { minContainerWidth: 580, priority: 5 },
      renderHeader: () => (
        <SortableColumnButton
          label="Cobertura"
          field="coverage"
          sort={accessSort}
          onSort={handleSort}
        />
      ),
      renderCell: ({ row }) => {
        const presentation = accessCoveragePresentation(row);
        const secondary = row.recipientResolution
          ? `${row.recipientResolution.businessApplicationName || 'Aplicación'} · ${
              row.recipientResolution.connectorName ||
              row.recipientResolution.connectorCode ||
              'Conector'
            }`
          : row.connectorName || undefined;

        return (
          <CellTextStack
            primary={(
              <Pill size="sm" variant="slate" glowColor={presentation.glowColor} showIcon>
                {presentation.label}
              </Pill>
            )}
            secondary={secondary}
          />
        );
      },
    },
    {
      field: 'review',
      headerName: 'Comentarios',
      width: 140,
      sortable: false,
      responsive: { priority: 3 },
      renderCell: ({ row }) => {
        const isSelected = selectedAccess?.key === row.key;
        return row.certificationItemId ? (
          <Button
            type="button"
            variant={isSelected ? 'default' : 'outline'}
            size="xs"
            className={cn(
              "gap-1 text-xs h-7 px-2.5 font-medium transition-all shadow-none",
              isSelected
                ? "!bg-primary !text-primary-foreground font-semibold"
                : "text-primary-color border-soft hover:bg-muted/70"
            )}
            onClick={(e) => {
              e.stopPropagation();
              onSelectAccess(row);
            }}
          >
            <MessageSquare className="size-3.5 shrink-0" />
            <span>{isSelected ? 'Revisando' : 'Comentarios'}</span>
          </Button>
        ) : (
          <span className="text-secondary-color text-xs">Detalle histórico</span>
        );
      },
    },
  ], [accessSort, selectedAccess, onOpenIncident, onSelectAccess, handleSort]);

  return (
    <div className="flex-1 min-h-0 flex flex-col w-full">
      <div className="flex-1 min-h-[220px] w-full flex flex-col">
        <DataTable<CertificationReviewAccess>
          rows={accesses}
          loading={loading}
          columns={columns}
          getRowId={(row) => row.key}
          selected={selectedAccess}
          onRowClick={(row) => onSelectAccess(row)}
          rowHeight={'auto'}
          rowDividers
          showColumnHeaders
          slots={{ noRowsOverlay: CertificationTableNoRowsOverlay }}
          disableHorizontalScroll
          className="w-full bg-transparent flex-1 min-h-0"
        />
      </div>
      <div className="shrink-0 px-4 pb-3 pt-2">
        <Pagination
          page={currentAccessPage}
          pageSize={accessPageSize}
          total={total}
          itemLabel="accesos"
          minimal
          onPageChange={onPageChange}
        />
      </div>
    </div>
  );
}
