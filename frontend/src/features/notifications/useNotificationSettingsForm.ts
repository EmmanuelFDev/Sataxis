import { useEffect, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useAuth, useResourcePermission } from '@/features/auth/AuthContext';
import { api } from '@/services/api';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { NotificationSettings } from './notificationTypes';

interface NotificationSettingsResponse extends Omit<NotificationSettings, 'generalTechnicalOwnerPersonId'> {
  generalTechnicalOwnerPersonId?: string | null;
  generalTechnicalOwnerName: string;
}

interface NotificationSettingsDraft {
  generalTechnicalOwnerPersonId: string | null;
  generalTechnicalOwnerName: string;
  retentionDays: string;
}

interface NotificationSettingsSnapshot {
  draft: NotificationSettingsDraft;
  rowVersion: string;
}

function snapshot(response: NotificationSettingsResponse): NotificationSettingsSnapshot {
  return { rowVersion: response.rowVersion, draft: {
    generalTechnicalOwnerPersonId: response.generalTechnicalOwnerPersonId ?? null,
    generalTechnicalOwnerName: response.generalTechnicalOwnerName,
    retentionDays: String(response.retentionDays),
  } };
}

function changed(draft: NotificationSettingsDraft | null, baseline: NotificationSettingsSnapshot | null) {
  return !!draft && !!baseline && (draft.generalTechnicalOwnerPersonId !== baseline.draft.generalTechnicalOwnerPersonId
    || draft.retentionDays !== baseline.draft.retentionDays);
}

export function useNotificationSettingsForm(enabled: boolean = true) {
  const { currentSysUser } = useAuth();
  const canManage = useResourcePermission('NotificationAdministration.ManageSettings');
  const client = useQueryClient();
  const queryKey = [...DOMAIN_QUERIES.notifications.keys.item('settings'), currentSysUser?.id];
  const query = useQuery({ ...DOMAIN_QUERIES.notifications.item, queryKey,
    queryFn: ({ signal }) => api.raw<NotificationSettingsResponse>('/api/mynotifications/settings', { signal: signal }),
    enabled: canManage && enabled, refetchOnWindowFocus: false });
  const [form, setForm] = useState<{ draft: NotificationSettingsDraft | null; baseline: NotificationSettingsSnapshot | null }>({ draft: null, baseline: null });
  const [retentionError, setRetentionError] = useState('');

  useEffect(() => {
    if (!canManage || !query.data) return;
    const next = snapshot(query.data);
    setForm(current => changed(current.draft, current.baseline) ? current : { draft: next.draft, baseline: next });
  }, [canManage, query.data]);

  function setOwner(id: string, name: string) {
    setForm(current => ({ ...current, draft: current.draft ? {
      ...current.draft, generalTechnicalOwnerPersonId: id || null, generalTechnicalOwnerName: name,
    } : null }));
  }

  function setRetentionDays(value: string) {
    setRetentionError('');
    setForm(current => ({ ...current, draft: current.draft ? { ...current.draft, retentionDays: value } : null }));
  }

  function validate() {
    if (!changed(form.draft, form.baseline)) return;
    const days = Number(form.draft?.retentionDays);
    if (!Number.isInteger(days) || days < 1 || days > 3650) {
      const message = 'Ingresá un plazo de conservación del Centro de notificaciones entre 1 y 3650 días.';
      setRetentionError(message);
      throw new Error(message);
    }
  }

  async function save() {
    if (!changed(form.draft, form.baseline) || !form.draft || !form.baseline) return;
    if (!canManage) throw new Error('No tenés permiso para configurar el Centro de notificaciones.');
    validate();
    const saved = await api.raw<NotificationSettingsResponse>('/api/mynotifications/settings', {
      method: 'PUT', body: JSON.stringify({ generalTechnicalOwnerPersonId: form.draft.generalTechnicalOwnerPersonId,
        retentionDays: Number(form.draft.retentionDays), rowVersion: form.baseline.rowVersion }),
    });
    const next = snapshot(saved);
    client.setQueryData(queryKey, saved);
    setForm({ draft: next.draft, baseline: next });
  }

  async function refresh() {
    if (!canManage) return;
    const result = await query.refetch();
    if (result.error) throw result.error;
    if (!result.data) throw new Error('No se pudo consultar la configuración del Centro de notificaciones.');
    const next = snapshot(result.data);
    setForm({ draft: next.draft, baseline: next });
    setRetentionError('');
  }

  return { canManage, query, draft: form.draft, isDirty: changed(form.draft, form.baseline), retentionError,
    setOwner, setRetentionDays, validate, save, refresh };
}

export type NotificationSettingsFormController = ReturnType<typeof useNotificationSettingsForm>;
