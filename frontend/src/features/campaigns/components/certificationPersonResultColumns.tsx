import type { GridColDef } from '@mui/x-data-grid';
import { Eye } from 'lucide-react';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { Pill } from '@/shared/ui/Pill/Pill';
import { SortableColumnButton, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import type { CertificationPersonResult } from '../domain/campaignTypes';
import {
  agileRoleSummary,
  CERTIFICATION_PERSON_STATUS_LABELS,
  CERTIFICATION_PERSON_STATUS_DESCRIPTIONS,
  personStatusGlow,
  primaryFormalAssignment,
  secondaryAgileRoleSummary,
  summarize,
} from '../domain/certificationPersonResultsPresentation';
import { COMPACT_DATE_COLUMN_PROPS, TableDateCell } from '@/shared/ui/DateCell';

interface CertificationPersonResultColumnsOptions {
  sort: ColumnSort | null;
  onSort: (field: string) => void;
  onOpen: (person: CertificationPersonResult) => void;
  ianaTimeZone: string;
}

export function getCertificationPersonResultColumns({
  sort,
  onSort,
  onOpen,
}: CertificationPersonResultColumnsOptions): GridColDef<CertificationPersonResult>[] {
  const ordering = (field: string, label: string): Partial<GridColDef<CertificationPersonResult>> => ({
    sortable: false,
    renderHeader: () => <SortableColumnButton label={label} field={field} sort={sort} onSort={onSort} />,
  });

  return [
    {
      field: 'person',
      headerName: 'Identidad',
      ...ordering('person', 'Identidad'),
      minWidth: 190,
      flex: 1.1,
      renderCell: ({ row }) => (
        <CellTextStack
          primary={row.person.personName}
          secondary={row.person.employeeNumber || 'Sin legajo'}
        />
      ),
    },
    {
      field: 'formal',
      headerName: 'Estructura formal y Posición',
      ...ordering('formal', 'Estructura formal y Posición'),
      minWidth: 230,
      flex: 1.35,
      renderCell: ({ row }) => {
        const formal = primaryFormalAssignment(row.person.formalAssignments);
        return (
          <CellTextStack
            primary={formal?.positionName || 'Sin asignación formal'}
            secondary={formal ? formal.organizationPath.map(segment => segment.name).join(' > ') : '—'}
          />
        );
      },
    },
    {
      field: 'laborRoles',
      headerName: 'Roles Laborales',
      minWidth: 190,
      flex: 1.1,
      sortable: false,
      renderCell: ({ row }) => (
        <CellTextStack
          primary={summarize(row.person.laborRoles.map(role => role.name), 'Sin Roles Laborales')}
          secondary={`${row.person.laborRoles.length} resultantes`}
        />
      ),
    },
    {
      field: 'agileRoles',
      headerName: 'Organización Agile',
      minWidth: 200,
      flex: 1.15,
      sortable: false,
      renderCell: ({ row }) => (
        <CellTextStack
          primary={agileRoleSummary(row.person.agileRoles)}
          secondary={secondaryAgileRoleSummary(row.person.agileRoles)}
        />
      ),
    },
    {
      field: 'accesses',
      headerName: 'Accesos',
      minWidth: 210,
      flex: 1.2,
      sortable: false,
      renderCell: ({ row }) => (
        <CellTextStack
          primary={`${row.metrics.evaluatedCount} evaluados`}
          secondary={`${row.metrics.compliantCount} conformes · ${row.metrics.findingCount} desvíos · ${row.metrics.notEvaluableCount} no evaluables`}
        />
      ),
    },
    {
      field: 'status',
      headerName: 'Resultado',
      ...ordering('status', 'Resultado'),
      minWidth: 190,
      flex: 0.9,
      renderCell: ({ row }) => (
        <div className="flex min-w-0 flex-col items-start gap-1">
          <Pill size="sm" variant="slate" showIcon glowColor={personStatusGlow(row.metrics.status)}
            title={CERTIFICATION_PERSON_STATUS_DESCRIPTIONS[row.metrics.status]}>
            {CERTIFICATION_PERSON_STATUS_LABELS[row.metrics.status]}
          </Pill>
          {!row.historicalContextAvailable && (
            <span className="truncate text-[10px] text-secondary-color">Contexto histórico no disponible</span>
          )}
        </div>
      ),
    },
    {
      field: 'capturedAt',
      headerName: 'Fecha de captura',
      ...ordering('capturedAt', 'Fecha de captura'),
      ...COMPACT_DATE_COLUMN_PROPS,
      renderCell: ({ row }) => row.historicalContextAvailable
        ? <TableDateCell value={row.person.capturedAt} />
        : <span className="text-xs text-secondary-color"></span>,
    },
    {
      field: 'actions',
      headerName: '',
      width: 54,
      sortable: false,
      renderCell: ({ row }) => (
        <TableButtonDropdown
          buttons={[
            <DropdownListItem
              key="open-detail"
              label="Abrir detalle"
              icon={<Eye className="size-4" />}
              onClick={() => onOpen(row)}
            />,
          ]}
        />
      ),
    },
  ];
}
