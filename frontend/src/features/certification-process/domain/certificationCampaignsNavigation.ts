import type { EntityId } from '@/shared/entityId';

export interface CertificationCampaignsRouteState {
  filterCampaignId?: string;
  filterRunId?: string;
  campaignName?: string;
  runId?: string;
  runTab?: 'summary' | 'findings' | 'incidents' | 'item';
  certificationItemId?: string;
}

export interface CertificationCampaignEditorRouteState {
  campaignId: string;
  mode: 'view' | 'edit' | 'clone';
}

export interface CertificationCampaignCreateRouteState {
  mode: 'create';
}

/**
 * Contrato de navegación interna de certificación:
 * - `campaignId` identifica la definición/configuración de una campaña.
 * - `runId` identifica una ejecución concreta e histórica.
 *
 * Los IDs viajan en `location.state`, nunca en la URL. Mantener builders
 * separados evita reutilizar el UUID de campaña como si fuera el UUID de una
 * ejecución, aunque ambos sean `EntityId` en transporte.
 */
export function certificationCampaignExecutionsNavigation(
  campaignId: EntityId,
  campaignName?: string,
) {
  return {
    to: '/certification-campaigns',
    state: {
      filterCampaignId: String(campaignId),
      ...(campaignName?.trim() ? { campaignName: campaignName.trim() } : {}),
    } satisfies CertificationCampaignsRouteState,
  } as const;
}

export function certificationRunNavigation(runId: EntityId) {
  return {
    to: '/certification-campaigns',
    state: { runId: String(runId) } satisfies CertificationCampaignsRouteState,
  } as const;
}

export function certificationItemNavigation(runId: EntityId, itemId: EntityId) {
  return {
    to: '/certification-campaigns',
    state: { runId: String(runId), runTab: 'item', certificationItemId: String(itemId) } satisfies CertificationCampaignsRouteState,
  } as const;
}

export function certificationCampaignEditorNavigation(
  campaignId: EntityId,
  mode: CertificationCampaignEditorRouteState['mode'] = 'edit',
) {
  return {
    to: '/certification-process',
    state: {
      campaignId: String(campaignId),
      mode,
    } satisfies CertificationCampaignEditorRouteState,
  } as const;
}

export function certificationCampaignCreateNavigation() {
  return {
    to: '/certification-process',
    state: { mode: 'create' } satisfies CertificationCampaignCreateRouteState,
  } as const;
}

export function readCertificationCampaignsRouteState(
  value: unknown,
): CertificationCampaignsRouteState | null {
  if (!value || typeof value !== 'object' || Array.isArray(value)) return null;

  const record = value as Record<string, unknown>;
  const filterCampaignId =
    typeof record.filterCampaignId === 'string' && record.filterCampaignId.trim()
      ? record.filterCampaignId.trim()
      : typeof record.filterCampaignId === 'number'
        ? String(record.filterCampaignId)
        : typeof record.campaignId === 'string' && record.campaignId.trim()
          ? record.campaignId.trim()
          : typeof record.campaignId === 'number'
            ? String(record.campaignId)
            : undefined;

  const campaignName =
    typeof record.campaignName === 'string' && record.campaignName.trim()
      ? record.campaignName.trim()
      : undefined;

  const filterRunId =
    typeof record.filterRunId === 'string' && record.filterRunId.trim()
      ? record.filterRunId.trim()
      : typeof record.filterRunId === 'number'
        ? String(record.filterRunId)
        : undefined;

  const runId =
    typeof record.runId === 'string' && record.runId.trim()
      ? record.runId.trim()
      : typeof record.runId === 'number'
        ? String(record.runId)
        : undefined;

  if (!filterCampaignId && !filterRunId && !runId) return null;

  const certificationItemId = runId && record.runTab === 'item' && typeof record.certificationItemId === 'string' && record.certificationItemId.trim()
    ? record.certificationItemId.trim() : undefined;
  const runTab = record.runTab === 'incidents' || record.runTab === 'findings' || record.runTab === 'summary' || record.runTab === 'item' && certificationItemId
    ? record.runTab : undefined;
  return { filterCampaignId, filterRunId, campaignName, runId, ...(runTab ? { runTab } : {}), ...(certificationItemId ? { certificationItemId } : {}) };
}
