import { Drawer, DrawerContent } from '@/components/ui/drawer';
import { AdaptiveGrid } from '@/shared/ui/AdaptiveGrid';
import { DetailHeader } from '@/shared/ui/DetailHeader';
import { KpiStrip } from '@/shared/ui/KpiStrip/KpiStrip';
import { LabelAccordion, LinearPropertyRow } from '@/shared/ui/LabelAccordion/LabelAccordion';
import { Pill } from '@/shared/ui/Pill/Pill';
import CriticidadIndicator from '@/shared/ui/Pill/CriticidadIndicator';
import { SplitDetailHeader } from '@/shared/ui/SplitLayout/SplitDetailHeader';
import { Tab } from '@/shared/ui/Tabs/Tabs';
import { DrawerTabs } from '@/shared/ui/Tabs/DrawerTabs';
import {
  Activity,
  AlertTriangle,
  AppWindow,
  Calendar,
  FileText,
  KeyRound,
  Server,
  UserRound,
} from 'lucide-react';
import { useEffect, useState } from 'react';
import { dateTime } from '../domain/campaignPresentation';
import { FINDING_CATEGORY_LABELS, type CertificationFindingRow } from '../domain/certificationFindings';

export interface CertificationFindingDetailDrawerProps {
  finding: CertificationFindingRow | null;
  ianaTimeZone: string;
  onClose: () => void;
}

function valueOrDash(value: string | null | undefined): string {
  return value?.trim() || '—';
}

