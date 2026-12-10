import React from 'react';
import { KeyRound } from 'lucide-react';
import { AccountMinimalAccordionItem } from './AccountMinimalAccordionItem';
import type { AccountViewApplication, AccountViewConnectorGroup } from '../api/accountContracts';

export interface AccountTargetAccordionItemProps {
  group: AccountViewConnectorGroup;
  target: AccountViewApplication;
  defaultOpen?: boolean;
}

export const AccountTargetAccordionItem: React.FC<AccountTargetAccordionItemProps> = ({
  group,
  target,
  defaultOpen = false,
}) => {
  return (
    <AccountMinimalAccordionItem
      title={(
        <span className="flex min-w-0 flex-col gap-0.5 text-left">
          <span className="truncate text-xs font-semibold text-primary-color">{target.applicationName}</span>
          <span className="truncate text-[11px] font-normal text-secondary-color">
            {group.connectorName}{group.connectorCode ? ` (${group.connectorCode})` : ''}
          </span>
        </span>
      )}
      defaultOpen={defaultOpen}
      action={
        <span className="text-xs text-secondary-color tabular-nums">
          {target.accessNames.length} {target.isCandidate ? 'candidatos' : 'elementos registrados'}
        </span>
      }
      contentClassName="pt-2"
    >
      <section aria-labelledby={`assigned-access-${target.id}`} className="space-y-2">
        <div className="flex items-center justify-between gap-3 px-1">
          <div className="flex items-center gap-2 min-w-0">
            <KeyRound className="size-3.5 shrink-0 text-secondary-color" />
            <h4 id={`assigned-access-${target.id}`} className="text-xs font-normal text-primary-color">
              {target.isCandidate ? 'Candidatos para preparar o seleccionar' : 'Destinos de acceso registrados'}
            </h4>
          </div>
          <span className="text-xs text-secondary-color tabular-nums">{target.accessNames.length}</span>
        </div>
        {target.accessNames.length > 0 ? (
          <div className="flex flex-col">
            {target.accessNames.map((name, index) => (
              <div key={`${name}-${index}`} className="relative px-3 py-2.5 text-sm font-normal text-primary-color">
                {name}
                {index < target.accessNames.length - 1 && (
                  <span
                    aria-hidden="true"
                    className="absolute inset-x-2.5 bottom-0 h-px bg-gradient-to-r from-transparent via-border-soft to-transparent"
                  />
                )}
              </div>
            ))}
          </div>
        ) : (
          <p className="px-1 py-2 text-xs text-secondary-color">
            Sin accesos registrados en esta aplicación.
          </p>
        )}
      </section>
    </AccountMinimalAccordionItem>
  );
};
