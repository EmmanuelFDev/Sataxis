import { Button } from '@/components/ui/button';
import { Drawer, DrawerClose, DrawerContent } from '@/components/ui/drawer';
import { cn } from '@/lib/utils';
import { useDisplayTimeZone } from '@/services/displayTimeZone';
import { formatUtcInSystemTimeZone } from '@/services/systemTimeZone';
import type { EntityId } from '@/shared/entityId';
import { DetailHeader } from '@/shared/ui/DetailHeader';
import { KpiStrip, type KpiMetricItem } from '@/shared/ui/KpiStrip/KpiStrip';
import { formatCriticality } from '@/shared/ui/Pill/CriticidadIndicator';
import { Pill } from '@/shared/ui/Pill/Pill';
import { SplitDetailHeader } from '@/shared/ui/SplitLayout/SplitDetailHeader';
import { AlertCircle, AlertTriangle, Calendar, MonitorCog, UserRound } from 'lucide-react';
import { useState } from 'react';
import type { PersonCertifiedAccessResult, PersonExpectedPhysicalTarget } from '../../api/personAccessRepository';
import { formatTechnicalAccessState, technicalAccessStateVariant } from '../../accounts/domain/personAccountRecipientTypes';
import { hasOwnPhysicalPermissionTarget, hasOwnPhysicalTarget, PersonExpectedRoleTargets } from './PersonExpectedRoleTargets';

export type AccessDetailType = 'role' | 'direct-permission' | 'effective-permission' | 'expected-role' | 'expected-permission';

export interface PersonCurrentAccountAccess {
  accountId: EntityId;
  accountName: string;
  applicationName: string;
  connectorName: string;
  classification: string;
}

export interface PersonObservedAccount {
  accountId: EntityId;
  accountName: string;
}

export interface PersonPhysicalTargetDetail extends PersonExpectedPhysicalTarget {
  currentAccountAccesses?: PersonCurrentAccountAccess[];
  certifiedComparisons?: PersonCertifiedAccessResult[];
}

export interface PersonAccessDetailItem {
  id?: EntityId;
  technicalRoleId?: EntityId;
  technicalPermissionId?: EntityId;
  accountId?: EntityId;
  name: string;
  code?: string | null;
  status?: string | null;
  configuredStatus?: string | null;
  source?: string | null;
  account?: string | null;
  technicalPlatform?: string | null;
  application?: string | null;
  criticality?: string | null;
  isCritical?: boolean;
  assignedAt?: string | null;
  grantedAt?: string | null;
  lastObservedAt?: string | null;
  lastVerifiedAt?: string | null;
  observed?: boolean;
  materializationMode?: 'LogicalContainer' | 'PlatformEntitlement' | null;
  physicalTargets?: PersonPhysicalTargetDetail[];
  expectedOrigins?: Array<{ sourceName: string; reason: string }>;
  certifiedComparisons?: PersonCertifiedAccessResult[];
  currentAccountAccesses?: PersonCurrentAccountAccess[];
  observedAccounts?: PersonObservedAccount[];
}

export function observedAccountsWithoutComparison(item: PersonAccessDetailItem, type: AccessDetailType): PersonObservedAccount[] {
  if (type === 'expected-role' || type === 'expected-permission') return [];
  return (item.observedAccounts ?? []).filter(account =>
    !item.currentAccountAccesses?.some(access => access.accountId === account.accountId));
}

export interface PersonAccessDetailDrawerProps {
  open: boolean;
  onClose: () => void;
  item: PersonAccessDetailItem | null;
  type: AccessDetailType;
}

function formatNullableDate(raw: string | null | undefined, timeZone: string) {
  if (!raw) return 'No registrada';
  return formatUtcInSystemTimeZone(raw, timeZone);
}

export const ACCESS_ASSIGNMENT_STATUS_LABELS: Record<string, string> = {
  Active: 'Activo',
  Inactive: 'Inactivo',
  Present: 'Presente',
  Absent: 'Ausente',
  Effective: 'Efectivo',
};

export function formatAccessAssignmentStatus(status?: string | null): string {
  if (!status) return '';
  return ACCESS_ASSIGNMENT_STATUS_LABELS[status] ?? status;
}

