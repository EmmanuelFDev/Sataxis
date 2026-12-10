import { useEffect, useState } from "react";
import { api } from "../../../services/api";
import { buildPartialUpdate } from "@/shared/api/partialUpdate";
import { useToastNotification } from "@/shared/hooks/useToastNotification";
import type { EntityId } from "@/shared/entityId";
import { agileExpirationSourceLabels, type AgileExpirationPolicy, type AgileExpirationSourceType } from "../agileExpirationPolicyTypes";
import { confirmFormSubmission } from '@/shared/forms/confirmFormSubmission';
import { useResourcePermission } from '@/features/auth/AuthContext';

type AgileExpirationPolicyResponse = Omit<AgileExpirationPolicy, "sourceId"> & { sourceId: string | null };

function mapPolicies(items: AgileExpirationPolicyResponse[]): AgileExpirationPolicy[] {
  return items.map(item => ({ ...item, sourceId: item.sourceId ? (item.sourceId as EntityId) : null }));
}

export function useAgileExpirationPolicies() {
  const canRead = useResourcePermission('Configuration.Read');
  const canManage = useResourcePermission('ActionGovernancePolicy.ManageAgileExpiration');
  const [policies, setPolicies] = useState<AgileExpirationPolicy[]>([]);
  const [busy, setBusy] = useState(false);
  const { notifyError, notifyInformation, notifySuccess } = useToastNotification();

  useEffect(() => {
    if (!canRead) return;
    const controller = new AbortController();
    void load(controller.signal);
    return () => controller.abort();
  }, [canRead]);

  async function load(signal?: AbortSignal) {
    setBusy(true);
    try {
      const result = await api.raw<AgileExpirationPolicyResponse[]>("/api/accesschangetasks/agileexpirationpolicies", { signal });
      if (signal?.aborted) return;
      setPolicies(Array.isArray(result) ? mapPolicies(result) : []);
    } catch (err) {
      if (signal?.aborted) return;
      notifyError(err, "No se pudieron cargar las políticas de vencimiento Agile");
    } finally {
      if (!signal?.aborted) setBusy(false);
    }
  }

  async function save(sourceType: AgileExpirationSourceType, sourceId: EntityId | null, policy: string, noticeDays: number, graceDays: number, before: AgileExpirationPolicy | null): Promise<AgileExpirationPolicy | null> {
    if (!canRead || !canManage) return null;
    try {
      const suffix = sourceId ? `/${sourceId}` : "";
      if (!before && !sourceId) throw new Error("Recargue la política antes de editarla.");
      if (before && (before.sourceType !== sourceType || before.sourceId !== sourceId))
        throw new Error("La versión original corresponde a otra política.");
      const values = { policy, noticeDays, graceDays };
      const payload = before ? buildPartialUpdate(
        { policy: before.policy, noticeDays: before.noticeDays, graceDays: before.graceDays }, values, before.rowVersion,
      ) : { rowVersion: "AAAAAAAAAAA=", ...values };
      if (!payload) { notifyInformation("No hay cambios en la política de vencimiento."); return before; }
      if (!await confirmFormSubmission(before ? 'edit' : 'create', {
        title: 'Guardar política de vencimiento', confirmLabel: 'Guardar',
        message: `¿Guardar la política de vencimiento de ${agileExpirationSourceLabels[sourceType]}?`,
      })) return null;
      setBusy(true);
      const saved = await api.raw<AgileExpirationPolicyResponse>(`/api/accesschangetasks/agileexpirationpolicies/${sourceType}${suffix}`, {
        method: before ? "PATCH" : "PUT",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify(payload),
      });
      notifySuccess(sourceId ? "Excepción de vencimiento guardada." : "Política de vencimiento guardada.");
      const result = mapPolicies([saved])[0];
      setPolicies(current => current.some(item => item.sourceType === sourceType && item.sourceId === sourceId)
        ? current.map(item => item.sourceType === sourceType && item.sourceId === sourceId ? result : item)
        : [...current, result]);
      return result;
    } catch (err) {
      notifyError(err, "No se pudo guardar la política de vencimiento");
      return null;
    } finally {
      setBusy(false);
    }
  }

  async function remove(sourceType: AgileExpirationSourceType, sourceId: EntityId): Promise<boolean> {
    if (!canRead || !canManage) return false;
    try {
      if (!await confirmFormSubmission('edit', { title: 'Quitar excepción de vencimiento',
        confirmLabel: 'Eliminar', message: '¿Quitar esta excepción de vencimiento Agile?' })) return false;
      setBusy(true);
      await api.raw(`/api/accesschangetasks/agileexpirationpolicies/${sourceType}/${sourceId}`, {
        method: "DELETE" });
      notifySuccess("Excepción de vencimiento eliminada.");
      const result = await api.raw<AgileExpirationPolicyResponse[]>("/api/accesschangetasks/agileexpirationpolicies");
      setPolicies(Array.isArray(result) ? mapPolicies(result) : []);
      return true;
    } catch (err) {
      notifyError(err, "No se pudo eliminar la excepción de vencimiento");
      return false;
    } finally {
      setBusy(false);
    }
  }

  return { policies: canRead ? policies : [], canRead, canManage, busy, save, remove };
}
