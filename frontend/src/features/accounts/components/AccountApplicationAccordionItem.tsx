import { StatusIndicatorPill } from '@/components/PriorityPill';
import { Button } from '@/components/ui/button';
import { accessRemediationTaskNavigation } from '@/features/access-change-tasks/domain/accessChangeTasksNavigation';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import {
  formatRemediationOperation,
  formatRemediationStatus,
  formatTechnicalAccessState,
  technicalAccessStateVariant,
  type PersonAccountRecipientConnectorIdentity,
  type PersonAccountRecipientItem,
  type PersonAccountRecipientTechnicalAccess,
} from '@/features/persons/accounts/domain/personAccountRecipientTypes';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { DataTable, type DataTableColDef } from '@/shared/ui/DataTable';
import { GovernedOperationStatusCell } from '@/shared/ui/GovernedOperationStatusPill';
import { visibleEntityOperations } from '@/shared/governed-operations/governedEntityState';
import { Pill } from '@/shared/ui/Pill/Pill';
import { InlineCallout } from '@/shared/ui/InlineCallout';
import { Cpu } from 'lucide-react';
import React, { useMemo } from 'react';
import { Link } from 'react-router-dom';
import type { AccountTechnicalConnectionGovernedState } from '../api/accountContracts';
import { accountConnectionResolutionLabel, externalAccountIdTypeLabel } from '../domain/accountConnectionModel';
import { accountStatusLabel } from '../domain/accountModel';
import { AccountMinimalAccordionItem } from './AccountMinimalAccordionItem';
import { associationAccessSummary } from '../domain/recipientAssociationPresentation';
import { recipientRetentionModeLabel } from '../domain/recipientRetentionPolicy';
import { useDisplayTimeZone } from '@/services/displayTimeZone';
import { formatUtcInSystemTimeZone } from '@/services/systemTimeZone';

export interface AccountApplicationAccordionItemProps {
  item: PersonAccountRecipientItem;
  technicalConnections?: AccountTechnicalConnectionGovernedState[];
  defaultOpen?: boolean;
  accountActive?: boolean;
  disabled?: boolean;
  busy?: boolean;
  deletionPending?: boolean;
  readOnly?: boolean;
  onSynchronizeRecipient?: (item: PersonAccountRecipientItem) => void;
  onUnlinkRecipient?: (item: PersonAccountRecipientItem) => void;
}

const EMBEDDED_TABLE_CLASS_NAME = 'w-full !rounded-none !border-0 !bg-transparent [&_.recursive-flex-table-header]:overflow-hidden [&_.recursive-flex-table-header]:rounded-lg [&_.recursive-flex-table-header]:!border-b-0';

