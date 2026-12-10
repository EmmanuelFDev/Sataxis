import type { ListTechnicalAccessCatalogRequest } from './technicalAccessRepository';
import type { TechnicalAccessItem, TechnicalAccessPage } from './technicalAccessTypes';
import { normalizeSearchText } from '@/shared/utils/textSearch';

/** Catálogo de una Aplicación aún no persistida, con las mismas restricciones del selector. */
export function technicalAccessDraftPage(
  items: TechnicalAccessItem[],
  { page, pageSize, search, businessApplicationId, connectorId, selectedIds = [] }: ListTechnicalAccessCatalogRequest,
): TechnicalAccessPage {
  const term = normalizeSearchText(search);
  const matches = items.filter(item =>
    (!businessApplicationId || item.businessApplicationId === businessApplicationId)
    && (!connectorId || item.connectorId === connectorId)
    && ['Active', 'Activo', ''].includes(item.status)
    && [item.name, item.code, item.description, item.applicationName, item.connectorName, item.technicalPlatformName]
      .some(value => normalizeSearchText(value).includes(term)));
  return {
    items: matches.slice((page - 1) * pageSize, page * pageSize),
    total: matches.length,
    selectedTotal: matches.filter(item => selectedIds.includes(item.id)).length,
    page,
    pageSize,
  };
}
