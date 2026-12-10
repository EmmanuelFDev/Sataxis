import { useTechnicalAccessScopeSelectCatalog } from '@/features/catalog/hooks/useTechnicalAccessScopeSelectCatalog';

export interface BusinessApplicationSelectCatalogOption {
  value: string;
  label: string;
  description?: string;
}

export function useBusinessApplicationSelectCatalog(selectedId: string, enabled: boolean = true) {
  return useTechnicalAccessScopeSelectCatalog('applications', selectedId, enabled);
}
