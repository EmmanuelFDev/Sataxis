import type { Dispatch, SetStateAction } from 'react';
import { api } from '@/services/api';
import { valueOf, type AppDraft } from '../domain/businessApplicationModel';
import { loadApplicationConnectorLinks } from '../api/businessApplicationRepository';
import { deletionPendingOf, governedWorkActiveOf } from '../domain/businessApplicationModel';

interface ApplicationRelationsOptions {
  draft: AppDraft | null;
  setDraft: Dispatch<SetStateAction<AppDraft | null>>;
}

export function useApplicationRelations({ draft, setDraft }: ApplicationRelationsOptions) {
  async function prepareConnectorChanges() {
    if (!draft?.id || !draft.connectorIds || !draft.originalConnectorIds) return null;
    const added = draft.connectorIds.filter(id => !draft.originalConnectorIds!.includes(id));
    const removed = draft.originalConnectorIds.filter(id => !draft.connectorIds!.includes(id));
    if (!added.length && !removed.length) return null;
    const { links } = await loadApplicationConnectorLinks({ id: draft.id });
    const removedLinks = links.filter(link => removed.includes(valueOf(link, 'connectorId')));
    if (removedLinks.some(link => governedWorkActiveOf(link) && !deletionPendingOf(link))) {
      throw new Error('Uno de los vínculos tiene un cambio gobernado en curso.');
    }
    return { applicationId: draft.id, added, removed, links };
  }

  async function saveConnectorChanges(plan: Exclude<Awaited<ReturnType<typeof prepareConnectorChanges>>, false | null>) {
    let pending = 0;
    function acceptConnector(connectorId: string, present: boolean) {
      setDraft(current => {
        if (current?.id !== plan.applicationId) return current;
        const original = new Set(current.originalConnectorIds);
        if (present) original.add(connectorId);
        else original.delete(connectorId);
        return { ...current, originalConnectorIds: [...original],
          // Una baja gobernada aceptada sigue visible y deja de ser un cambio por enviar.
          connectorIds: present ? [...new Set([...(current.connectorIds ?? []), connectorId])] : current.connectorIds };
      });
    }
    // Procesar primero las bajas: una dependencia bloqueada no debe dar de alta otros vínculos.
    for (const connectorId of plan.removed) {
      const link = plan.links.find(item => valueOf(item, 'connectorId') === connectorId);
      const result = !link ? { deleted: true } : deletionPendingOf(link) ? { deleted: false }
        : await api.raw<{ deleted: boolean }>(`/api/applications/${plan.applicationId}/connectors/${connectorId}`, { method: 'DELETE' });
      if (!result.deleted) pending++;
      acceptConnector(connectorId, !result.deleted);
    }
    for (const connectorId of plan.added) {
      if (!plan.links.some(link => valueOf(link, 'connectorId') === connectorId)) {
        await api.create(`applications/${plan.applicationId}/connectors`, { connectorId });
      }
      acceptConnector(connectorId, true);
    }
    return pending;
  }

  return { prepareConnectorChanges, saveConnectorChanges };
}
