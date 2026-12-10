import { createContext, useContext, type PropsWithChildren } from 'react';
import { useCampaigns } from '../hooks/useCampaigns';

type CampaignsContextValue = ReturnType<typeof useCampaigns>;
const CampaignsContext = createContext<CampaignsContextValue | null>(null);

export function CampaignsProvider({ children }: PropsWithChildren) { return <CampaignsContext.Provider value={useCampaigns()}>{children}</CampaignsContext.Provider>; }
export function useCampaignsContext() { const value = useContext(CampaignsContext); if (!value) throw new Error('useCampaignsContext debe usarse dentro de CampaignsProvider.'); return value; }
