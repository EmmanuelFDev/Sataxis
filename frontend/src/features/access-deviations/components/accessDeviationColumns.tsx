import { createGovernanceTasksColumn } from '@/shared/ui/GovernedOperationStatusPill';
import { visibleEntityOperations } from '@/shared/governed-operations/governedEntityState';
import type { GridColDef } from '@mui/x-data-grid';
import { CheckCircle2, Eye } from 'lucide-react';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { CopyButton } from '@/shared/ui/Buttons/CopyButton';
import { COMPACT_DATE_COLUMN_PROPS, TableDateCell } from '@/shared/ui/DateCell/DateCell';
import { ExpandableResultCell } from '@/shared/ui/ExpandableResultCell/ExpandableResultCell';
import { CriticidadIndicator } from '@/shared/ui/Pill/CriticidadIndicator';
import { Pill, type PillVariant } from '@/shared/ui/Pill/Pill';
import { SortableColumnButton, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import { accessDeviationTitle, translateDeviationValue } from '../domain/accessDeviationPresentation';
import type { AccessDeviation } from '../domain/accessDeviationTypes';
import { canResolveRecipientAccount } from '../hooks/useAccessDeviationResolutionForm';
import { canApplyAccessDeviationAction } from '../hooks/useAccessDeviationActionForm';

export interface AccessDeviationColumnsOptions {
  sort: ColumnSort | null;
  onSort: (field: string) => void;
  onOpen: (deviation: AccessDeviation) => void;
  onResolve?: (deviation: AccessDeviation) => void;
}

function statusTone(status: string): PillVariant {
  switch (status) {
    case 'Open': return 'rose';
    case 'InReview': return 'amber';
    case 'PendingRemediation': return 'purple';
    case 'Remediated': return 'emerald';
    default: return 'slate';
  }
}

export function getAccessDeviationColumns({
  sort,
  onSort,
  onOpen,
  onResolve,
}: AccessDeviationColumnsOptions): GridColDef<AccessDeviation>[] {
  const ordering = (field: string, label: string): Partial<GridColDef<AccessDeviation>> => ({
    sortable: false,
    renderHeader: () => <SortableColumnButton label={label} field={field} sort={sort} onSort={onSort} />,
  });

  return [
    {
      field: 'deviationType',
      headerName: 'Tipo de desvío',
      ...ordering('deviationType', 'Tipo de desvío'),
      minWidth: 175,
      flex: 1.15,
      renderCell: ({ row }) => {
        const typeLabel = translateDeviationValue(row.deviationType);
        const publicId = accessDeviationTitle(row) || String(row.id).slice(0, 8);
        const shortPublicId = publicId;
        return (
          <div className='flex items-center gap-3'>
            <CriticidadIndicator value={row.severity} minimal size='xs' />
            <CellTextStack
              primary={typeLabel}
              primaryClassName="py-1 text-sm font-bold leading-4 text-primary-color !overflow-visible !whitespace-normal !text-clip break-words"
              secondary={(
                <div className="flex min-w-0 items-center gap-1.5 whitespace-nowrap">
                  <span
                    className="select-text font-mono text-[10px] max-w-24 truncate font-normal text-secondary-color"
                    title={`ID público: ${publicId}`}
                  >
                    {shortPublicId}
                  </span>
                  <CopyButton
                    text={publicId}
                    label="Copiar ID público"
                    copiedLabel="ID copiado"
                    showText={false}
                    tooltipText="Copiar ID público"
                    size="xs"
                    className="!border-0 !bg-transparent !p-0.5"
                  />
                </div>
              )}
              secondaryClassName="text-xs font-normal text-secondary-color !overflow-visible !whitespace-normal !text-clip"
            />
          </div>
        );
      },
    },

    {
      field: 'personAccount',
      headerName: 'Identidad / cuenta',
      ...ordering('personAccount', 'Identidad / cuenta'),
      minWidth: 145,
      flex: 1,
      renderCell: ({ row }) => (
        <CellTextStack
          primary={row.personLabel ?? 'Identidad no disponible'}
          secondary={row.accountLabel ?? 'Sin cuenta vinculada'}
          primaryClassName="whitespace-normal break-words text-sm font-normal text-primary-color"
          secondaryClassName="whitespace-normal break-words text-xs text-secondary-color"
        />
      ),
    },
    {
      field: 'platformApplication',
      headerName: 'Aplicación',
      ...ordering('application', 'Aplicación'),
      minWidth: 140,
      flex: 0.9,
      sortable: false,
      renderCell: ({ row }) => (
        <div
          className="whitespace-normal break-words text-sm font-normal text-primary-color"
        >
          {row.applicationLabel ?? 'Sin aplicación vinculada'}
        </div>
      ),
    },
    {
      field: 'description',
      headerName: 'Diagnóstico',
      flex: 1.25,
      minWidth: 180,
      sortable: false,
      renderCell: ({ row }) => (
        <ExpandableResultCell
          lines={[row.description || 'Sin diagnóstico']}
        />
      ),
    },
    {
      field: 'recommendedAction',
      headerName: 'Acción recomendada',
      flex: 1.05,
      minWidth: 160,
      sortable: false,
      renderCell: ({ row }) => {
        const label = row.recommendedAction
          ? translateDeviationValue(row.recommendedAction)
          : 'Sin acción recomendada';
        return <ExpandableResultCell lines={[label]} />;
      },
    },

    {
      field: 'createdAt',
      headerName: 'Inicio',
      ...ordering('createdAt', 'Inicio'),
      ...COMPACT_DATE_COLUMN_PROPS,
      flex: 0.72,
      renderCell: ({ row }) => <TableDateCell value={row.detectedAt ?? row.lastDetectedAt ?? row.createdAt} />,
    },
    {
      field: 'detectionCount', headerName: 'Detecciones', minWidth: 120, flex: 0.78, sortable: false,
      ...ordering('detectionCount', 'Detecciones'),
      renderCell: ({ row }) => {
        const count = row.detectionCount ?? 0;
        if (count <= 0) {
          return (
            <span
              className="text-sm font-normal text-secondary-color"
              title="Sin detecciones registradas."
            >
              Sin detecciones
            </span>
          );
        }
        return (
          <div
            className="flex items-baseline gap-1"
            title={
              count > 1
                ? `${count.toLocaleString('es-AR')} detecciones históricas acumuladas para este desvío.`
                : 'Primera detección registrada.'
            }
          >
            <span className="text-sm font-semibold text-primary-color">{count.toLocaleString('es-AR')}</span>
            <span className="text-xs font-normal text-secondary-color">{count === 1 ? 'detección' : 'detecciones'}</span>
          </div>
        );
      },
    },
    {
      field: 'dueDate',
      headerName: 'Vencimiento',
      ...ordering('dueDate', 'Vencimiento'),
      ...COMPACT_DATE_COLUMN_PROPS,
      flex: 0.72,
      renderCell: ({ row }) => <TableDateCell value={row.dueDate} />,
    },
    /*
        {
          field: 'severity',
          headerName: 'Criticidad',
          ...ordering('severity', 'Criticidad'),
          width: 110,
          renderCell: ({ row }) => <CriticidadIndicator value={row.severity} size="sm" />,
        }, */
    {
      ...createGovernanceTasksColumn<AccessDeviation>({
        getOperations: row => visibleEntityOperations(row),
      }),
      minWidth: 180,
      flex: 1.05,
    },
    {
      field: 'status',
      headerName: 'Estado',
      ...ordering('status', 'Estado'),
      minWidth: 140,
      flex: 0.82,
      renderCell: ({ row }) => (
        <Pill size="sm" variant="slate" showIcon glowColor={statusTone(row.status)}>
          {translateDeviationValue(row.status)}
        </Pill>
      ),
    },
    {
      field: 'actions',
      headerName: '',
      width: 48,
      minWidth: 48,
      sortable: false,
      filterable: false,
      disableColumnMenu: true,
      align: 'right',
      headerAlign: 'right',
      renderCell: ({ row }) => {
        const canResolve = Boolean(onResolve && (canApplyAccessDeviationAction(row) || canResolveRecipientAccount(row)));

        return (
          <div className="flex w-full items-center justify-end" onClick={event => event.stopPropagation()}>
            <TableButtonDropdown
              headerMode="none"
              buttons={[
                ...(canResolve ? [
                  <DropdownListItem
                    key="resolve"
                    icon={<CheckCircle2 className="size-4 text-inherit" />}
                    label="Resolución"
                    onClick={() => onResolve?.(row)}
                  />,
                ] : []),
                <DropdownListItem
                  key="view"
                  icon={<Eye className="size-4 text-inherit" />}
                  label="Ver detalle"
                  onClick={() => onOpen(row)}
                />,
              ]}
            />
          </div>
        );
      },
    },
  ];
}
