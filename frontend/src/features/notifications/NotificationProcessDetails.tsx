import { ExpandableText } from '@/shared/ui/ExpandableContent/ExpandableContent';
import { hasNotificationFollowUp } from './NotificationOutcomeState';
import type { NotificationDetail } from './notificationTypes';
import { NotificationResultMetrics } from './NotificationResultMetrics';

const originLabels = new Map<string, string>([
  ['Completed','Completado'],['Failed','Con error'],['Cancelled','Cancelado'],['Rejected','Rechazado'],
  ['Running','En ejecución'],['Queued','En cola'],['Paused','En pausa'],['Pending','Pendiente'],
  ['Verified','Verificado'],['Closed','Cerrado'],['Approved','Aprobado'],['PendingApproval','Pendiente de aprobación'],
  ['Waiting','En espera'],['Superseded','Sustituida'],['Deleted','Recurso eliminado'],['Created','Solicitada'],
  ['PendingExecution','Pendiente de ejecución'],['Executed','Ejecutado'],['VerificationPending','Pendiente de verificación'],
  ['Retry','Pendiente de reintento'],
]);

export function NotificationProcessDetails({ detail }: { detail: NotificationDetail }) {
  const notice = detail.notification;
  const isProcess = ['Catalog','Model','Organization','Execution'].includes(notice.sourceType);
  const hasFailedConsequences = isProcess && detail.currentStatus === 'Completed'
    && notice.state?.code === 'Failed';
  const originStatus = detail.currentStatus ? originLabels.get(detail.currentStatus) : undefined;
  if (!(originStatus || notice.state?.description || detail.businessReference || detail.processDetails
      || Boolean(detail.resultMetrics?.length) || Boolean(detail.resultResolutions?.length))) return null;
  return <details key={notice.id} className="min-w-0 border-b border-soft py-4 text-sm text-secondary-color">
      <summary className="w-fit cursor-pointer text-primary-color">Detalle del proceso</summary>
      <div className="mt-2 flex min-w-0 flex-col gap-2">
        {originStatus && <p className="m-0">{isProcess ? 'Trabajo principal' : notice.sourceType === 'Access' ? 'Estado actual de la solicitud' : 'Estado actual del origen'}: <span>{originStatus}</span></p>}
        {hasFailedConsequences && <p className="m-0 text-primary-color">El trabajo principal finalizó; la operación terminó con errores en sus tareas derivadas.</p>}
        {detail.resultResolutions?.map(resolution => <p key={resolution.taskId} className="m-0 text-primary-color">{resolution.description}</p>)}
        {detail.processDetails && <ExpandableText text={detail.processDetails} label="detalle del proceso" />}
        <NotificationResultMetrics groups={detail.resultMetrics ?? []} />
        {!notice.processSummary && notice.state?.description && <ExpandableText text={notice.state.description}
          label={hasNotificationFollowUp(notice) ? 'seguimiento actual' : 'evidencia del resultado'} />}
        {detail.businessReference && detail.businessReference !== detail.context?.resource &&
          <div><span className="font-medium">Referencia: </span><ExpandableText text={detail.businessReference} /></div>}
      </div>
    </details>;
}
