import { ShieldAlert } from 'lucide-react';
import { useNavigate } from 'react-router-dom';
import RiskStatusCard, {
  type RiskLevel,
} from '@/shared/ui/Dashboard/RiskStatusCard';
import type { DashboardSeverityItem } from '../domain/types/dashboardViewModels';

interface DashboardDeviationRiskCardProps {
  items: DashboardSeverityItem[] | null;
  isLoading?: boolean;
}

const SEVERITY_PRESENTATION: ReadonlyArray<{
  severity: DashboardSeverityItem['severity'];
  level: RiskLevel;
  singular: string;
  plural: string;
}> = [
    { severity: 'Critical', level: 'critical', singular: 'crítico', plural: 'críticos' },
    { severity: 'High', level: 'high', singular: 'alto', plural: 'altos' },
    { severity: 'Medium', level: 'medium', singular: 'medio', plural: 'medios' },
    { severity: 'Low', level: 'low', singular: 'bajo', plural: 'bajos' },
  ];

/** Resumen accionable de los desvíos abiertos, agrupados por severidad. */
export function DashboardDeviationRiskCard({
  items,
  isLoading = false,
}: DashboardDeviationRiskCardProps) {
  const navigate = useNavigate();

  if (isLoading || !items) {
    return <div className="h-52 rounded-3xl bg-zinc-900 animate-pulse" />;
  }

  const counts = new Map(items.map((item) => [item.severity, item.count]));
  const total = items.reduce((sum, item) => sum + item.count, 0);
  const openDeviations = () => navigate('/accessdeviations');

  return (
    <RiskStatusCard
      icon={<ShieldAlert className="text-lime-300 w-4 h-4" />}
      title="Desvíos pendientes"
      summary={
        total > 0
          ? `${total} ${total === 1 ? 'desvío pendiente' : 'desvíos pendientes'}`
          : 'Sin desvíos pendientes'
      }
      items={SEVERITY_PRESENTATION.map(({ severity, level, singular, plural }) => {
        const count = counts.get(severity) ?? 0;
        return {
          level,
          label: `${count} ${count === 1 ? singular : plural}`,
          amount: count,
        };
      })}
      actionLabel="Revisar desvíos"
      onAction={openDeviations}
    />
  );
}

export default DashboardDeviationRiskCard;