export const AccountApplicationAccordionItem: React.FC<AccountApplicationAccordionItemProps> = ({
  item,
  technicalConnections = [],
  defaultOpen = false,
  accountActive = true,
  disabled = false,
  busy = false,
  deletionPending = false,
  readOnly = false,
  onSynchronizeRecipient,
  onUnlinkRecipient,
}) => {
  const accessList = item.access ?? [];
  const displayTimeZone = useDisplayTimeZone();
  const retirement = item.retirement;
  const recipientRetiring = item.status === 'Retiring';
  const applicationActive = item.status === 'Active';
  const sectionId = `${item.businessApplicationId}-${item.connectorId}`;

  // Resolver identidades del conector para esta aplicación
  const connectorIdentities: PersonAccountRecipientConnectorIdentity[] =
    item.connectorIdentities && item.connectorIdentities.length > 0
      ? item.connectorIdentities
      : technicalConnections
        .filter((c) => String(c.connectorId) === String(item.connectorId))
        .map((conn) => ({
          connectorId: conn.connectorId,
          connectorCode: conn.technicalConnectionCode,
          connectorName: conn.connectorName,
          connectorType: '',
          externalAccountId: conn.externalAccountId,
          externalAccountIdType: conn.externalAccountIdType,
          externalAccountScope: conn.externalScope,
          observedAccountName: conn.observedAccountName,
          observedStatus: conn.observedStatus,
          resolutionStatus: conn.resolutionStatus,
          source: conn.source,
          lastReconciledAt: conn.lastReconciledAt,
          lastOperationStatus: conn.lastOperationStatus,
          governedOperations: conn.governedOperations,
        }));

  const governedWorkActive = (item.governedOperations ?? []).some(hasActiveGovernedOperationWork)
    || connectorIdentities.some((identity) => (identity.governedOperations ?? []).some(hasActiveGovernedOperationWork));

  // Roles y permisos comparten la misma lectura tabular; el tipo se informa como metadato.
  const technicalAccessColumns = useMemo<DataTableColDef<PersonAccountRecipientTechnicalAccess>[]>(
    () => [
      {
        field: 'name',
        headerName: 'Elemento',
        flex: 1.8,
        minWidth: 200,
        renderCell: ({ row }) => (
          <CellTextStack
            primary={row.name}
            secondary={`${row.accessType === 'TechnicalRole' ? 'Rol técnico' : 'Permiso técnico'} · ${row.code}`}
            primaryClassName="text-sm font-normal text-primary-color truncate"
          />
        ),
      },
      {
        field: 'classification',
        headerName: 'Estado',
        flex: 1.3,
        minWidth: 220,
        renderCell: ({ row }) => (
          <Pill
            variant={technicalAccessStateVariant(row)}
            size="xs"
            className="whitespace-nowrap shrink-0"
          >
            {formatTechnicalAccessState(row)}
          </Pill>
        ),
      },
      {
        field: 'origins',
        headerName: 'Origen / Política',
        flex: 1.2,
        minWidth: 160,
        responsive: { minContainerWidth: 380 },
        renderCell: ({ row }) => {
          if (row.origins && row.origins.length > 0) {
            return (
              <span
                className="text-sm font-normal text-primary-color truncate"
                title={row.origins.join(', ')}
              >
                {row.origins.join(', ')}
              </span>
            );
          }
          if (row.expected) {
            return <span className="text-sm font-normal text-primary-color truncate">Política de acceso</span>;
          }
          return <span className="text-placeholder-color text-xs">-</span>;
        },
      },
    ],
    []
  );

  // Columnas responsivas para Estado de la cuenta en la conexión
  const connectorIdentityColumns = useMemo<DataTableColDef<PersonAccountRecipientConnectorIdentity>[]>(
    () => [
      {
        field: 'connectorName',
        headerName: 'Conexión técnica',
        flex: 1.2,
        minWidth: 160,
        renderCell: ({ row }) => (
          <CellTextStack
            primary={row.connectorName}
            secondary={row.connectorCode}
            primaryClassName="text-sm font-normal text-primary-color truncate"
          />
        ),
      },
      {
        field: 'externalAccountId',
        headerName: 'Identidad externa',
        flex: 1.2,
        minWidth: 160,
        renderCell: ({ row }) => (
          <div className="flex flex-col min-w-0 py-1.5 font-mono text-[11px] text-secondary-color">
            <div className="flex items-center gap-1 min-w-0 flex-wrap">
              <span className="text-primary-color font-normal truncate" title={row.externalAccountId || 'Pendiente de resolver'}>
                {row.externalAccountId || 'Pendiente de resolver'}
              </span>
              {row.externalAccountIdType && (
                <span className="text-[10px] text-secondary-color">
                  [{externalAccountIdTypeLabel(row.externalAccountIdType)}]
                </span>
              )}
            </div>
            {row.externalAccountScope && (
              <span className="text-[10px] text-secondary-color/80 truncate" title={`Ámbito: ${row.externalAccountScope}`}>
                Ámbito: {row.externalAccountScope}
              </span>
            )}
          </div>
        ),
      },
      {
        field: 'observedStatus',
        headerName: 'Estado observado',
        flex: 1.1,
        minWidth: 150,
        responsive: { minContainerWidth: 440 },
        renderCell: ({ row }) => (
          <div className="flex items-center gap-1.5 flex-wrap">
            {row.observedStatus
              ? <StatusIndicatorPill value={accountStatusLabel(row.observedStatus)} minimal={false} />
              : <span className="text-sm font-normal text-primary-color">-</span>}
            <GovernedOperationStatusCell operations={visibleEntityOperations(row)} />
          </div>
        ),
      },
      {
        field: 'resolutionStatus',
        headerName: 'Resolución',
        flex: 1.4,
        minWidth: 220,
        renderCell: ({ row }) => (
          <Pill
            variant="slate"
            size="xs"
            className="whitespace-nowrap shrink-0"
          >
            {accountConnectionResolutionLabel(row.resolutionStatus)}
          </Pill>
        ),
      },
    ],
    []
  );

  return (
    <AccountMinimalAccordionItem
      title={(
        <span className="flex min-w-0 flex-col gap-0.5 text-left">
          <span className="truncate text-xs font-semibold text-primary-color">{item.applicationName}</span>
          <span className="truncate text-[11px] font-normal text-secondary-color">
            {item.connectorName}{item.connectorCode ? ` (${item.connectorCode})` : ''}
          </span>
        </span>
      )}
      defaultOpen={defaultOpen}
      historyStateKey={`account:${item.accountId}:application:${sectionId}:expanded`}
      action={
        <div className="flex items-center gap-2 shrink-0 flex-wrap">
          {recipientRetiring ? (
            <Pill variant="slate" glowColor="amber" showIcon size="xs">
              Retiro en curso
            </Pill>
          ) : (
            <Pill
              variant="slate"
              glowColor={item.status === 'Active' ? 'emerald' : 'slate'}
              showIcon
              size="xs"
            >
              {item.status === 'Active' ? 'Vinculada' : item.status}
            </Pill>
          )}
          <span className="text-xs text-secondary-color tabular-nums">
            {item.presentation ? associationAccessSummary(item.presentation) : 'Detalle de accesos'}
          </span>
          <GovernedOperationStatusCell operations={visibleEntityOperations(item)} />
        </div>
      }
      contentClassName="space-y-4 pt-0"
    >
      {item.presentation && <div className="space-y-1 text-xs text-secondary-color">
        <p>{item.presentation.reason}</p>
        {item.presentation.hasOtherBlockingOperations && item.presentation.group !== 'Pending'
          && <p>Otra operación del modelo o una lectura del Conector todavía necesita este vínculo.</p>}
        <p>Regla: {recipientRetentionModeLabel(item.presentation.policy.effectiveMode)} · {item.presentation.policy.source === 'General' ? 'Configuración general' : 'Este Conector'}.</p>
        {item.presentation.lastObservedAt && <p>Última observación registrada: {formatUtcInSystemTimeZone(item.presentation.lastObservedAt, displayTimeZone)}.</p>}
      </div>}
      {/* Alerta de retiro si existe */}
      {retirement && (
        <InlineCallout tone="warning" size="sm">
          {retirement.message} Destinos verificados: {Number(retirement.verifiedTargetCount ?? 0)} de {Number(retirement.targetCount ?? 0)}.
        </InlineCallout>
      )}

      {accessList.length > 0 && (
        <section
          aria-labelledby={connectorIdentities.length > 0 ? `technical-access-${sectionId}` : undefined}
          className="space-y-2 pt-1"
        >
          {connectorIdentities.length > 0 && (
            <div className="flex items-center justify-start gap-3 px-1">
              <div className="flex items-center gap-2 min-w-0">
                <h4 id={`technical-access-${sectionId}`} className="text-xs font-normal text-primary-color">
                  Accesos técnicos
                </h4>
              </div>
              <span className="text-xs text-secondary-color tabular-nums">{accessList.length}</span>
            </div>
          )}
          <DataTable<PersonAccountRecipientTechnicalAccess>
            rows={accessList}
            columns={technicalAccessColumns}
            getRowId={(row) => String(row.accessId ?? `${row.accessType}-${row.code}`)}
            rowHeight="auto"
            rowDividers
            showColumnHeaders
            disableHorizontalScroll
            loading={false}
            getRowClassName={() => '!cursor-default'}
            className={EMBEDDED_TABLE_CLASS_NAME}
          />
        </section>
      )}

      {connectorIdentities.length > 0 && (
        <div className="space-y-2">
          {accessList.length > 0 && (
            <h4 className="px-1 text-xs font-normal text-primary-color">
              Estado de la cuenta en la conexión
            </h4>
          )}
          <DataTable<PersonAccountRecipientConnectorIdentity>
            rows={connectorIdentities}
            columns={connectorIdentityColumns}
            getRowId={(row) =>
              `${String(row.connectorId)}-${row.externalAccountId ?? ''}-${row.externalAccountScope ?? ''}`
            }
            rowHeight="auto"
            rowDividers
            showColumnHeaders
            disableHorizontalScroll
            loading={false}
            getRowClassName={() => '!cursor-default'}
            className={EMBEDDED_TABLE_CLASS_NAME}
          />
        </div>
      )}

      {Boolean(item.remediationTasks?.length) && (
        <section
          aria-labelledby={`governed-operations-${sectionId}`}
          className="space-y-2"
        >
          <div className="flex items-center justify-between gap-3 px-1">
            <div className="flex items-center gap-2 min-w-0">
              <Cpu className="size-3.5 shrink-0 text-secondary-color" />
              <h4 id={`governed-operations-${sectionId}`} className="text-xs font-normal text-primary-color">
                Operaciones gobernadas
              </h4>
            </div>
            <span className="text-xs text-secondary-color tabular-nums">{item.remediationTasks!.length}</span>
          </div>
          <div className="flex flex-col text-xs">
            {item.remediationTasks!.map((task, index) => (
              <div
                key={String(task.id)}
                className="relative flex items-center justify-between px-3 py-2.5 gap-2 flex-wrap hover:bg-muted/30 transition-colors"
              >
                <div className="flex items-center gap-2 flex-wrap">
                  <Link
                    className="text-sky-600 dark:text-sky-400 font-normal hover:text-sky-700 dark:hover:text-sky-300"
                    {...accessRemediationTaskNavigation(task.id)}
                  >
                    {formatRemediationOperation(task.remediationType)}
                  </Link>
                  {task.taskNumber && (
                    <span className="text-secondary-color font-mono text-[11px]">
                      (Tarea #{task.taskNumber})
                    </span>
                  )}
                  {Number(task.requiredApprovalCount ?? 0) > 0 && (
                    <span className="text-secondary-color">
                      Aprobaciones {Number(task.approvalCount ?? 0)}/{Number(task.requiredApprovalCount)}
                    </span>
                  )}
                </div>
                <div className="flex items-center gap-2">
                  <Pill variant="slate" size="xs">
                    {formatRemediationStatus(task.status)}
                  </Pill>
                </div>
                {index < item.remediationTasks!.length - 1 && (
                  <span
                    aria-hidden="true"
                    className="absolute inset-x-2.5 bottom-0 h-px bg-gradient-to-r from-transparent via-border-soft to-transparent"
                  />
                )}
              </div>
            ))}
          </div>
        </section>
      )}

      {accessList.length === 0 && connectorIdentities.length === 0 && !item.remediationTasks?.length && (
        <p className="px-1 py-2 text-xs text-secondary-color">
          Sin accesos, identidades ni operaciones registrados para esta aplicación.
        </p>
      )}

      {/* Botones de acción del conector */}
      {!readOnly && (onSynchronizeRecipient || onUnlinkRecipient) && (
        <div className="flex pb-3 items-center gap-2 flex-wrap pt-3 border-t border-soft">
          {onSynchronizeRecipient && (
            <Button
              type="button"
              variant="ghost"
              size="xs"
              disabled={disabled || busy || deletionPending || !accountActive || !applicationActive}
              onClick={() => onSynchronizeRecipient(item)}
            >
              Sincronizar acceso
            </Button>
          )}

          {onUnlinkRecipient && (
            <Button
              type="button"
              variant="ghost"
              size="xs"
              disabled={disabled || busy || deletionPending || governedWorkActive || (!applicationActive && !recipientRetiring)}
              onClick={() => onUnlinkRecipient(item)}
            >
              {recipientRetiring ? 'Revisar retiro' : 'Desvincular'}
            </Button>
          )}
        </div>
      )}
    </AccountMinimalAccordionItem>
  );
};
