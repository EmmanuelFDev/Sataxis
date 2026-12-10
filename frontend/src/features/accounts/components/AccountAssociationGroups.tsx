import type { AccountDetailViewProps } from './AccountDetailView';
import { AccountApplicationAccordionItem } from './AccountApplicationAccordionItem';
import { AccountMinimalAccordionItem } from './AccountMinimalAccordionItem';
import { associationAccessSummary, associationGroup, type RecipientAssociationGroup } from '../domain/recipientAssociationPresentation';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { AccountTargetAccordionItem } from './AccountTargetAccordionItem';

const groups: ReadonlyArray<{ key: RecipientAssociationGroup; label: string }> = [
  { key: 'Expected', label: 'Con acceso esperado' },
  { key: 'ObservedOnly', label: 'Acceso detectado sin esperado' },
  { key: 'Pending', label: 'Pendientes o preparados' },
  { key: 'Retained', label: 'Vínculos conservados sin acceso registrado' },
];

export function AccountAssociationGroups({ view, disabled, busy, readOnly, onSynchronizeRecipient, onUnlinkRecipient }: AccountDetailViewProps) {
  return <div className="space-y-4">
    <p className="text-xs text-secondary-color">Esperado: lo que la Cuenta debe tener según el modelo. Observado: lo registrado por consultas al Conector. Cada fila combina una Aplicación y un Conector. La observación de destinos registrados no acredita un inventario externo completo.</p>
    {groups.map(group => {
      const selected = view.items.filter(item => associationGroup(item) === group.key);
      const evidence = (view.associations ?? []).filter(item => !item.hasRecipient && item.group === group.key);
      const count = selected.length + evidence.length;
      if (count === 0) return null;
      const content = <>
        {selected.map(item => <AccountApplicationAccordionItem key={`${item.businessApplicationId}-${item.connectorId}`}
          item={item} technicalConnections={view.detail.technicalConnections} accountActive={view.detail.account.status === 'Active'}
          disabled={disabled} busy={busy} readOnly={readOnly} deletionPending={view.detail.account.deletionPending}
          onSynchronizeRecipient={onSynchronizeRecipient} onUnlinkRecipient={onUnlinkRecipient} />)}
        {evidence.map(item => <AccountMinimalAccordionItem key={`${item.businessApplicationId}-${item.connectorId}`}
          historyStateKey={`account:${item.accountId}:evidence:${item.businessApplicationId}:${item.connectorId}`}
          title={<CellTextStack primary={item.applicationName} secondary={`${item.connectorName} · Sin selección receptora`} />}>
          <p className="text-xs text-secondary-color">{associationAccessSummary(item)}. {item.reason}</p>
          <ul className="text-sm text-primary-color">{item.access.map(access => <li key={String(access.accessId)}>{access.name} · {access.accessType === 'TechnicalRole' ? 'Rol técnico' : 'Permiso técnico'} · Observado</li>)}</ul>
        </AccountMinimalAccordionItem>)}
      </>;
      return group.key === 'Retained'
        ? <AccountMinimalAccordionItem key={group.key} title={`${group.label} (${count} vínculos)`}
            historyStateKey={`account:${view.detail.account.id}:retained-links`}>
            <p className="text-xs text-secondary-color">Se conserva la Cuenta elegida como receptora; no representa acceso vigente.</p>{content}
          </AccountMinimalAccordionItem>
        : <section key={group.key} aria-label={group.label} className="space-y-2">
            <h3 className="text-xs text-secondary-color">{group.label} ({count} {count === 1 ? 'fila' : 'filas'})</h3>{content}
          </section>;
    })}
    {view.groups.some(group => group.targets.some(target => target.isCandidate)) && <section aria-label="Candidatos para preparar o seleccionar">
      <h3 className="text-xs text-secondary-color">Candidatos para preparar o seleccionar</h3>
      <p className="text-xs text-secondary-color">Estos destinos todavía no están asignados a esta Cuenta receptora.</p>
      {view.groups.flatMap(group => group.targets.filter(target => target.isCandidate).map(target =>
        <AccountTargetAccordionItem key={`${group.connectorId}-${target.id}`} group={group} target={target} />))}
    </section>}
  </div>;
}
