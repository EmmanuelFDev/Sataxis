import { Navigate, useSearchParams } from 'react-router-dom';
import { useEffect, useState } from 'react';
import { notificationsApi } from './notificationsApi';
import { accessModelChangeTaskNavigation, accessRemediationTaskNavigation } from '@/features/access-change-tasks/domain/accessChangeTasksNavigation';
import { accessDeviationNavigation } from '@/features/access-deviations/domain/accessDeviationsNavigation';
import { notificationResourceNavigation } from './notificationResourceNavigation';

const publicId = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

export function emailResourceNavigation(params: URLSearchParams) {
  const sourceId = params.get('sourceId') ?? '';
  const sourceType = params.get('sourceType');
  const resourceId = params.get('resourceId') ?? '';
  const resourceType = params.get('resourceType');
  if (publicId.test(resourceId)) {
    if (resourceType === 'ReportRun') return notificationResourceNavigation({ kind: 'reportRun', id: resourceId, label: '', parentId: null });
    if (resourceType === 'CertificationCampaignRun') return notificationResourceNavigation({ kind: 'certificationRun', id: resourceId, label: '', parentId: null });
    if (sourceType === 'LogicalAccountRequirement' && resourceType === 'AccessDeviation') return accessDeviationNavigation(resourceId);
  }
  if (publicId.test(sourceId)) {
    if (sourceType === 'Model' || sourceType === 'ModelChangeRequest') return accessModelChangeTaskNavigation(sourceId);
    if (sourceType === 'Access') return accessRemediationTaskNavigation(sourceId);
  }
  return null;
}

/** Sólo navegación autenticada. Consultar y actuar conserva los controles del recurso de destino. */
export function EmailResourcePage() {
  const [params] = useSearchParams();
  const occurrenceId = params.get('occurrenceId') ?? '';
  const [event, setEvent] = useState<{ occurrenceId: string; notificationId: string | null } | null>(null);
  useEffect(() => {
    if (!publicId.test(occurrenceId)) return;
    let cancelled = false;
    const controller = new AbortController();
    void notificationsApi.eventLink(occurrenceId, controller.signal).then(value => {
      if (!cancelled) setEvent({ occurrenceId, notificationId: value.notificationId });
    }).catch(() => { if (!cancelled) setEvent({ occurrenceId, notificationId: null }); });
    return () => { cancelled = true; controller.abort(); };
  }, [occurrenceId]);
  if (publicId.test(occurrenceId) && event?.occurrenceId !== occurrenceId) return <p role="status">Abriendo el evento de SATAxis…</p>;
  if (event?.occurrenceId === occurrenceId && event.notificationId)
    return <Navigate to={`/notifications?notice=${event.notificationId}`} replace />;
  const target = emailResourceNavigation(params);
  if (!target) return <p role="alert">El enlace de correo no identifica un recurso válido de SATAxis.</p>;
  return <Navigate to={target.to} state={target.state} replace />;
}
