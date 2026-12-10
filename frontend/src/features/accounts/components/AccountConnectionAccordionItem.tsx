import { visibleEntityOperations } from '@/shared/governed-operations/governedEntityState';
import { GovernedOperationStatusCell } from '@/shared/ui/GovernedOperationStatusPill/GovernedOperationStatusCell';
import React from 'react';
import { CircleUserRound, Cpu, Layers } from 'lucide-react';
import { LinearPropertyRow } from '@/shared/ui/MinimalAccordion/MinimalAccordion';
import { Pill } from '@/shared/ui/Pill/Pill';
import { GovernedOperationStatusPill } from '@/shared/ui/GovernedOperationStatusPill';
import { DateCell } from '@/shared/ui/DateCell/DateCell';
import type { AccountTechnicalConnectionGovernedState } from '../api/accountContracts';
import {
  accountConnectionResolutionLabel,
  accountConnectionResolutionVariant,
  externalAccountIdTypeLabel,
} from '../domain/accountConnectionModel';
import { accountStatusLabel } from '../domain/accountModel';
import { AccountMinimalAccordionItem } from './AccountMinimalAccordionItem';

export interface AccountConnectionAccordionItemProps {
  connection: AccountTechnicalConnectionGovernedState;
  defaultOpen?: boolean;
}

export const AccountConnectionAccordionItem: React.FC<AccountConnectionAccordionItemProps> = ({
  connection,
  defaultOpen = false,
}) => {
  const externalId = connection.externalAccountId?.trim();
  const scope = connection.externalScope?.trim();
  const operations = visibleEntityOperations(connection);

  return (
    <AccountMinimalAccordionItem
      title={(
        <span className="flex min-w-0 flex-col gap-0.5 text-left">
          <span className="truncate text-xs font-normal text-primary-color">{connection.connectorName}</span>
          {connection.technicalConnectionCode && (
            <span className="truncate text-[11px] font-normal text-secondary-color">
              Código de conexión: {connection.technicalConnectionCode}
            </span>
          )}
        </span>
      )}
      icon={<Layers className="size-4 text-secondary-color" />}
      defaultOpen={defaultOpen}
      action={
        <div className="flex items-center gap-2 shrink-0 flex-wrap">
          <Pill
            variant="slate"
            glowColor={accountConnectionResolutionVariant(connection.resolutionStatus)}
            showIcon
            size="xs"
          >
            {accountConnectionResolutionLabel(connection.resolutionStatus)}
          </Pill>
          {connection.observedStatus && (
            <Pill
              variant="slate"
              glowColor={connection.observedStatus === 'Active' ? 'emerald' : 'slate'}
              showIcon
              size="xs"
            >
              {accountStatusLabel(connection.observedStatus)}
            </Pill>
          )}
          <GovernedOperationStatusCell operations={visibleEntityOperations(connection)} />
        </div>
      }
      contentClassName="space-y-4 pt-2"
    >
      <section aria-labelledby={`external-identity-${connection.technicalConnectionId}`} className="space-y-2">
        <div className="flex items-center gap-2 px-1">
          <CircleUserRound className="size-3.5 shrink-0 text-secondary-color" />
          <h4 id={`external-identity-${connection.technicalConnectionId}`} className="text-xs font-normal text-primary-color">
            Identidad externa en el Conector
          </h4>
        </div>
        <div className="flex flex-col px-2 text-xs gap-1.5">
          <LinearPropertyRow label="Identificador externo">
            <span className="font-mono text-primary-color">
              {externalId || 'Pendiente de resolver'}
            </span>
            {connection.externalAccountIdType && (
              <span className="text-secondary-color text-xs">
                [{externalAccountIdTypeLabel(connection.externalAccountIdType)}]
              </span>
            )}
          </LinearPropertyRow>

          {scope && (
            <LinearPropertyRow label="Ámbito / Dominio">
              <span className="font-mono text-secondary-color">{scope}</span>
            </LinearPropertyRow>
          )}

          {connection.observedAccountName && (
            <LinearPropertyRow label="Cuenta observada">
              <span className="text-primary-color font-normal">
                {connection.observedAccountName}
              </span>
            </LinearPropertyRow>
          )}

          {connection.source && (
            <LinearPropertyRow label="Origen">
              <span className="text-secondary-color">{connection.source}</span>
            </LinearPropertyRow>
          )}

          <LinearPropertyRow label="Última conciliación">
            <DateCell value={connection.lastReconciledAt} fallback="Pendiente" />
          </LinearPropertyRow>
        </div>
      </section>

      {operations.length > 0 && (
        <section
          aria-labelledby={`connection-operations-${connection.technicalConnectionId}`}
          className="space-y-2"
        >
          <div className="flex items-center justify-between gap-3 px-1">
            <div className="flex items-center gap-2 min-w-0">
              <Cpu className="size-3.5 shrink-0 text-secondary-color" />
              <h4 id={`connection-operations-${connection.technicalConnectionId}`} className="text-xs font-normal text-primary-color">
                Operaciones gobernadas
              </h4>
            </div>
            <span className="text-xs text-secondary-color tabular-nums">{operations.length}</span>
          </div>
          <div className="flex flex-wrap gap-2 px-2 pt-1">
            {operations.map(op => (
              <GovernedOperationStatusPill key={op.taskId} operation={op} />
            ))}
          </div>
        </section>
      )}
    </AccountMinimalAccordionItem>
  );
};