export function CertificationFindingDetailDrawer({
  finding,
  ianaTimeZone,
  onClose,
}: CertificationFindingDetailDrawerProps) {
  const [maximized, setMaximized] = useState(false);

  useEffect(() => {
    setMaximized(false);
  }, [finding?.id]);

  if (!finding) return null;

  const identity = finding.personDisplayName || finding.accountName || 'Elemento sin identificar';
  const identityDetail = [finding.employeeNumber, finding.accountName, finding.applicationLabel]
    .filter(Boolean)
    .join(' · ');
  const statusGlow = finding.status === 'Open' ? 'warning' : 'success';

  return (
    <Drawer open onOpenChange={(open) => { if (!open) onClose(); }} swipeDirection="right">
      <DrawerContent
        style={{
          width: maximized ? 'calc(100vw - 1rem)' : '72rem',
          maxWidth: maximized ? 'calc(100vw - 1rem)' : '94vw',
        }}
        className="m-2 flex flex-col overflow-hidden rounded-2xl border border-soft bg-[#fffefe] p-0 shadow-2xl outline-none"
      >
        <SplitDetailHeader
          title={finding.deviationNumber || 'Detalle del desvío'}
          isDrawer
          isMaximized={maximized}
          layoutMode={maximized ? 'split' : 'drawer'}
          onToggleExpand={() => setMaximized(value => !value)}
          onClose={onClose}
        />

        <div className="flex min-h-0 flex-1 flex-col bg-background">
          <DetailHeader>
            <DetailHeader.Top>
              <DetailHeader.Identity>
                <DetailHeader.Avatar gradient="from-amber-400 via-orange-500 to-rose-500" />
                <DetailHeader.Headings>
                  <DetailHeader.Title>{finding.resultTitle}</DetailHeader.Title>
                  <DetailHeader.Subtitle>
                    <span>{identity}{identityDetail ? ` · ${identityDetail}` : ''}</span>
                  </DetailHeader.Subtitle>
                </DetailHeader.Headings>
              </DetailHeader.Identity>
            </DetailHeader.Top>

            <DetailHeader.Kpis>
              <KpiStrip
                gap="gap-2.5"
                items={[
                  {
                    id: 'finding-status',
                    icon: <Activity />,
                    label: 'Estado',
                    value: finding.statusLabel,
                    tooltipDescription: 'Estado actual del desvío en esta ejecución.',
                  },
                  {
                    id: 'finding-criticality',
                    icon: <AlertTriangle />,
                    label: 'Criticidad',
                    value: finding.criticalityLabel,
                    tooltipDescription: 'Criticidad asignada al hallazgo.',
                  },
                  {
                    id: 'finding-type',
                    icon: <KeyRound />,
                    label: 'Tipo',
                    value: FINDING_CATEGORY_LABELS[finding.category],
                    tooltipDescription: 'Clase de elemento afectado por el desvío.',
                  },
                  {
                    id: 'finding-due-date',
                    icon: <Calendar />,
                    label: 'Fecha límite',
                    value: dateTime(finding.dueDate || '', ianaTimeZone),
                    tooltipDescription: 'Fecha límite informada para resolver el desvío.',
                  },
                ]}
              />
            </DetailHeader.Kpis>
          </DetailHeader>

          <DrawerTabs
            defaultValue="summary"
            alwaysShowHeader
            ariaLabel="Detalle del desvío"
            className="min-h-0 flex-1"
            contentClassName="min-h-0 flex-1 overflow-hidden"
          >
            <Tab name="summary" label="Resumen" icon={FileText}>
              <div className="min-h-0 flex-1 overflow-y-auto sataxis-custom-scrollbar">
                <AdaptiveGrid
                  cols={{ base: 1, md: 2 }}
                  breakpoints={{ md: 660 }}
                  gap="gap-x-10 gap-y-6"
                  className="items-start"
                >
              <LabelAccordion title="Resultado del desvío" defaultOpen>
                <LinearPropertyRow label="Estado" icon={<Activity className="size-3.5" />}>
                  <Pill size="xs" variant="slate" glowColor={statusGlow} showIcon>{finding.statusLabel}</Pill>
                </LinearPropertyRow>
                <LinearPropertyRow label="Criticidad" icon={<AlertTriangle className="size-3.5" />}>
                  {finding.criticalityLabel === 'Sin criticidad'
                    ? <span>Sin criticidad</span>
                    : <CriticidadIndicator value={finding.severity} />}
                </LinearPropertyRow>
                <LinearPropertyRow label="Resultado" alignTop icon={<FileText className="size-3.5" />}>
                  <span className="whitespace-pre-wrap break-words font-medium">{finding.resultTitle}</span>
                </LinearPropertyRow>
                <LinearPropertyRow label="Detalle" alignTop icon={<FileText className="size-3.5" />}>
                  <span className="whitespace-pre-wrap break-words leading-relaxed">{valueOrDash(finding.explanation)}</span>
                </LinearPropertyRow>
                <LinearPropertyRow label="Recomendación" alignTop icon={<AlertTriangle className="size-3.5" />}>
                  <span className="whitespace-pre-wrap break-words leading-relaxed">{finding.recommendationLabel}</span>
                </LinearPropertyRow>
              </LabelAccordion>

              <LabelAccordion title="Identidad, Cuenta y acceso" defaultOpen>
                <LinearPropertyRow label="Identidad" icon={<UserRound className="size-3.5" />}>
                  <span>{valueOrDash(finding.personDisplayName)}</span>
                </LinearPropertyRow>
                <LinearPropertyRow label="Legajo" icon={<UserRound className="size-3.5" />}>
                  <span>{valueOrDash(finding.employeeNumber)}</span>
                </LinearPropertyRow>
                <LinearPropertyRow label="Cuenta" icon={<KeyRound className="size-3.5" />}>
                  <span>{valueOrDash(finding.accountName)}</span>
                </LinearPropertyRow>
                <LinearPropertyRow label="Acceso" alignTop icon={<KeyRound className="size-3.5" />}>
                  <span className="whitespace-pre-wrap break-words">{valueOrDash(finding.accessDisplayName)}</span>
                </LinearPropertyRow>
                <LinearPropertyRow label="Código" icon={<KeyRound className="size-3.5" />}>
                  <span className="break-all font-mono text-xs">{valueOrDash(finding.accessCode)}</span>
                </LinearPropertyRow>
              </LabelAccordion>

              <LabelAccordion title="Alcance técnico" defaultOpen>
                <LinearPropertyRow label="Plataforma" icon={<Server className="size-3.5" />}>
                  <span>{valueOrDash(finding.technicalPlatformName)}</span>
                </LinearPropertyRow>
                <LinearPropertyRow label="Aplicación" icon={<AppWindow className="size-3.5" />}>
                  <span>{finding.applicationLabel}</span>
                </LinearPropertyRow>
                <LinearPropertyRow label="Rol técnico" icon={<KeyRound className="size-3.5" />}>
                  <span>{valueOrDash(finding.roleName)}</span>
                </LinearPropertyRow>
                <LinearPropertyRow label="Permiso técnico" icon={<KeyRound className="size-3.5" />}>
                  <span>{valueOrDash(finding.permissionName)}</span>
                </LinearPropertyRow>
              </LabelAccordion>

              <LabelAccordion title="Trazabilidad" defaultOpen>
                <LinearPropertyRow label="Número de desvío" icon={<FileText className="size-3.5" />}>
                  <span className="break-all font-mono text-xs">{valueOrDash(finding.deviationNumber)}</span>
                </LinearPropertyRow>
                <LinearPropertyRow label="Fecha de creación" icon={<Calendar className="size-3.5" />}>
                  <span>{dateTime(finding.createdAt || '', ianaTimeZone)}</span>
                </LinearPropertyRow>
                <LinearPropertyRow label="Última modificación" icon={<Calendar className="size-3.5" />}>
                  <span>{dateTime(finding.updatedAt || '', ianaTimeZone)}</span>
                </LinearPropertyRow>
                <LinearPropertyRow label="Fecha límite" icon={<Calendar className="size-3.5" />}>
                  <span>{dateTime(finding.dueDate || '', ianaTimeZone)}</span>
                </LinearPropertyRow>
              </LabelAccordion>
                </AdaptiveGrid>
              </div>
            </Tab>
          </DrawerTabs>
        </div>
      </DrawerContent>
    </Drawer>
  );
}
