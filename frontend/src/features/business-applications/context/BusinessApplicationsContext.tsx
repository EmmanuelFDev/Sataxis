import { createContext, type ReactNode, useContext } from 'react';
import { useBusinessApplicationsController, type BusinessApplicationsController } from '../hooks/useBusinessApplicationsController';
import type { ActiveTab } from '../domain/businessApplicationModel';

const BusinessApplicationsContext = createContext<BusinessApplicationsController | null>(null);

export function BusinessApplicationsProvider({ initialTab, pageSize = 10, children }: { initialTab: ActiveTab; pageSize?: number; children: ReactNode }) {
  const controller = useBusinessApplicationsController(initialTab, pageSize);
  return <BusinessApplicationsContext.Provider value={controller}>{children}</BusinessApplicationsContext.Provider>;
}

export function useBusinessApplications() {
  const controller = useContext(BusinessApplicationsContext);
  if (!controller) throw new Error('useBusinessApplications debe utilizarse dentro de BusinessApplicationsProvider.');
  return controller;
}
