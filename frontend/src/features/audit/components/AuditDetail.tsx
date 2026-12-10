import { useResourcePermission } from '@/features/auth/AuthContext';
import { useCanReadReport } from '@/features/reports-catalog/hooks/useReportAccess';
import { ExternalOperationDiagnosticDetails } from '@/shared/diagnostics/ExternalOperationDiagnosticDetails';
import { parseExternalOperationDiagnostic } from '@/shared/diagnostics/externalOperationDiagnostic';
import { ClipboardCopy, ExternalLink, FileJson, FileText, ListChecks, MoreHorizontal } from 'lucide-react';
import { useNavigate } from 'react-router-dom';
import { ActionContextMenu } from '@/shared/ui/ActionContextMenu';
import { CodeBlock } from '@/shared/ui/CodeBlock/CodeBlock';
import { DateCell } from '@/shared/ui/DateCell/DateCell';
import { DetailHeader } from '@/shared/ui/DetailHeader/DetailHeader';
import { LabelAccordion, LinearPropertyRow } from '@/shared/ui/LabelAccordion/LabelAccordion';
import { MinimalAccordionSection } from '@/shared/ui/MinimalAccordion/MinimalAccordion';
import { Tab } from '@/shared/ui/Tabs/Tabs';
import { DrawerTabs } from '@/shared/ui/Tabs/DrawerTabs';
import { formatOperationReasonOrigin } from '@/shared/governed-operations/operationReasonPresentation';
import { ChangeComparison } from '@/shared/governed-operations/ChangeComparison';
import { ReportUserCell } from '@/shared/ui/ReportUserCell/ReportUserCell';
import { useAuditChanges } from '../hooks/useAuditChanges';
import type { ChangeReviewContext } from '@/shared/governed-operations/changeReview';
import { AuditResultPill, AuditSeverityPill } from './AuditPills';
import {
  displayUser,
  formatAction,
  formatCategory,
  formatEntity,
  formatJustification,
  formatModule,
  formatProcess,
  friendlyMessage,
  pretty,
  resolveAssociatedAuditAction,
  type AuditLog,
} from '../auditModel';

interface AuditDetailProps {
  row: AuditLog;
  onCopy: (row: AuditLog) => Promise<void>;
  changePresentation?: Pick<ChangeReviewContext, 'changes' | 'changePresentation'>;
}

