import { resolveDisplayTimeZone } from '@/services/displayTimeZone';
import { formatUtcInSystemTimeZone } from '@/services/systemTimeZone';
import { formatCriticality } from '@/shared/ui/Pill/CriticidadIndicator';
import { Pill } from '@/shared/ui/Pill/Pill';
import { formatTechnicalAccessState, technicalAccessStateVariant } from '../../accounts/domain/personAccountRecipientTypes';
import { CERTIFIED_COMPARISON_LABELS, certifiedComparisonVariant } from '../../domain/personAccessCertification';
import { formatAccessAssignmentStatus, observedAccountsWithoutComparison, type AccessDetailType, type PersonAccessDetailItem } from './PersonAccessDetailDrawer';
import { hasOwnPhysicalPermissionTarget, hasOwnPhysicalTarget, PersonExpectedRoleTargets } from './PersonExpectedRoleTargets';

interface PersonAccessTooltipCardProps {
  item: PersonAccessDetailItem;
  type: AccessDetailType;
}

function formatDate(raw: string | null | undefined, timeZone: string) {
  return raw ? formatUtcInSystemTimeZone(raw, timeZone) : 'Fecha no registrada';
}

export function PersonAccessTooltipCard({ item, type }: PersonAccessTooltipCardProps) {
  const timeZone = resolveDisplayTimeZone();
  const isRole = type === 'role' || type === 'expected-role';
  const certifications = item.certifiedComparisons ?? [];
  const accountsWithoutComparison = observedAccountsWithoutComparison(item, type);

  return <div className="w-[340px] max-w-[85vw] max-h-[420px] overflow-y-auto sataxis-custom-scrollbar p-3 flex flex-col gap-2.5 bg-white text-primary-color">
    <div className="flex items-start justify-between gap-2">
      <div className="min-w-0">
        <div className="text-xs text-secondary-color">{isRole ? 'Rol Técnico' : 'Permiso Técnico'} · {type.startsWith('expected-') ? 'Esperado' : 'Observado'}</div>
        <div className="text-sm font-semibold break-words">{item.name}</div>
      </div>
      {item.configuredStatus && <Pill variant={/^(Active|Activo)$/i.test(item.configuredStatus) ? 'emerald' : 'slate'} size="xs">
        {formatAccessAssignmentStatus(item.configuredStatus)}
      </Pill>}
    </div>

    <dl className="grid grid-cols-[auto_1fr] gap-x-3 gap-y-1 text-xs">
      {item.code && <><dt className="text-secondary-color">Nombre técnico</dt><dd className="min-w-0 break-all font-mono">{item.code}</dd></>}
      {item.technicalPlatform && <><dt className="text-secondary-color">Plataforma</dt><dd>{item.technicalPlatform}</dd></>}
      {item.application && <><dt className="text-secondary-color">Aplicación</dt><dd>{item.application}</dd></>}
      {item.account && <><dt className="text-secondary-color">Cuenta</dt><dd>{item.account}</dd></>}
      {item.source && <><dt className="text-secondary-color">Origen</dt><dd>{item.source}</dd></>}
      {item.criticality && <><dt className="text-secondary-color">Criticidad</dt><dd>{formatCriticality(item.criticality)}</dd></>}
      {item.lastObservedAt && <><dt className="text-secondary-color">Observado</dt><dd>{formatDate(item.lastObservedAt, timeZone)}</dd></>}
      {type === 'expected-role' && <><dt className="text-secondary-color">Representación</dt><dd>{item.materializationMode === 'LogicalContainer' ? 'Contenedor lógico' : 'Acceso físico de plataforma'}</dd></>}
    </dl>

    {item.expectedOrigins && item.expectedOrigins.length > 0 && <div className="border-t border-soft pt-2 text-xs">
      <div className="font-medium mb-1">Orígenes esperados</div>
      {item.expectedOrigins.map((origin, index) => <div key={`${origin.sourceName}-${index}`} className="text-secondary-color">
        {origin.sourceName}{origin.reason ? ` · ${origin.reason}` : ''}
      </div>)}
    </div>}

    {type === 'expected-role' && <div className="border-t border-soft pt-2 text-xs">
      <div className="font-medium mb-1">Objetivos físicos que aporta</div>
      {!hasOwnPhysicalTarget(item) && <p className="text-secondary-color mb-2">El Rol no tiene estado físico propio para esta operación.</p>}
      <PersonExpectedRoleTargets item={item} />
    </div>}

    {type === 'expected-permission' && !hasOwnPhysicalPermissionTarget(item) && <div className="border-t border-soft pt-2 text-xs text-secondary-color">
      Capacidad derivada del modelo; esta operación no exige una fila física individual del Permiso.
      {item.currentAccountAccesses?.map(access => <div key={`${access.accountId}-${access.applicationName}-${access.connectorName}`} className="flex flex-wrap items-center gap-1.5 mt-1">
        <span>Observación adicional · {access.accountName} · {access.applicationName} · {access.connectorName}</span>
        <Pill variant={technicalAccessStateVariant(access)} size="xs">{formatTechnicalAccessState(access)}</Pill>
      </div>)}
    </div>}

    {type !== 'expected-role' && (type !== 'expected-permission' || hasOwnPhysicalPermissionTarget(item)) && <div className="border-t border-soft pt-2 text-xs">
      <div className="font-medium mb-1">Estado actual por Cuenta</div>
      {item.currentAccountAccesses?.map(access =>
        <div key={`${access.accountId}-${access.applicationName}-${access.connectorName}`} className="flex flex-wrap items-center gap-1.5 mb-1">
          <span className="text-secondary-color">{access.accountName} · {access.applicationName} · {access.connectorName}</span>
          <Pill variant={technicalAccessStateVariant(access)} size="xs">{formatTechnicalAccessState(access)}</Pill>
        </div>)}
      {accountsWithoutComparison.map(account => <div key={account.accountId} className="flex flex-wrap items-center gap-1.5 mb-1">
        <span className="text-secondary-color">{account.accountName}</span>
        <Pill variant="slate" size="xs">Acceso observado</Pill>
      </div>)}
      {accountsWithoutComparison.length > 0 && <span className="text-secondary-color">
        {item.currentAccountAccesses
          ? 'Observación guardada sin fila comparable de Cuenta receptora vinculada.'
          : 'Observación guardada; estado de Cuenta receptora todavía no disponible.'}
      </span>}
      {!item.currentAccountAccesses?.length && accountsWithoutComparison.length === 0 &&
        <span className="text-secondary-color">{item.currentAccountAccesses === undefined && type !== 'effective-permission'
          ? 'Estado actual todavía no disponible.'
          : type === 'effective-permission'
           ? 'Sin estado físico individual para este permiso heredado.'
          : 'Sin fila física comparable; no se infiere ausencia.'}</span>}
    </div>}

    <div className="border-t border-soft pt-2 text-xs">
      <div className="font-medium mb-1">Última certificación · resultado histórico</div>
      {certifications.length ? certifications.map((result, index) => <div key={`${result.accountId ?? 'sin-cuenta'}-${index}`} className="flex flex-wrap items-center gap-1.5 mb-1">
        {result.accountName && <span className="text-secondary-color">{result.accountName}</span>}
        <Pill variant={certifiedComparisonVariant(result.comparisonResult)} size="xs">
          {CERTIFIED_COMPARISON_LABELS[result.comparisonResult]}
        </Pill>
        <span className="text-secondary-color">{formatDate(result.evaluatedAt, timeZone)}</span>
      </div>) : <span className="text-secondary-color">{type === 'expected-role' && !hasOwnPhysicalTarget(item)
        ? 'Este Rol no se certifica como objetivo propio; revisar sus objetivos físicos.'
        : 'Sin resultado de certificación asociado.'}</span>}
    </div>
  </div>;
}
