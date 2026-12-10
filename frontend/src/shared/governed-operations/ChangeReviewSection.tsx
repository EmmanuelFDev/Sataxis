import type { ReactNode } from 'react';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { DetailPanelLoading } from '@/shared/ui/SplitLayout/DetailPanelLoading';
import { DetailPanelError } from '@/shared/ui/SplitLayout/DetailPanelError';
import { SystemUserCell } from '@/shared/ui/ReportUserCell/ReportUserCell';
import { ChangeComparison } from './ChangeComparison';
import { ChangeReviewResourceValue, type ChangeReviewResourceNavigation } from './ChangeReviewResource';
import type { ChangeReviewContext } from './changeReview';
import { ExpandableText } from '@/shared/ui/ExpandableContent/ExpandableContent';

export interface ChangeReviewDisplayField {
  label: string;
  value: ReactNode;
}

export function ChangeReviewSection({ context, status, eventDate, eventDateLabel = 'Fecha del evento', additionalFields = [], afterResourceFields = [], statusLabel = 'Estado', observationsLabel = 'Mensaje', loading = false, error = false,
  showResource = true, showComparison = true, showEmptyReason = true, showOperation = true, onNavigate }: {
    context?: ChangeReviewContext | null;
    status?: ReactNode;
    eventDate?: ReactNode;
    eventDateLabel?: string;
    additionalFields?: readonly ChangeReviewDisplayField[];
    afterResourceFields?: readonly ChangeReviewDisplayField[];
    statusLabel?: string;
    observationsLabel?: string;
    loading?: boolean;
    error?: boolean;
    showResource?: boolean;
    showComparison?: boolean;
    showEmptyReason?: boolean;
    showOperation?: boolean;
    onNavigate?: (target: ChangeReviewResourceNavigation) => void;
  }) {
  if (loading && !context) return <DetailPanelLoading message="Cargando detalle del cambio..." />;
  if (error && !context) return <DetailPanelError message="No se pudo actualizar el detalle del cambio. Vuelva a abrir la solicitud para reintentar." />;
  if (!context) return <p className="text-sm text-secondary-color">El detalle del cambio no está disponible.</p>;
  const { taskActors, requestReason } = context;
  const { requester, initiator, reasonAuthor } = taskActors ?? {};
  const distinctInitiator = initiator && (!requester?.userId || requester.userId !== initiator.userId);
  const distinctAuthor = reasonAuthor && (!requester?.userId || requester.userId !== reasonAuthor.userId);
  const reason = requestReason.trim() || 'Sin motivo registrado';
  const fields: { label: string; value: ReactNode }[] = [
    ...additionalFields,
    { label: eventDateLabel, value: eventDate },
    {
      label: 'Recurso', value: showResource && (context.resource || context.resourceParts?.length)
        ? <ChangeReviewResourceValue context={context} onNavigate={onNavigate} /> : null
    },
    ...afterResourceFields,
    {
      label: 'Solicitado por', value: taskActors
        ? requester && <SystemUserCell username={requester.username} personName={requester.personName}
          accountDisplayName={requester.accountDisplayName ?? undefined} layout="inline" />
        : context.requestedBy
    },
    { label: 'Origen', value: initiator?.isSystem ? 'SATAxis' : null },
    {
      label: 'Iniciador', value: taskActors
        ? distinctInitiator && !initiator.isSystem && <SystemUserCell username={initiator.username} personName={initiator.personName}
          accountDisplayName={initiator.accountDisplayName ?? undefined} />
        : context.operationReasonInitiator
    },
    {
      label: 'Motivo de la solicitud', value: taskActors && requestReason.trim() && distinctAuthor
        ? <div className="flex flex-col gap-1">
          <ExpandableText text={reason} label="motivo de la solicitud" />
          {reasonAuthor.isSystem
            ? <></>
            : <CellTextStack primary="Aportado por" primaryClassName="text-xs text-secondary-color" wrap
              secondary={<SystemUserCell username={reasonAuthor.username} personName={reasonAuthor.personName}
                accountDisplayName={reasonAuthor.accountDisplayName ?? undefined} />} />}
        </div>
        : requestReason.trim() || showEmptyReason ? <ExpandableText text={reason} label="motivo de la solicitud" /> : null
    },
    { label: 'Autor del Motivo', value: taskActors ? null : context.operationReasonAuthor },
    { label: observationsLabel, value: context.observations && <ExpandableText text={context.observations} label={observationsLabel} /> },
  ].filter(field => field.value);
  return <div className="min-w-0 flex flex-col gap-3 pb-4">
    {error && <p role="alert" className="text-sm text-secondary-color">No se pudo actualizar el detalle. Se conserva la última información disponible.</p>}
    <div className="flex min-w-0 items-start justify-between gap-4">
      {showOperation && <CellTextStack primary="Operación" secondary={<ExpandableText text={context.operation} maxLines={3} label="operación" />} wrap
        primaryClassName="text-sm font-medium text-secondary-color"
        secondaryClassName="text-sm text-primary-color font-normal" />}
      {status && <div className="shrink-0 pt-0.5" aria-label={statusLabel}>{status}</div>}
    </div>
    {fields.map(field => <CellTextStack key={field.label} primary={field.label} secondary={field.value} wrap
      primaryClassName="text-sm font-medium text-secondary-color"
      secondaryClassName="text-sm text-primary-color font-normal" />)}
    {showComparison && <ChangeComparison context={context} />}
  </div>;
}
