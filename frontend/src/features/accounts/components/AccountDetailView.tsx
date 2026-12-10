import { SHOW_ORPHAN_REFERENCES } from '@/shared/constants/orphanPresentation';
import { StatusIndicatorPill } from '@/components/PriorityPill';
import { AdaptiveGrid } from '@/shared/ui/AdaptiveGrid';
import { DateCell } from '@/shared/ui/DateCell/DateCell';
import { DetailHeader } from '@/shared/ui/DetailHeader';
import { EmptyState } from '@/shared/ui/EmptyState';
import { InlineCallout } from '@/shared/ui/InlineCallout';
import {
  LabelAccordion,
  LinearPropertyRow,
} from '@/shared/ui/LabelAccordion/LabelAccordion';
import { Pill } from '@/shared/ui/Pill/Pill';
import { Tab } from '@/shared/ui/Tabs/Tabs';
import { DrawerTabs } from '@/shared/ui/Tabs/DrawerTabs';
import {
  Box,
  Calendar,
  CalendarClock,
  CircleUserRound,
  Clock,
  Cpu,
  ExternalLink,
  FileText,
  Hash,
  KeyRound,
  Layers,
  Monitor,
  ShieldAlert,
  ShieldCheck,
  UserRound,
} from 'lucide-react';
import { Link } from 'react-router-dom';
import { useHistoryEntryViewState } from '@/shared/hooks/useHistoryEntryViewState';
import type { AccountViewDetail } from '../api/accountContracts';
import {
  accountPlatformLabel,
  accountStatusLabel,
  accountTypeLabel,
} from '../domain/accountModel';
import { AccountAssociationGroups } from './AccountAssociationGroups';
import type {
  PersonAccountRecipientItem,
} from '@/features/persons/accounts/domain/personAccountRecipientTypes';
import { AccountDetailStats } from './AccountDetailStats';
import { AccountTargetAccordionItem } from './AccountTargetAccordionItem';
import { AccountExternalIdentitiesTab } from './AccountExternalIdentitiesTab';
import { AccountPrivilegePill } from './AccountPrivilegePill';
import { OperationalAlerts } from '@/shared/ui/OperationalAlerts';

export interface AccountDetailViewProps {
  view: AccountViewDetail;
  readOnly?: boolean;
  disabled?: boolean;
  busy?: boolean;
  defaultTab?: 'resumen' | 'accesos' | 'identidades-externas';
  onClose?: () => void;
  className?: string;
  onSynchronizeRecipient?: (item: PersonAccountRecipientItem) => void;
  onUnlinkRecipient?: (item: PersonAccountRecipientItem) => void;
}

const RESUMEN_COLS = { base: 1, md: 2 };
const RESUMEN_BREAKPOINTS = { md: 660 };
type AccountDetailTab = 'resumen' | 'accesos' | 'identidades-externas';
type StoredAccountDetailTab = AccountDetailTab | 'tareas-pendientes';