export function PersonAccessDetailDrawer({
  open,
  onClose,
  item,
  type,
}: PersonAccessDetailDrawerProps) {
  const displayTimeZone = useDisplayTimeZone();
  const [isMaximized, setIsMaximized] = useState(false);

  if (!item) return null;

  const accountsWithoutComparison = observedAccountsWithoutComparison(item, type);

  const title = item.name || 'Detalle de Acceso';
  const code = item.code ?? '';
  const isCritical = Boolean(item.isCritical || item.criticality === 'Critical');

  const subtitleText =
    type === 'role'
      ? 'Detalle del Rol Técnico observado en una Cuenta de la Identidad.'
      : type === 'direct-permission'
        ? 'Detalle del Permiso Técnico observado de forma directa en una Cuenta.'
        : type === 'effective-permission'
          ? 'Detalle del Permiso Técnico observado directamente o por un Rol Técnico.'
          : type === 'expected-role'
            ? 'Rol esperado por el modelo. Sus objetivos físicos se muestran por separado.'
            : 'Acceso esperado por el modelo. No acredita que esté aplicado en una Cuenta.';

  const accessTypeLabel =
    type === 'role'
      ? 'Rol técnico observado'
      : type === 'direct-permission'
        ? 'Permiso técnico directo'
        : type === 'effective-permission'
          ? 'Permiso técnico efectivo'
          : type === 'expected-role'
            ? 'Rol técnico esperado'
            : 'Permiso técnico esperado';

  const status = item.configuredStatus ?? item.status;
  const kpis: KpiMetricItem[] = [
    {
      id: 'status',
      label: 'ESTADO',
      icon: <AlertCircle className="size-3" />,
      value: formatAccessAssignmentStatus(status) || 'Sin estado',
      tooltipTitle: 'Estado del acceso',
    },
    {
      id: 'criticality',
      label: 'CRITICIDAD',
      icon: <AlertTriangle className={cn('size-3', isCritical && 'text-rose-500')} />,
      value: item.criticality ? formatCriticality(item.criticality) : isCritical ? 'Crítica' : 'No informada',
      tooltipTitle: 'Criticidad configurada',
    },
    {
      id: 'account',
      label: 'CUENTA',
      icon: <UserRound className="size-3" />,
      value: item.account || 'No vinculada',
      tooltipTitle: 'Cuenta asociada',
    },
    {
      id: 'platform',
      label: 'PLATAFORMA',
      icon: <MonitorCog className="size-3" />,
      value: item.technicalPlatform || 'No informada',
      tooltipTitle: 'Plataforma técnica',
    },
  ];

  return (
    <Drawer
      open={open}
      onOpenChange={(isOpen) => {
        if (!isOpen) onClose();
      }}
      swipeDirection="right"
    >
      <DrawerContent
        style={{ width: isMaximized ? 'calc(100vw - 1rem)' : '56rem', maxWidth: 'calc(100vw - 1rem)' }}
        className="border border-soft rounded-2xl m-2 bg-[#fffefe] dark:bg-background shadow-2xl p-0 flex flex-col overflow-hidden outline-none"
      >
        <SplitDetailHeader
          title="Detalle de acceso"
          layoutMode="drawer"
          isDrawer
          isMaximized={isMaximized}
          onToggleExpand={() => setIsMaximized((previous) => !previous)}
          onClose={onClose}
          renderCloseButton={(closeButton) => <DrawerClose render={closeButton} />}
          borderBottom
        />

        <DetailHeader>
          <DetailHeader.Top>
            <DetailHeader.Identity>
              <DetailHeader.Avatar
                gradient={type === 'role' || type === 'expected-role'
                  ? 'from-blue-600 via-indigo-600 to-violet-600'
                  : 'from-violet-600 via-purple-600 to-fuchsia-600'}
              />
              <DetailHeader.Headings>
                <DetailHeader.Title>{title}</DetailHeader.Title>
                <DetailHeader.Subtitle>
                  <span>{accessTypeLabel}{code ? ` · ${code}` : ''}</span>
                </DetailHeader.Subtitle>
              </DetailHeader.Headings>
            </DetailHeader.Identity>

            {isCritical && (
              <DetailHeader.Actions>
                <Pill variant="rose" size="xs">
                  <AlertTriangle className="size-3 mr-1" />
                  Acceso Crítico
                </Pill>
              </DetailHeader.Actions>
            )}
          </DetailHeader.Top>

          <DetailHeader.Kpis>
            <KpiStrip
              gap="gap-2.5 sm:gap-3"
              items={kpis}
            />
          </DetailHeader.Kpis>
        </DetailHeader>

        {/* Contenido scrolleable del detalle */}
        <div className="flex-1 min-h-0 p-5 overflow-y-auto sataxis-custom-scrollbar flex flex-col gap-4 text-xs">
          <p className="text-xs leading-relaxed text-secondary-color">
            {subtitleText}
          </p>
          {/* Tarjeta de Atributos Principales */}
          <div className="p-4 bg-muted/30 rounded-xl border border-soft flex flex-col gap-3">
            <span className="font-semibold text-primary-color">
              Información
            </span>

            <div className="grid grid-cols-1 md:grid-cols-2 gap-3 text-xs">
              {Boolean(code) && (
                <div className="flex flex-col gap-1">
                  <span className="text-secondary-color">Código técnico</span>
                  <span className="font-medium text-primary-color">
                    {code}
                  </span>
                </div>
              )}

              {Boolean(item.account) && (
                <div className="flex flex-col gap-1">
                  <span className="text-secondary-color">Cuenta asignada</span>
                  <span className="font-medium text-primary-color font-mono">
                    {String(item.account)}
                  </span>
                </div>
              )}

              {Boolean(item.technicalPlatform) && (
                <div className="flex flex-col gap-1">
                  <span className="text-secondary-color">Plataforma Técnica</span>
                  <span className="font-medium text-primary-color">
                    {String(item.technicalPlatform)}
                  </span>
                </div>
              )}

              {Boolean(item.application) && (
                <div className="flex flex-col gap-1">
                  <span className="text-secondary-color">Aplicación de Negocio</span>
                  <span className="font-medium text-primary-color">
                    {String(item.application)}
                  </span>
                </div>
              )}

              {Boolean(item.source) && (
                <div className="flex flex-col gap-1">
                  <span className="text-secondary-color">Origen / Fuente</span>
                  <span className="font-medium text-primary-color">
                    {String(item.source)}
                  </span>
                </div>
              )}

              {Boolean(item.configuredStatus) && (
                <div className="flex flex-col gap-1">
                  <span className="text-secondary-color">Estado configurado</span>
                  <span className="font-medium text-primary-color">
                    {formatAccessAssignmentStatus(item.configuredStatus)}
                  </span>
                </div>
              )}

              {type === 'expected-role' && (
                <div className="flex flex-col gap-1">
                  <span className="text-secondary-color">Representación</span>
                  <span className="font-medium text-primary-color">{item.materializationMode === 'LogicalContainer' ? 'Contenedor lógico' : 'Acceso físico de plataforma'}</span>
                </div>
              )}

              {item.expectedOrigins && type !== 'expected-role' && (
                <div className="flex flex-col gap-1">
                  <span className="text-secondary-color">Observación general de la Identidad</span>
                  <span className="font-medium text-primary-color">
                    {item.observed ? 'Registrado en al menos una Cuenta' : 'Sin presencia registrada; no demuestra ausencia'}
                  </span>
                </div>
              )}

              {Boolean(item.criticality) && (
                <div className="flex flex-col gap-1">
                  <span className="text-secondary-color">Nivel de Criticidad</span>
                  <span className="font-medium text-primary-color">
                    {formatCriticality(item.criticality)}
                  </span>
                </div>
              )}
            </div>
          </div>

          {type === 'expected-role' && (
            <div className="p-4 bg-muted/30 rounded-xl border border-soft flex flex-col gap-2">
              <span className="font-semibold text-primary-color">Objetivos físicos que aporta</span>
              {!hasOwnPhysicalTarget(item) && <span className="text-secondary-color">Este Rol no tiene estado físico propio para otorgar acceso.</span>}
              <PersonExpectedRoleTargets item={item} />
              <span className="text-placeholder-color">Calculado con datos guardados; abrir este detalle no consulta la plataforma.</span>
            </div>
          )}

          {type === 'expected-permission' && !hasOwnPhysicalPermissionTarget(item) && (
            <div className="p-4 bg-muted/30 rounded-xl border border-soft flex flex-col gap-2 text-secondary-color">
              <span>Capacidad derivada del modelo; esta operación no exige una fila física individual del Permiso.</span>
              {item.currentAccountAccesses?.map(access => <div key={`${access.accountId}-${access.applicationName}-${access.connectorName}`} className="flex flex-wrap items-center gap-2">
                <span>Observación adicional · {access.accountName} · {access.applicationName} · {access.connectorName}</span>
                <Pill variant={technicalAccessStateVariant(access)} size="xs">{formatTechnicalAccessState(access)}</Pill>
              </div>)}
            </div>
          )}

          {type !== 'expected-role' && (type !== 'expected-permission' || hasOwnPhysicalPermissionTarget(item))
            && (item.currentAccountAccesses || accountsWithoutComparison.length > 0) && (
              <div className="p-4 bg-muted/30 rounded-xl border border-soft flex flex-col gap-2">
                <span className="font-semibold text-primary-color">Estado actual por Cuenta</span>
                {item.currentAccountAccesses?.length === 0 && accountsWithoutComparison.length === 0 ? (
                  <span className="text-secondary-color">No hay una fila física comparable en una Cuenta receptora vinculada. No se infiere ausencia en la plataforma.</span>
                ) : item.currentAccountAccesses?.map(access => (
                  <div key={`${access.accountId}-${access.applicationName}-${access.connectorName}`} className="flex flex-wrap items-center gap-2 text-secondary-color">
                    <span>{access.accountName || 'Cuenta'} · {access.applicationName} · {access.connectorName}</span>
                    <Pill variant={technicalAccessStateVariant(access)} size="xs">
                      {formatTechnicalAccessState(access)}
                    </Pill>
                  </div>
                ))}
                {accountsWithoutComparison.map(account => (
                  <div key={account.accountId} className="flex flex-wrap items-center gap-2 text-secondary-color">
                    <span>{account.accountName || 'Cuenta'}</span>
                    <Pill variant="slate" size="xs">Acceso observado</Pill>
                  </div>
                ))}
                {accountsWithoutComparison.length > 0 && <span className="text-secondary-color">
                  {item.currentAccountAccesses
                    ? 'Esta observación está guardada en la Cuenta, pero no tiene una fila comparable de Cuenta receptora vinculada. No se puede mostrar aquí su clasificación actual.'
                    : 'Esta observación está guardada en la Cuenta. El estado de la Cuenta receptora todavía no está disponible.'}
                </span>}
                <span className="text-placeholder-color">Calculado con datos guardados; abrir este detalle no consulta la plataforma.</span>
              </div>
            )}

          {item.expectedOrigins && item.expectedOrigins.length > 0 && (
            <div className="p-4 bg-muted/30 rounded-xl border border-soft flex flex-col gap-2">
              <span className="font-semibold text-primary-color">Orígenes del acceso esperado</span>
              {item.expectedOrigins.map((origin, index) => (
                <div key={`${origin.sourceName}-${index}`} className="text-secondary-color">
                  <span className="font-medium text-primary-color">{origin.sourceName}</span>
                  {origin.reason ? ` · ${origin.reason}` : ''}
                </div>
              ))}
            </div>
          )}

          {/* Tarjeta de Trazabilidad y Fechas */}
          {Boolean(item.assignedAt || item.grantedAt || item.lastObservedAt || item.lastVerifiedAt) && (
            <div className="p-4 bg-muted/30 rounded-xl border border-soft flex flex-col gap-3">
              <div className="flex items-center gap-2">
                <Calendar className="size-4 text-secondary-color" />
                <span className="font-semibold text-primary-color">
                  Trazabilidad y Observación
                </span>
              </div>

              <div className="grid grid-cols-1 md:grid-cols-2 gap-3 text-xs">
                {Boolean(item.assignedAt || item.grantedAt) && (
                  <div className="flex flex-col gap-1">
                    <span className="text-secondary-color">Fecha de otorgamiento</span>
                    <span className="font-medium text-primary-color">
                      {formatNullableDate(item.assignedAt || item.grantedAt, displayTimeZone)}
                    </span>
                  </div>
                )}

                {Boolean(item.lastObservedAt) && (
                  <div className="flex flex-col gap-1">
                    <span className="text-secondary-color">Última observación</span>
                    <span className="font-medium text-primary-color">
                      {formatNullableDate(item.lastObservedAt, displayTimeZone)}
                    </span>
                  </div>
                )}

                {Boolean(item.lastVerifiedAt) && (
                  <div className="flex flex-col gap-1">
                    <span className="text-secondary-color">Última verificación</span>
                    <span className="font-medium text-primary-color">
                      {formatNullableDate(item.lastVerifiedAt, displayTimeZone)}
                    </span>
                  </div>
                )}
              </div>
            </div>
          )}
        </div>

        {/* Footer */}
        <div className="flex items-center justify-end px-5 py-3 border-t border-soft bg-muted/20">
          <Button type="button" variant="ghost" size="sm" onClick={onClose}>
            Cerrar
          </Button>
        </div>
      </DrawerContent>
    </Drawer>
  );
}

export default PersonAccessDetailDrawer;
