import { DashboardListCard } from '@/shared/ui/Dashboard/DashboardListCard';
import { ChevronRight } from 'lucide-react';
import { Link } from 'react-router-dom';
import type { DashboardGovernanceData } from '../domain/types/dashboardViewModels';

interface DashboardGovernanceSectionProps {
  governance: DashboardGovernanceData | null;
  isLoading?: boolean;
}

/**
 * DashboardGovernanceSection: Columna de Gobierno y Cumplimiento (7 columnas).
 * 1. Campañas de certificación (con Drawer).
 * La severidad de desvíos se resume en la tarjeta ejecutiva superior.
 */
export function DashboardGovernanceSection({
  governance,
  isLoading = false,
}: DashboardGovernanceSectionProps) {
  if (isLoading || !governance) {
    return (
      <div className="flex flex-col gap-6 flex-1 min-w-0 animate-pulse select-none">
        <div className="h-4 bg-zinc-200  rounded w-48 mb-2" />
        <div className="space-y-3">
          {[1, 2, 3].map((i) => (
            <div key={i} className="h-10 bg-zinc-100  rounded-lg" />
          ))}
        </div>
      </div>
    );
  }

  return (
    <div className="flex flex-col gap-6 flex-1 min-w-0 h-full">
      {/* 1. Campañas de Certificación (con Drawer) */}
      <DashboardListCard
        className="h-full flex-1 flex flex-col"
        title="Campañas de certificación"
        count={governance.totalCampaigns}
        limit={5}
        enableDrawer={true}
        seeAllText="Ver listado"
        drawerTitle="Campañas de certificación"
        drawerSubtitle={`${governance.campaignItems.length} campañas recientes de ${governance.totalCampaigns} en el período de actividad`}
        drawerFooter={
          <Link
            to="/certification-process"
            className="text-xs font-medium text-secondary-color hover:text-primary-color transition-colors inline-flex items-center gap-1 cursor-pointer"
          >
            <span>Abrir campañas</span>
            <ChevronRight className="w-3.5 h-3.5" />
          </Link>
        }
        items={governance.campaignItems}
        emptyText="Sin campañas activas en el período de actividad"
      />
    </div>
  );
}

export default DashboardGovernanceSection;
