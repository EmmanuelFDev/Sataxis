import { AdaptiveGrid } from '@/shared/ui/AdaptiveGrid';
import { OperationalAlerts } from '@/shared/ui/OperationalAlerts';
import { DateCell } from '@/shared/ui/DateCell/DateCell';
import { DetailHeader } from '@/shared/ui/DetailHeader';
import {
  LabelAccordion,
  LinearPropertyRow,
} from '@/shared/ui/LabelAccordion/LabelAccordion';
import CriticidadIndicator from '@/shared/ui/Pill/CriticidadIndicator';
import { Tab } from '@/shared/ui/Tabs/Tabs';
import { DrawerTabs } from '@/shared/ui/Tabs/DrawerTabs';
import {
  Box,
  Calendar,
  CalendarClock,
  CircleUserRound,
  Clock,
  FileText,
  Hash,
  KeyRound,
  Layers,
  Monitor,
  Send,
  ShieldAlert,
  UserCog,
  UserRound,
} from 'lucide-react';
import { useState } from 'react';
import type { ResolveRecipientAccountHandler } from '../domain/accessDeviationTypes';
import { Link } from 'react-router-dom';
import { accessDeviationTitle, translateDeviationValue } from '../domain/accessDeviationPresentation';
import type {
  AccessDeviation,
  AccessDeviationResolutionAction,
} from '../domain/accessDeviationTypes';
import {
  certificationFindingResultLabel,
  type AccessDeviationCertificationContext,
} from '../domain/accessDeviationDetailContext';
import { AccessDeviationStats } from './AccessDeviationStats';
import { AccessDeviationHistory } from './AccessDeviationHistory';
import { AccessDeviationResolutionActions } from './AccessDeviationResolutionActions';

export interface AccessDeviationDetailProps {
  deviation: AccessDeviation;
  certificationContext?: AccessDeviationCertificationContext;
  isResolvingRecipient: boolean;
  isApplyingAction: boolean;
  onResolveRecipientAccount: ResolveRecipientAccountHandler;
  onApplyAction: (
    deviation: AccessDeviation,
    action: AccessDeviationResolutionAction,
    comment: string,
  ) => Promise<void>;
  /** Si true, renderiza cada KPI con un borde suave en tarjeta */
  kpiBordered?: boolean;
  /** Si true, muestra iconos en la etiqueta de cada KPI */
  kpiShowIcons?: boolean;
  onClose?: () => void;
  onRemediationOpenChange?: (open: boolean) => void;
  className?: string;
}

function cleanLabel(value: string | null | undefined): string {
  if (!value || value === '-' || value === '—') return '—';
  return value;
}

const RESUMEN_COLS = { base: 1, md: 2 };
const RESUMEN_BREAKPOINTS = { md: 660 };

