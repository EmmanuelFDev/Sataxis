import type {
  PersonAccountItem,
  PersonAccountRecipientItem,
} from '@/features/persons/accounts/domain/personAccountRecipientTypes';
import { KpiCountValue, KpiStrip, type KpiMetricItem } from '@/shared/ui/KpiStrip';
import { Box, CircleUserRound, Layers } from 'lucide-react';
import { useMemo } from 'react';
import type { Account } from '../api/accountContracts';
import { accountPlatformLabel, accountTypeLabel } from '../domain/accountModel';
import { summarizeAccountAssociations } from '../domain/accountAssociationSummary';

export interface AccountDetailStatsProps {
  expectedCalculationAvailable?: boolean | null;
  associations?: import('../domain/recipientAssociationPresentation').RecipientAssociationPresentation[];
  account: Account | PersonAccountItem;
  items: PersonAccountRecipientItem[];
  connectionCount: number;
  bordered?: boolean;
  showIcons?: boolean;
  className?: string;
}

export function AccountDetailStats({
  account,
  items,
  associations,
  expectedCalculationAvailable,
  connectionCount,
  bordered = true,
  showIcons = true,
  className = '',
}: AccountDetailStatsProps) {
  const platformName = ('technicalPlatformName' in account && account.technicalPlatformName)
    ? account.technicalPlatformName
    : ('technicalPlatform' in account && account.technicalPlatform)
      ? account.technicalPlatform
      : accountPlatformLabel(account);
  const summary = summarizeAccountAssociations(items, associations, expectedCalculationAvailable);
  const appCount = summary.expectedApplicationCount;
  const presentsApplications = Boolean(account.personId);

  const kpis = useMemo<KpiMetricItem[]>(() => {
    return [
      /*    {
           id: 'platform',
           icon: showIcons ? <Monitor className="size-3 text-secondary-color" /> : undefined,
           label: 'PLATAFORMA',
           value: (
             <span className="truncate max-w-[140px] block" title={platformName ?? ''}>
               {platformName ?? 'SIN NOMBRE'}
             </span>
           ),
           tooltip: 'Plataforma tecnológica en la que reside la cuenta.',
         }, */
      {
        id: 'type',
        icon: showIcons ? <Layers className="size-3 text-secondary-color" /> : undefined,
        label: 'TIPO DE CUENTA',
        value: accountTypeLabel(account.accountType),
        tooltip: 'Clasificación funcional de la cuenta.',
      },
      {
        id: 'person',
        icon: showIcons ? <CircleUserRound className="size-3 text-secondary-color" /> : undefined,
        label: 'TITULAR',
        value: (
          <span className="truncate max-w-[150px] block" title={account.personName || 'Sin asociar'}>
            {account.personName || 'Sin asociar'}
          </span>
        ),
        tooltip: 'Identidad física asignada como titular de la cuenta.',
      },
      {
        id: 'applications',
        icon: showIcons ? <Box className="size-3 text-secondary-color" /> : undefined,
        label: presentsApplications ? 'ACCESO ESPERADO' : 'CONEXIONES',
        value: presentsApplications
          ? appCount == null ? 'Sin calcular' : <KpiCountValue count={appCount} copy={{ zero: 'aplicaciones', singular: 'aplicación', plural: 'aplicaciones' }} />
          : <KpiCountValue count={connectionCount} copy={{ zero: 'conexiones', singular: 'conexión', plural: 'conexiones' }} />,
        tooltip:
          presentsApplications
            ? 'Aplicaciones únicas con acceso esperado para esta Cuenta. Conservar un vínculo vacío no suma acceso esperado.'
            : 'Cantidad de conexiones técnicas activas registradas.',
      },
      ...(summary.observedOnlyApplicationCount > 0 ? [{
        id: 'observedOnly', label: 'CON ACCESO DETECTADO SIN ESPERADO', value: summary.observedOnlyApplicationCount,
        tooltip: 'Aplicaciones únicas con presencia observada sin acceso esperado. No sumar con las aplicaciones esperadas.'
      }] : []),
      ...(summary.retainedLinkCount > 0 ? [{
        id: 'retainedLinks', label: 'VÍNCULOS CONSERVADOS', value: summary.retainedLinkCount,
        tooltip: 'Parejas Aplicación–Conector conservadas sin acceso registrado vigente. No es una cantidad de Aplicaciones.'
      }] : []),
    ];
  }, [account, platformName, appCount, connectionCount, presentsApplications, showIcons, summary.observedOnlyApplicationCount, summary.retainedLinkCount]);

  return (
    <KpiStrip
      bordered={bordered}
      gap="gap-2.5 sm:gap-3"
      className={className}
      items={kpis}
    />
  );
}