export function AuditDetail({ row, onCopy, changePresentation }: AuditDetailProps) {
  const navigate = useNavigate();
  const diagnostic = parseExternalOperationDiagnostic(row.newValuesJson || "{}");
  const actionLabel = formatAction(row.action, row.isPersonCreationReservation);
  const isDataChange = row.isDataChange ?? (
    row.category === 'CambioDatos' || ['Create', 'Update', 'SoftDelete', 'Delete', 'Move'].includes(row.action)
    || (row.targetEntityType === 'Person' && row.action === 'ApplyPersonCreation')
    || (row.targetEntityType === 'ActionGovernancePolicy' && ['UpdateAttributes', 'Activate', 'Deactivate'].includes(row.action))
  );
  const changeQuery = useAuditChanges(isDataChange && !changePresentation ? row.changeReference : undefined);
  const effectiveChangePresentation = changePresentation ?? changeQuery.data;
  const canReadHistory = useResourcePermission('ReportRun.Read');
  const canReadCertificationReport = useCanReadReport('CERT_CAMPAIGN_RESULTS');
  const target = resolveAssociatedAuditAction(row);
  const associatedAction = target?.to === '/reportruns' && !canReadHistory
    || target?.to.startsWith('/reports') && !canReadCertificationReport ? null : target;
  const hasPreviousTechnicalSnapshot = hasTechnicalSnapshot(row.oldValuesJson);

  return (
    <div className="flex min-h-0 flex-1 flex-col overflow-hidden bg-background">
      <DetailHeader>
        <DetailHeader.Top>
          <DetailHeader.Identity>
            <DetailHeader.Avatar gradient="from-blue-500 via-indigo-500 to-violet-600" />
            <DetailHeader.Headings>
              <DetailHeader.Title>{actionLabel}</DetailHeader.Title>
              <DetailHeader.Subtitle>
                <span>{displayUser(row.username)}</span>
                <span aria-hidden="true">·</span>
                <DateCell value={row.timestamp} className="!text-xs" />
              </DetailHeader.Subtitle>
            </DetailHeader.Headings>
          </DetailHeader.Identity>
          <DetailHeader.Actions>
            <ActionContextMenu
              title="Acciones del evento"
              icon={<MoreHorizontal className="size-4" />}
              selectedCount={1}
              align="end"
              actions={[
                {
                  id: 'copy-support-detail',
                  label: 'Copiar detalle para soporte',
                  icon: <ClipboardCopy className="size-4" />,
                  onClick: () => { void onCopy(row); },
                },
                ...(associatedAction ? [{
                  id: 'open-associated',
                  label: associatedAction.label,
                  icon: <ExternalLink className="size-4" />,
                  onClick: () => navigate(associatedAction.to, { state: associatedAction.state }),
                }] : []),
                ...((row.category === 'Remediacion' || String(row.module).includes('RMD')) ? [{
                  id: 'open-deviations',
                  label: 'Ir a desvíos',
                  icon: <ExternalLink className="size-4" />,
                  onClick: () => navigate('/accessdeviations'),
                }] : []),
              ]}
            />
          </DetailHeader.Actions>
        </DetailHeader.Top>
      </DetailHeader>

      <div className="flex min-h-0 flex-1 flex-col overflow-hidden pb-2">
        <DrawerTabs
          defaultValue="summary"
          alwaysShowHeader
          scrollMask
          className="mx-0 h-full"
          contentClassName="flex min-h-0 flex-1 flex-col overflow-y-auto"
        >
          <Tab name="summary" label="Resumen" icon={FileText}>
            <div className="space-y-5">
              <MinimalAccordionSection
                title="Resultado"
                defaultOpen
                className="py-0"
              >
                <div className="border-y border-soft py-3">
                  <p className="text-sm leading-relaxed text-secondary-color">
                    {friendlyMessage(row)}
                  </p>
                </div>
              </MinimalAccordionSection>
              {diagnostic && <ExternalOperationDiagnosticDetails diagnostic={diagnostic} />}
              <LabelAccordion title="Datos del evento" defaultOpen>
                <LinearPropertyRow label="Categoría">{formatCategory(row.category)}</LinearPropertyRow>
                <LinearPropertyRow label="Módulo">{formatModule(row.module)}</LinearPropertyRow>
                <LinearPropertyRow label="Severidad"><AuditSeverityPill severity={row.severity} /></LinearPropertyRow>
                <LinearPropertyRow label="Ejecutado por">{displayUser(row.username)}</LinearPropertyRow>
                <LinearPropertyRow label="Acción">{actionLabel}</LinearPropertyRow>
                <LinearPropertyRow label="Entidad">{formatEntity(row.targetEntityType)}</LinearPropertyRow>
                <LinearPropertyRow label="Proceso">{formatProcess(row)}</LinearPropertyRow>
                <LinearPropertyRow label="Estado del resultado"><AuditResultPill result={row.result} /></LinearPropertyRow>
                <LinearPropertyRow label="Código de evento">{row.eventCode || '-'}</LinearPropertyRow>
                <LinearPropertyRow label="Código de error">{row.errorCode || '-'}</LinearPropertyRow>
                <LinearPropertyRow label="Solicitud">{[row.httpMethod, row.requestPath].filter(Boolean).join(' ') || '-'}</LinearPropertyRow>
                <LinearPropertyRow label="Fuente">{row.source || '-'}</LinearPropertyRow>
                <LinearPropertyRow label="Correlación técnica"><span className="font-mono text-xs">{row.correlationId || '-'}</span></LinearPropertyRow>
                <LinearPropertyRow label={row.reasonPresentation ? 'Motivo' : 'Justificación'} alignTop>
                  {row.reasonPresentation ? row.justification?.trim() || 'Sin motivo registrado' : formatJustification(row.justification)}
                </LinearPropertyRow>
                {row.reasonPresentation && <>
                  <LinearPropertyRow label="Procedencia del Motivo">{formatOperationReasonOrigin(row.reasonPresentation.origin)}</LinearPropertyRow>
                  <LinearPropertyRow label="Iniciador del cambio">
                    {row.reasonPresentation.initiator
                      ? <ReportUserCell value={row.reasonPresentation.initiator} />
                      : 'No registrado'}
                  </LinearPropertyRow>
                  <LinearPropertyRow label="Autor del Motivo">
                    {row.reasonPresentation.author
                      ? <ReportUserCell value={row.reasonPresentation.author} />
                      : 'No registrado'}
                  </LinearPropertyRow>
                  {row.reasonPresentation.originTaskId &&
                    <LinearPropertyRow label="Tarea de origen"><span className="font-mono text-xs">{row.reasonPresentation.originTaskId}</span></LinearPropertyRow>}
                </>}
              </LabelAccordion>
              {row.category === 'CargaInformacion' && (
                <div className="border-y border-soft py-3 text-sm text-secondary-color">
                  Este evento pertenece a una carga de información y conserva su ejecución, volumen procesado y resultado.
                </div>
              )}
            </div>
          </Tab>
          <Tab name="changes" label="Cambios" icon={ListChecks} hidden={!isDataChange}>
            <div className="space-y-3">
              <p className="text-sm text-secondary-color">
                {row.isPersonCreationReservation
                  ? 'Valores registrados durante la reserva, antes de que se aplicara el alta.'
                  : `${actionLabel} sobre ${formatEntity(row.targetEntityType)} realizada por ${displayUser(row.username)}.`}
              </p>
              {effectiveChangePresentation ? (
                <ChangeComparison context={effectiveChangePresentation} sortByField
                  emptyMessage="No hay datos legibles para mostrar. El detalle técnico conserva la carga del evento." />
              ) : <p className="border-y border-soft py-4 text-sm text-secondary-color">
                {row.changeReference && changeQuery.isPending
                  ? 'Cargando los campos del evento…'
                  : 'No se pudo cargar la comparación. Vuelva a abrir el evento para reintentar.'}
              </p>}
            </div>
          </Tab>
          <Tab name="technical" label="Detalle técnico" icon={FileJson}>
            <div className="space-y-5">
              {hasPreviousTechnicalSnapshot && <JsonBlock title="Antes" value={pretty(row.oldValuesJson)} />}
              <JsonBlock title="Después" value={pretty(row.newValuesJson)} />
            </div>
          </Tab>
        </DrawerTabs>
      </div>
    </div>
  );
}

function hasTechnicalSnapshot(value?: string) {
  if (!value?.trim()) return false;
  try {
    const parsed = JSON.parse(value) as unknown;
    if (parsed === null || parsed === '') return false;
    if (Array.isArray(parsed)) return parsed.length > 0;
    if (typeof parsed === 'object') return Object.keys(parsed as object).length > 0;
    return true;
  } catch {
    // Un contenido no estructurado sigue siendo evidencia técnica y no debe ocultarse.
    return true;
  }
}

function JsonBlock({ title, value }: { title: string; value: string }) {
  return (
    <section>
      <CodeBlock code={value} language="json" filename={title} copyable maxHeight="max-h-[28rem]" />
    </section>
  );
}