export function AccessDeviationDetail({
  deviation,
  certificationContext,
  isResolvingRecipient,
  isApplyingAction,
  onResolveRecipientAccount,
  onApplyAction,
  kpiBordered = true,
  kpiShowIcons = true,
  onRemediationOpenChange,
  className = '',
}: AccessDeviationDetailProps) {
  const [activeTab, setActiveTab] = useState<'resumen' | 'resolucion' | 'historia'>('resumen');
  const [remediationOpen, setRemediationOpen] = useState(false);

  const person = deviation.personLabel ?? 'Identidad no disponible';
  const account = deviation.accountLabel ?? 'Sin cuenta vinculada';
  const platform = deviation.technicalPlatformLabel ?? 'Plataforma no disponible';
  const application = deviation.applicationLabel ?? 'Sin aplicación vinculada';
  const target = deviation.technicalRoleId
    ? deviation.roleLabel ?? 'Rol técnico no disponible'
    : deviation.permissionLabel ?? 'Permiso técnico no disponible';

  const assignedLabel =
    deviation.assignedSysUserLabel?.trim() ||
    (deviation.assignedSysUserId ? '—' : 'Sin asignar');

  const originLabel = deviation.certificationCampaignId
    ? 'Campaña de certificación'
    : deviation.accessReconciliationRunId
      ? 'Reconciliación de accesos'
      : 'Detección automática';

  const translatedRecommendedAction = translateDeviationValue(deviation.recommendedAction);
  const evaluatedElement = certificationContext?.accessDisplayName || target;

  const mainTitle =
    person && person !== '—'
      ? person
      : account && account !== '—'
        ? account
        : `Desvío ${accessDeviationTitle(deviation)}`;

  return (
    <div className={`flex flex-col h-full bg-background ${className}`}>
      {/* Header reutilizable por composición */}
      <DetailHeader>
        <DetailHeader.Top>
          <DetailHeader.Identity>
            <DetailHeader.Avatar
              gradient="from-indigo-500 via-purple-500 to-pink-500"
            />
            <DetailHeader.Headings>
              <DetailHeader.Title>
                <span>{mainTitle}</span>
              </DetailHeader.Title>
              <DetailHeader.Subtitle>
                <span>{translateDeviationValue(deviation.deviationType)}</span>
              </DetailHeader.Subtitle>
            </DetailHeader.Headings>
          </DetailHeader.Identity>
        </DetailHeader.Top>



        {/* KPIs compactos con bordes e iconos condicionales */}
        <DetailHeader.Kpis>
          {/* Botón de acción para ir directo a la resolución */}
          {/*   {canResolve && (
            <DetailHeader.Actions>
              <Button
                type="button"
                variant='outline'
                size='sm'
                className='text-placecholder-color border-soft'
                onClick={() => setActiveTab('resolucion')}
              >
                <Wrench className="size-3.5 text-placeholder-color" />
                <span>Resolución pendiente</span>
              </Button>
            </DetailHeader.Actions>
          )} */}
          <AccessDeviationStats
            deviation={deviation}
            bordered={kpiBordered}
            showIcons={kpiShowIcons}
          />
        </DetailHeader.Kpis>
      </DetailHeader>

      {/* Tabs funcionales del drawer */}
      <div className="flex min-h-0 flex-1 flex-col overflow-hidden">
        <DrawerTabs
          value={activeTab}
          onValueChange={(val) => { if (!remediationOpen) setActiveTab(val as typeof activeTab); }}
        >
          <Tab
            name="resumen"
            label="Resumen"
            icon={<Layers className="w-3.5 h-3.5" />}
          >
            <div className="space-y-5">
              <OperationalAlerts
                governedOperations={deviation.governedOperations ?? []}
                pendingOperations={deviation.pendingOperations}
              />
              <AdaptiveGrid
                cols={RESUMEN_COLS}
                breakpoints={RESUMEN_BREAKPOINTS}
                gap="gap-x-10 gap-y-6"
                className="items-start"
              >
                {/* Columna Izquierda: Configuración y Alcance */}
                <div className="space-y-6">
                  <LabelAccordion
                    title="Configuración y alcance"
                    defaultOpen
                  >
                    <LinearPropertyRow
                      label="Número de desvío"
                      tooltip="Código único identificador del desvío."
                      icon={<Hash className="w-3.5 h-3.5" />}
                    >
                      <span>{accessDeviationTitle(deviation)}</span>
                    </LinearPropertyRow>

                    <LinearPropertyRow
                      label="Criticidad"
                      tooltip="Nivel de severidad asignado al desvío."
                      icon={<ShieldAlert className="w-3.5 h-3.5" />}
                    >
                      <CriticidadIndicator value={deviation.severity} />
                    </LinearPropertyRow>

                    <LinearPropertyRow
                      label="Origen"
                      tooltip="Origen o disparador funcional que detectó el desvío."
                      icon={<Send className="w-3.5 h-3.5" />}
                    >
                      <span>{originLabel}</span>
                    </LinearPropertyRow>

                    <LinearPropertyRow
                      label="Elemento evaluado"
                      tooltip="Rol o Permiso Técnico evaluado en la certificación."
                      icon={<KeyRound className="w-3.5 h-3.5" />}
                    >
                      <span title={evaluatedElement}>{cleanLabel(evaluatedElement)}</span>
                    </LinearPropertyRow>

                    {certificationContext?.findingType && (
                      <LinearPropertyRow
                        label="Resultado"
                        tooltip="Comparación obtenida para el elemento evaluado."
                        icon={<FileText className="w-3.5 h-3.5" />}
                      >
                        <span>{certificationFindingResultLabel(certificationContext.findingType)}</span>
                      </LinearPropertyRow>
                    )}

                    {certificationContext?.accessCode && (
                      <LinearPropertyRow
                        label="Código del acceso"
                        tooltip="Código técnico del elemento evaluado."
                        icon={<Hash className="w-3.5 h-3.5" />}
                      >
                        <span className="break-all">{certificationContext.accessCode}</span>
                      </LinearPropertyRow>
                    )}

                    <LinearPropertyRow
                      label="Plataforma"
                      tooltip="Plataforma técnica donde reside el acceso observado."
                      icon={<Monitor className="w-3.5 h-3.5" />}
                    >
                      <span title={platform}>{cleanLabel(platform)}</span>
                    </LinearPropertyRow>

                    <LinearPropertyRow
                      label="Aplicación"
                      tooltip="Aplicación de negocio vinculada a la plataforma."
                      icon={<Box className="w-3.5 h-3.5" />}
                    >
                      <span title={application}>{cleanLabel(application)}</span>
                    </LinearPropertyRow>

                    {/*    <LinearPropertyRow
                      label="Conector"
                      tooltip="Conector técnico que sincronizó la cuenta y permisos."
                      icon={<Server className="w-3.5 h-3.5" />}
                    >
                      <span>{deviation.connectorId || '—'}</span>
                    </LinearPropertyRow> */}
                  </LabelAccordion>
                </div>

                {/* Columna Derecha: Identidad y Tiempos */}
                <div className="space-y-6">
                  <LabelAccordion
                    title="Propiedades"
                    defaultOpen
                  >
                    {deviation.caseId && <>
                      <LinearPropertyRow label="Primera detección" icon={<Calendar />} tooltip="Primera vez que se detectó este problema único."><DateCell value={deviation.firstDetectedAt} /></LinearPropertyRow>
                      <LinearPropertyRow label="Última detección" icon={<Clock />} tooltip="Última evaluación que volvió a detectar el mismo problema."><DateCell value={deviation.lastDetectedAt} /></LinearPropertyRow>
                      <LinearPropertyRow label="Detecciones acumuladas" icon={<Hash />} tooltip="Cantidad histórica de detecciones del mismo desvío, incluso después de resolverse o volver a aparecer.">{deviation.detectionCount}</LinearPropertyRow>
                      {deviation.resolvedAt && <LinearPropertyRow label="Resolución verificada" icon={<Calendar />} tooltip="Fecha en que una evaluación o remediación acreditó su resolución."><DateCell value={deviation.resolvedAt} /></LinearPropertyRow>}
                    </>}
                    <LinearPropertyRow
                      label="Identidad"
                      tooltip="Identidad física titular o destinataria del acceso."
                      icon={<CircleUserRound className="w-3.5 h-3.5" />}
                    >
                      {deviation.personId ? (
                        <Link
                          to="/persons"
                          state={{ personId: String(deviation.personId), mode: 'view' }}
                          className="text-blue-600 hover:underline no-underline font-medium inline-flex items-center gap-1 group/personLink"
                          title={`Abrir ficha de ${cleanLabel(person)}`}
                        >
                          <span>{cleanLabel(person)}</span>
                        </Link>
                      ) : (
                        <span title={person}>{cleanLabel(person)}</span>
                      )}
                    </LinearPropertyRow>

                    <LinearPropertyRow
                      label="Cuenta"
                      tooltip="Cuenta técnica en la plataforma tecnológica."
                      icon={<KeyRound className="w-3.5 h-3.5" />}
                    >
                      <span title={account}>{cleanLabel(account)}</span>
                    </LinearPropertyRow>

                    <LinearPropertyRow
                      label="Usuario asignado"
                      tooltip="Usuario asignado para el seguimiento del desvío."
                      icon={<UserCog className="w-3.5 h-3.5" />}
                    >
                      <span>{assignedLabel}</span>
                    </LinearPropertyRow>

                    {!deviation.caseId && <LinearPropertyRow
                      label="Fecha de detección"
                      tooltip="Fecha y hora en que se detectó el desvío."
                      icon={<Calendar className="w-3.5 h-3.5" />}
                    >
                      <DateCell value={deviation.createdAt} fallback="-" />
                    </LinearPropertyRow>}

                    <LinearPropertyRow
                      label="Fecha de vencimiento"
                      tooltip="Fecha límite operativa para gestionar el desvío."
                      icon={<CalendarClock className="w-3.5 h-3.5" />}
                    >
                      <DateCell value={deviation.dueDate} fallback="Sin vencimiento" />
                    </LinearPropertyRow>

                    <LinearPropertyRow
                      label="Última actualización"
                      tooltip="Momento de la última modificación registrada."
                      icon={<Clock className="w-3.5 h-3.5" />}
                    >
                      <DateCell value={deviation.updatedAt} fallback="-" />
                    </LinearPropertyRow>
                  </LabelAccordion>
                </div>
              </AdaptiveGrid>

              {(deviation.description || deviation.recommendedAction || deviation.resolutionNotes) && (
                <div>
                  <LabelAccordion title="Diagnóstico" defaultOpen>
                    <div className="flex flex-col gap-2 py-1 text-xs leading-relaxed text-secondary-color">
                      {deviation.description && (
                        <p>
                          {deviation.description}
                        </p>
                      )}
                      {deviation.recommendedAction && (
                        <p>
                          <span className="font-medium text-primary-color">Acción recomendada: </span>
                          {translatedRecommendedAction}
                        </p>
                      )}
                      {deviation.resolutionNotes && (
                        <p>
                          <span className="font-medium text-primary-color">Notas de resolución: </span>
                          {deviation.resolutionNotes}
                        </p>
                      )}
                    </div>
                  </LabelAccordion>
                </div>
              )}

              {certificationContext && (
                <div>
                  <LabelAccordion title="Contexto de esta certificación" defaultOpen>
                    {certificationContext.employeeNumber && (
                      <LinearPropertyRow
                        label="Legajo evaluado"
                        tooltip="Número de legajo de la identidad evaluada en esta certificación."
                        icon={<UserRound className="w-3.5 h-3.5" />}
                      >
                        <span>{certificationContext.employeeNumber}</span>
                      </LinearPropertyRow>
                    )}
                    {certificationContext.historicalPlatformName && (
                      <LinearPropertyRow
                        label="Plataforma histórica"
                        tooltip="Plataforma tecnológica registrada al momento de la certificación."
                        icon={<Monitor className="w-3.5 h-3.5" />}
                      >
                        <span>{certificationContext.historicalPlatformName}</span>
                      </LinearPropertyRow>
                    )}
                    {certificationContext.historicalApplicationName && (
                      <LinearPropertyRow
                        label="Aplicación histórica"
                        tooltip="Aplicación de negocio registrada al momento de la certificación."
                        icon={<Box className="w-3.5 h-3.5" />}
                      >
                        <span>{certificationContext.historicalApplicationName}</span>
                      </LinearPropertyRow>
                    )}
                    {certificationContext.historicalRoleName && (
                      <LinearPropertyRow
                        label="Rol histórico"
                        tooltip="Rol técnico observado al momento de la certificación."
                        icon={<KeyRound className="w-3.5 h-3.5" />}
                      >
                        <span>{certificationContext.historicalRoleName}</span>
                      </LinearPropertyRow>
                    )}
                    {certificationContext.historicalPermissionName && (
                      <LinearPropertyRow
                        label="Permiso histórico"
                        tooltip="Permiso técnico observado al momento de la certificación."
                        icon={<KeyRound className="w-3.5 h-3.5" />}
                      >
                        <span>{certificationContext.historicalPermissionName}</span>
                      </LinearPropertyRow>
                    )}
                  </LabelAccordion>
                </div>
              )}
            </div>
          </Tab>

          <Tab
            name="resolucion"
            label="Resolución"
            icon={<FileText className="w-3.5 h-3.5" />}
          >
            <div className="flex flex-col gap-6">
              <AccessDeviationResolutionActions deviation={deviation}
                disabled={isApplyingAction || isResolvingRecipient}
                onApplyAction={onApplyAction} onResolve={onResolveRecipientAccount}
                onOpenChange={open => { setRemediationOpen(open); onRemediationOpenChange?.(open); }} />
            </div>
          </Tab>
          {deviation.caseId && <Tab name="historia" label="Detecciones" icon={<Clock className="size-3.5" />} contentLayout="edge-to-edge">
            <AccessDeviationHistory caseId={deviation.caseId} stateHistory={deviation.stateHistory ?? []} />
          </Tab>}
        </DrawerTabs>
      </div>
    </div>
  );
}

export default AccessDeviationDetail;
