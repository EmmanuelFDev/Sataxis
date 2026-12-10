import { useMemo } from 'react';
import type { GridColDef, GridRenderCellParams } from '@mui/x-data-grid';
import { Accordion } from '@/shared/ui/Accordion/Accordion';
import { Pill } from '@/shared/ui/Pill/Pill';
import { DataTable } from '@/shared/ui/DataTable/DataTable';
import { SortableColumnButton } from '@/shared/ui/DataTable/SortableHeader';
import { Pagination } from '@/shared/ui/Pagination/Pagination';
import type { CertificationHierarchyEngine } from '../hooks/useCertificationHierarchyEngine';
import type { CertificationOrphanAccountRow } from '../domain/certificationHierarchy.types';
import { CertificationTableMessage, CertificationTableNoRowsOverlay } from './CertificationTableMessage';

export interface CertificationHierarchyOrphansProps {
  engine: CertificationHierarchyEngine;
}

function orphanStateLabel(state: CertificationOrphanAccountRow['state']) {
  if (state === 'deviation') return 'Con desvíos';
  if (state === 'incomplete') return 'Error';
  return 'Sin desvíos';
}

export function CertificationHierarchyOrphans({ engine }: CertificationHierarchyOrphansProps) {
  const orphan = engine.orphanAccounts;

  // Si no hay cuentas huérfanas disponibles, no se muestra el acordeón en la interfaz
  if (orphan.totalCount === 0 && !orphan.loading) {
    return null;
  }

  const orphanTotalPages = Math.max(1, Math.ceil(orphan.totalCount / orphan.pageSize));

  const columns = useMemo<GridColDef<CertificationOrphanAccountRow>[]>(
    () => [
      {
        field: 'technicalPlatformName',
        headerName: 'Plataforma',
        sortable: false,
        renderHeader: () => (
          <SortableColumnButton
            label="Plataforma"
            field="platform"
            sort={orphan.sort}
            onSort={orphan.sortField}
          />
        ),
        flex: 1,
        minWidth: 160,
      },
      {
        field: 'applicationName',
        headerName: 'Aplicación',
        sortable: false,
        renderHeader: () => (
          <SortableColumnButton
            label="Aplicación"
            field="application"
            sort={orphan.sort}
            onSort={orphan.sortField}
          />
        ),
        flex: 1,
        minWidth: 160,
      },
      {
        field: 'accountName',
        headerName: 'Cuenta',
        sortable: false,
        renderHeader: () => (
          <SortableColumnButton
            label="Cuenta"
            field="account"
            sort={orphan.sort}
            onSort={orphan.sortField}
          />
        ),
        flex: 1.2,
        minWidth: 180,
        renderCell: (params: GridRenderCellParams<CertificationOrphanAccountRow>) => (
          <strong className="text-xs text-primary-color">{params.row.accountName}</strong>
        ),
      },
      {
        field: 'state',
        headerName: 'Resultado dentro del alcance',
        sortable: false,
        renderHeader: () => (
          <SortableColumnButton
            label="Resultado dentro del alcance"
            field="state"
            sort={orphan.sort}
            onSort={orphan.sortField}
          />
        ),
        flex: 1.5,
        minWidth: 240,
        renderCell: (params: GridRenderCellParams<CertificationOrphanAccountRow>) => {
          const row = params.row;
          const badgeClass =
            row.state === 'deviation'
              ? 'danger'
              : row.state === 'incomplete'
                ? 'danger'
                : 'success';

          return (
            <div className="flex flex-col justify-center h-full py-1">
              <span className={`campaignRiskBadge ${badgeClass}`}>{orphanStateLabel(row.state)}</span>
              <small className="text-[11px] text-secondary-color truncate">
                {row.accesses} {row.accesses === 1 ? 'acceso' : 'accesos'} · {row.findings}{' '}
                {row.findings === 1 ? 'desvío' : 'desvíos'} · {row.notEvaluableAccesses} no evaluables
              </small>
            </div>
          );
        },
      },
    ],
    [orphan.sort, orphan.sortField],
  );

  return (
    <section className="pt-4" aria-label="Cuentas sin Identidad dentro del alcance">
      <Accordion
        title="Cuentas sin Identidad"
        description="Estas cuentas no forman parte de los totales de Identidades del árbol. Sólo se listan sus accesos dentro del alcance técnico."
        hideNumber={true}
        isOpen={orphan.isOpen}
        defaultOpen={false}
        collapsible={true}
        onToggle={(isOpen) => {
          if (isOpen !== orphan.isOpen) {
            orphan.toggle();
          }
        }}
        badge={
          <Pill size="xs" variant="slate">
            {orphan.totalCount} {orphan.totalCount === 1 ? 'cuenta' : 'cuentas'}
          </Pill>
        }
      >
        {orphan.error ? (
          <CertificationTableMessage role="alert" className="flex flex-col gap-1">
            <strong>No se pudieron cargar las cuentas sin Identidad</strong>
            <span>{orphan.error}</span>
          </CertificationTableMessage>
        ) : (
          <div className="w-full">
            <DataTable<CertificationOrphanAccountRow>
              rows={orphan.items}
              columns={columns}
              getRowId={row => row.key}
              rowHeight={48}
              columnHeaderHeight={38}
              showColumnHeaders={true}
              loading={orphan.loading}
              size="full"
              slots={{ noRowsOverlay: CertificationTableNoRowsOverlay }}
              className="border-none"
            />
          </div>
        )}

        {orphanTotalPages > 1 && (
          <div className="flex justify-end pt-2">
            <Pagination
              page={orphan.page}
              pageSize={orphan.pageSize}
              total={orphan.totalCount}
              itemLabel="cuentas"
              onPageChange={nextPage => orphan.setPage(nextPage)}
            />
          </div>
        )}
      </Accordion>
    </section>
  );
}
