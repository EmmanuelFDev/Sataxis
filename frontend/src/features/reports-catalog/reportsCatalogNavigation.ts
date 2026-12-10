export interface CertificationReportNavigationContext {
  runId: string;
  certificationId: string;
  certificationName: string;
}

export interface ReportsCatalogNavigationState {
  templateCode?: string;
  certification?: {
    id: string;
    name: string;
    runId: string;
  };
}

export function certificationReportNavigation(context: CertificationReportNavigationContext) {
  return {
    to: '/reports/view',
    state: {
      templateCode: 'CERT_CAMPAIGN_RESULTS',
      certification: {
        id: context.certificationId.trim(),
        name: context.certificationName.trim(),
        runId: context.runId.trim(),
      },
    } satisfies ReportsCatalogNavigationState,
  };
}

export function readReportsCatalogNavigationState(value: unknown): ReportsCatalogNavigationState | null {
  if (!value || typeof value !== 'object') return null;
  const navigation = value as ReportsCatalogNavigationState & {
    reportContext?: { runId?: unknown; campaignId?: unknown; campaignName?: unknown };
  };
  const templateCode = typeof navigation.templateCode === 'string'
    ? navigation.templateCode.trim().toUpperCase()
    : '';
  const context = navigation.certification;
  if (context && typeof context === 'object') {
    const runId = typeof context.runId === 'string' ? context.runId.trim() : '';
    const id = typeof context.id === 'string' ? context.id.trim() : '';
    const name = typeof context.name === 'string' ? context.name.trim() : '';
    if (runId || id) {
      return {
        ...(templateCode ? { templateCode } : {}),
        certification: { id, name, runId },
      };
    }
  }

  const legacyContext = navigation.reportContext;
  if (!legacyContext || typeof legacyContext !== 'object') {
    return templateCode ? { templateCode } : null;
  }

  const runId = typeof legacyContext.runId === 'string' ? legacyContext.runId.trim() : '';
  const campaignId = typeof legacyContext.campaignId === 'string' ? legacyContext.campaignId.trim() : '';
  const campaignName = typeof legacyContext.campaignName === 'string' ? legacyContext.campaignName.trim() : '';
  if (!runId && !campaignId) return templateCode ? { templateCode } : null;

  return {
    ...(templateCode ? { templateCode } : {}),
    certification: { runId, id: campaignId, name: campaignName },
  };
}