export function AccountDetailView({
  view,
  readOnly = false,
  disabled = false,
  busy = false,
  defaultTab = 'resumen',
  className = '',
  onSynchronizeRecipient,
  onUnlinkRecipient,
}: AccountDetailViewProps) {
  const [storedActiveTab, setActiveTab] = useHistoryEntryViewState<StoredAccountDetailTab>(
    `account:${view.detail.account.id}:tab`,
    defaultTab,
  );
  const activeTab: AccountDetailTab = storedActiveTab === 'tareas-pendientes'
    ? 'resumen'
    : storedActiveTab;

  const account = view.detail.account;
  const technicalConnections = view.detail.technicalConnections;
  const items = view.items;
  const groups = view.groups;
  const platformName = account?.technicalPlatformName || (account ? accountPlatformLabel(account) : '');

  return (
    <div className={`flex flex-col h-full bg-background ${className}`}>
      {/* Header con squircle de sólo gradiente, sin llave ni píldoras en el título */}
      <DetailHeader>
        <DetailHeader.Top>
          <DetailHeader.Identity>
            <DetailHeader.Avatar
              gradient="from-blue-600 via-indigo-600 to-violet-600"
            />
            <DetailHeader.Headings>
              <DetailHeader.Title>
                <span>{account.username}</span>
              </DetailHeader.Title>
              <DetailHeader.Subtitle>
                <span>{platformName}</span>
                <span>·</span>
                <span>{account.domain || 'Sin dominio'}</span>
                {account.personName && (
                  <>
                    <span>·</span>
                    <span>{account.personName}</span>
                    {account.personEmployeeNumber && (
                      <span className="text-placeholder-color">({account.personEmployeeNumber})</span>
                    )}
                  </>
                )}
              </DetailHeader.Subtitle>
            </DetailHeader.Headings>
          </DetailHeader.Identity>
        </DetailHeader.Top>

        {/* KPIs compactos con bordes e iconos */}
        <DetailHeader.Kpis>
          <AccountDetailStats
            account={account}
            items={items}
            associations={view.associations}
            expectedCalculationAvailable={view.expectedCalculationAvailable}
            connectionCount={technicalConnections.length}
            bordered
            showIcons
          />
        </DetailHeader.Kpis>
      </DetailHeader>

      {/* Tabs funcionales del drawer */}
      <div className="flex min-h-0 flex-1 flex-col overflow-hidden px-0">
        <DrawerTabs
          resetOnOpen={false}
          className="mx-[0px] mb-0 "
          tabClassName='mb-0'
          contentClassName='m-0'
          value={activeTab}
          onValueChange={(val) => setActiveTab(val as typeof activeTab)}
        >
          {/* Tab 1: Resumen */}
          <Tab
            name="resumen"
            label="Resumen"
          >
            <div className="space-y-5">
              {(account.ownershipChangePending || account.deletionPending) && (
                <div className="space-y-2">
                  {account.ownershipChangePending && (
                    <InlineCallout tone="warning" size="sm">
                      <strong>Cambio de titularidad pendiente</strong>
                      {account.ownershipChangeTaskId ? ` · Tarea ${account.ownershipChangeTaskId}` : ''}.
                      La Cuenta conserva su titular actual hasta que el Worker aplique la solicitud.
                    </InlineCallout>
                  )}
                  {account.deletionPending && (
                    <InlineCallout tone="danger" size="sm">
                      <strong>Eliminación pendiente de aplicación</strong>
                      {account.deletionTaskId ? ` · Tarea ${account.deletionTaskId}` : ''}.
                    </InlineCallout>
                  )}
                </div>
              )}
              <AdaptiveGrid
                cols={RESUMEN_COLS}
                breakpoints={RESUMEN_BREAKPOINTS}
                gap="gap-x-10 gap-y-6"
                className="items-start"
              >
                {/* Columna Izquierda: Datos de la cuenta (incluye estados y píldoras del modelo) */}
                <div className="space-y-6">
                  <LabelAccordion
                    title="Datos de la cuenta"
                    defaultOpen
                  >
                    <LinearPropertyRow
                      label="Nombre de cuenta"
                      tooltip="Nombre de usuario o identificador de inicio de sesión de la cuenta."
                      icon={<KeyRound className="w-3.5 h-3.5" />}
                    >
                      <span>{account.username}</span>
                    </LinearPropertyRow>

                    <LinearPropertyRow
                      label="Plataforma técnica"
                      tooltip="Plataforma tecnológica en la que reside la cuenta."
                      icon={<Monitor className="w-3.5 h-3.5" />}
                    >
                      <span className="truncate" title={platformName ?? ''}>{platformName}</span>
                    </LinearPropertyRow>

                    <LinearPropertyRow
                      label="Dominio / ámbito"
                      tooltip="Dominio de Active Directory o ámbito de directorio."
                      icon={<Layers className="w-3.5 h-3.5" />}
                    >
                      <span>{account.domain || 'Sin dominio'}</span>
                    </LinearPropertyRow>

                    <LinearPropertyRow
                      label="Tipo de cuenta"
                      tooltip="Tipo o rol de la cuenta en el sistema."
                      icon={<Hash className="w-3.5 h-3.5" />}
                    >
                      <span>{accountTypeLabel(account.accountType)}</span>
                    </LinearPropertyRow>

                    <LinearPropertyRow
                      label="Estado"
                      tooltip="Estado administrativo de la cuenta."
                      icon={<ShieldCheck className="w-3.5 h-3.5" />}
                    >
                      <StatusIndicatorPill value={accountStatusLabel(account.status)} minimal={false} />
                    </LinearPropertyRow>

                    <LinearPropertyRow
                      label="Cuenta privilegiada"
                      tooltip="Indica si la cuenta cuenta con permisos elevados de administración."
                      icon={<ShieldAlert className="w-3.5 h-3.5" />}
                    >
                      <AccountPrivilegePill isPrivileged={account.isPrivileged} />
                    </LinearPropertyRow>

                    <LinearPropertyRow
                      label="Cuenta técnica"
                      tooltip="Indica si es una cuenta de servicio, sistema o proceso."
                      icon={<Cpu className="w-3.5 h-3.5" />}
                    >
                      {account.isTechnical ? (
                        <Pill variant="slate" size="xs">Sí (Técnica)</Pill>
                      ) : (
                        <Pill>No</Pill>
                      )}
                    </LinearPropertyRow>

                    {SHOW_ORPHAN_REFERENCES && <LinearPropertyRow
                      label="Cuenta huérfana"
                      tooltip="Indica si la cuenta carece de identidad titular asignada."
                      icon={<CircleUserRound className="w-3.5 h-3.5" />}
                    >
                      {account.isOrphan ? (
                        <Pill variant="rose" size="xs">Sí </Pill>
                      ) : (
                        <Pill>No</Pill>
                      )}
                    </LinearPropertyRow>}

                    {account.deletionPending && (
                      <LinearPropertyRow
                        label="Baja de cuenta"
                        tooltip="Estado de la solicitud de eliminación de la cuenta."
                        icon={<ShieldAlert className="w-3.5 h-3.5" />}
                      >
                        <Pill variant="rose" size="xs">Eliminación pendiente</Pill>
                      </LinearPropertyRow>
                    )}

                    <LinearPropertyRow
                      label="Observaciones"
                      tooltip="Notas u observaciones registradas."
                      icon={<FileText className="w-3.5 h-3.5" />}
                      alignTop
                    >
                      <span className="whitespace-pre-wrap">{account.notes || 'Sin observaciones'}</span>
                    </LinearPropertyRow>
                  </LabelAccordion>
                </div>

                {/* Columna Derecha: Persona vinculada & Auditoría */}
                <div className="space-y-6">
                  <LabelAccordion
                    title="Identidad vinculada"
                    defaultOpen
                  >
                    <LinearPropertyRow
                      label="Identidad titular"
                      tooltip="Identidad física vinculada a esta cuenta."
                      icon={<UserRound className="w-3.5 h-3.5" />}
                    >
                      {account.personId ? (
                        <Link
                          to="/persons"
                          state={{ personId: String(account.personId), mode: 'view' }}
                          className="text-blue-600 hover:underline font-medium inline-flex items-center gap-1 group/personLink"
                          title={`Ir a la ficha de ${account.personName || 'Identidad'}`}
                        >
                          <span>{account.personName || 'Ir a Identidad'}</span>
                          <ExternalLink className="size-3 text-secondary-color group-hover/personLink:text-blue-600" />
                        </Link>
                      ) : account.personName ? (
                        <span className="font-medium text-primary-color">{account.personName}</span>
                      ) : (
                        <span>{view.hasPerson === false ? 'Sin Identidad asociada' : 'Sin asociar'}</span>
                      )}
                    </LinearPropertyRow>

                    <LinearPropertyRow
                      label="Legajo"
                      tooltip="Número de legajo de la identidad titular."
                      icon={<FileText className="w-3.5 h-3.5" />}
                    >
                      <span>{account.personEmployeeNumber || 'Sin dato'}</span>
                    </LinearPropertyRow>

                    <LinearPropertyRow
                      label="Titularidad"
                      tooltip="Estado de la titularidad de la cuenta."
                      icon={<Clock className="w-3.5 h-3.5" />}
                    >
                      {account.ownershipChangePending ? (
                        <Pill variant="amber" size="xs">Cambio de titularidad pendiente</Pill>
                      ) : (
                        <span>Confirmada</span>
                      )}
                    </LinearPropertyRow>
                  </LabelAccordion>

                  <LabelAccordion
                    title="Fechas y auditoría"
                    defaultOpen
                  >
                    <LinearPropertyRow
                      label="Último login"
                      tooltip="Última fecha y hora en que la cuenta inició sesión."
                      icon={<Clock className="w-3.5 h-3.5" />}
                    >
                      <DateCell value={account.lastLoginAt} fallback="Sin registro" />
                    </LinearPropertyRow>

                    <LinearPropertyRow
                      label="Creación en plataforma"
                      tooltip="Fecha de creación registrada en la plataforma tecnológica de origen."
                      icon={<Calendar className="w-3.5 h-3.5" />}
                    >
                      <DateCell value={account.createdOnPlatformAt} fallback="No registrada" />
                    </LinearPropertyRow>

                    <LinearPropertyRow
                      label="Fecha de vencimiento"
                      tooltip="Fecha límite de vigencia de la cuenta."
                      icon={<CalendarClock className="w-3.5 h-3.5" />}
                    >
                      <DateCell value={account.expiresAt} fallback="Sin vencimiento" />
                    </LinearPropertyRow>

                    <LinearPropertyRow
                      label="Alta en sistema"
                      tooltip="Fecha en que se registró la cuenta en SATAxis."
                      icon={<Calendar className="w-3.5 h-3.5" />}
                    >
                      <DateCell value={account.createdAt} fallback="-" />
                    </LinearPropertyRow>

                    <LinearPropertyRow
                      label="Última actualización"
                      tooltip="Fecha de última actualización del registro."
                      icon={<Clock className="w-3.5 h-3.5" />}
                    >
                      <DateCell value={account.updatedAt} fallback="-" />
                    </LinearPropertyRow>
                  </LabelAccordion>
                </div>
              </AdaptiveGrid>
              <OperationalAlerts
                governedOperations={account.governedOperations}
                pendingOperations={account.pendingOperations}
                initialRelatedVisibleCount={2}
              />
            </div>
          </Tab>

          {/* La consolidación operativa se presenta en Resumen. El tab separado queda retirado
              mientras se valida este patrón para evitar dos superficies con las mismas tareas. */}

          {/* Aplicaciones y accesos */}
          <Tab
            name="accesos"
            label="Aplicaciones y accesos"
          >
            <div className="space-y-5">
              {/* Cada aplicación actúa como fila agrupadora de sus listados internos. */}
              {items.length > 0 || (view.associations?.length ?? 0) > 0 ? (
                <AccountAssociationGroups view={view} disabled={disabled} busy={busy} readOnly={readOnly}
                  onSynchronizeRecipient={onSynchronizeRecipient} onUnlinkRecipient={onUnlinkRecipient} />
              ) : groups.length > 0 ? (
                <div className="space-y-3">
                  <div className="flex items-center justify-between pb-1">
                    <span className="text-xs font-normal text-secondary-color uppercase tracking-wider">
                      Aplicaciones vinculadas
                    </span>
                  </div>
                  <div className="space-y-0">
                    {groups.flatMap((group) =>
                      group.targets.map((target) => (
                        <AccountTargetAccordionItem
                          key={`${group.connectorId}-${target.id}`}
                          group={group}
                          target={target}
                        />
                      ))
                    )}
                  </div>
                </div>
              ) : (
                <EmptyState
                  size="md"
                  icon={<Box className="size-8 stroke-1" />}
                  title="Sin aplicaciones ni accesos vinculados"
                  description={
                    !view.hasPerson
                      ? 'La Cuenta no tiene una Identidad asociada. La proyección de Aplicaciones no aplica; sus identificadores técnicos están en Identidades externas.'
                      : 'No se registran aplicaciones vinculadas a esta cuenta en SATAxis.'
                  }
                />
              )}

            </div>
          </Tab>
          <Tab name="identidades-externas" label="Identidades externas">
            <div>
              <AccountExternalIdentitiesTab connections={technicalConnections} />
            </div>
          </Tab>
        </DrawerTabs>
      </div>
    </div>
  );
}

export default AccountDetailView;
