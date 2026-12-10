import { Pill } from '@/shared/ui/Pill/Pill';
import { formatTechnicalAccessState, technicalAccessStateVariant } from '../../accounts/domain/personAccountRecipientTypes';
import { CERTIFIED_COMPARISON_LABELS, certifiedComparisonVariant } from '../../domain/personAccessCertification';
import type { PersonAccessDetailItem } from './PersonAccessDetailDrawer';

export function hasOwnPhysicalTarget(item: PersonAccessDetailItem): boolean {
  return item.physicalTargets?.some(target => target.accessType === 'TechnicalRole' && target.id === item.id) ?? false;
}

export function hasOwnPhysicalPermissionTarget(item: PersonAccessDetailItem): boolean {
  return item.physicalTargets?.some(target => target.accessType === 'TechnicalPermission' && target.id === item.id) ?? false;
}

export function PersonExpectedRoleTargets({ item }: { item: PersonAccessDetailItem }) {
  const targets = item.physicalTargets ?? [];
  if (targets.length === 0) {
    return <span className="text-secondary-color">Este Rol no aporta objetivos físicos propios en esta operación; puede aportar capacidades al modelo.</span>;
  }

  return <div className="flex flex-col gap-2">
    {targets.map(target => <div key={`${target.accessType}-${target.id}`} className="flex flex-col gap-1 border-b border-soft pb-2 last:border-0 last:pb-0">
      <span className="font-medium text-primary-color">
        {target.accessType === 'TechnicalRole' ? 'Rol físico' : 'Permiso físico'}: {target.name}
      </span>
      {target.currentAccountAccesses === undefined
        ? <span className="text-secondary-color">Estado por Cuenta todavía no disponible.</span>
        : target.currentAccountAccesses.length === 0
          ? <span className="text-secondary-color">Sin fila comparable en una Cuenta receptora; no se infiere ausencia.</span>
          : target.currentAccountAccesses.map(access => <div key={`${access.accountId}-${access.applicationName}-${access.connectorName}`} className="flex flex-wrap items-center gap-1.5 text-secondary-color">
            <span>{access.accountName || 'Cuenta'} · {access.applicationName} · {access.connectorName}</span>
            <Pill variant={technicalAccessStateVariant(access)} size="xs">{formatTechnicalAccessState(access)}</Pill>
          </div>)}
      {target.certifiedComparisons?.map((result, index) => <div key={`${result.accountId ?? 'sin-cuenta'}-${index}`} className="flex flex-wrap items-center gap-1.5 text-secondary-color">
        <span>Certificación histórica{result.accountName ? ` · ${result.accountName}` : ''}</span>
        <Pill variant={certifiedComparisonVariant(result.comparisonResult)} size="xs">
          {CERTIFIED_COMPARISON_LABELS[result.comparisonResult]}
        </Pill>
      </div>)}
    </div>)}
  </div>;
}
