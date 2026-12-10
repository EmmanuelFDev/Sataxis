import type { TechnicalAccessDestination, TechnicalAccessItem } from './technicalAccessTypes';

/** Destinos declarados completos; un filtro del catálogo nunca recorta este conjunto. */
export function collectTechnicalAccessDestinations(items: readonly TechnicalAccessItem[]): TechnicalAccessDestination[] {
  const destinations = new Map<string, TechnicalAccessDestination>();
  for (const item of items) {
    const own = item.materializationMode !== 'LogicalContainer'
      && item.businessApplicationId && item.connectorId && item.technicalPlatformId
      && item.applicationName && item.connectorName && item.technicalPlatformName
      ? [{ businessApplicationId: item.businessApplicationId, applicationName: item.applicationName,
        connectorId: item.connectorId, connectorName: item.connectorName,
        technicalPlatformId: item.technicalPlatformId, technicalPlatformName: item.technicalPlatformName }]
      : [];
    for (const destination of [...own, ...(item.destinations ?? [])])
      destinations.set(`${destination.businessApplicationId}:${destination.connectorId}`, destination);
  }
  return [...destinations.values()].sort((a, b) => a.applicationName.localeCompare(b.applicationName, 'es')
    || a.connectorName.localeCompare(b.connectorName, 'es'));
}

export function technicalAccessDestinationsLabel(item: TechnicalAccessItem): string {
  return collectTechnicalAccessDestinations([item])
    .map(destination => `${destination.applicationName} · ${destination.connectorName}`).join('; ')
    || (item.materializationMode === 'LogicalContainer' ? 'Sin destinos en su composición' : '');
}
