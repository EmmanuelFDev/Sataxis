import { cn } from "@/lib/utils";
import { Pill } from "@/shared/ui/Pill/Pill";
import { AlertTriangle, ArrowUpRight } from "lucide-react";
import { Link } from "react-router-dom";

export interface CampaignDecisionFunnelCardProps {
  title?: string;
  campaignName: string;
  campaignCode?: string;
  dueDate?: string;
  daysRemaining?: number;
  totalItems: number;
  approvedItems: number;
  revokedItems: number;
  exceptionItems: number;
  pendingItems: number;
  highRiskItems?: number;
  to?: string;
  className?: string;
}

/**
 * CampaignDecisionFunnelCard: Desglose de decisiones y mesa de trabajo para la campaña activa de certificación.
 * Barra apilada por tipo de decisión (Aprobados, Revocados, Excepciones, Pendientes) con alertas de riesgo.
 */
export function CampaignDecisionFunnelCard({
  title = "Mesa de Decisión de Campaña",
  campaignName,
  campaignCode,
  dueDate: _dueDate,
  daysRemaining,
  totalItems,
  approvedItems,
  revokedItems,
  exceptionItems,
  pendingItems,
  highRiskItems = 0,
  to,
  className,
}: CampaignDecisionFunnelCardProps) {
  const safeTotal = Math.max(1, totalItems);
  const approvedPct = Math.round((approvedItems / safeTotal) * 100);
  const revokedPct = Math.round((revokedItems / safeTotal) * 100);
  const exceptionPct = Math.round((exceptionItems / safeTotal) * 100);
  const pendingPct = Math.max(0, 100 - (approvedPct + revokedPct + exceptionPct));

  return (
    <div className={cn("flex flex-col select-none", className)}>
      {/* Header */}
      <div className="flex items-start justify-between gap-2 pb-2.5 mb-3 border-b border-zinc-200/80 dark:border-zinc-800">
        <div>
          <div className="flex items-center gap-2">
            <h3 className="text-sm font-semibold tracking-tight text-zinc-900 dark:text-zinc-100 m-0">
              {title}
            </h3>
            {campaignCode && (
              <span className="text-[10px] font-mono font-medium text-zinc-400 bg-zinc-100  px-1.5 py-0.5 rounded">
                {campaignCode}
              </span>
            )}
          </div>
          <p className="text-xs font-medium text-zinc-600 dark:text-zinc-300 m-0 mt-0.5 truncate">
            {campaignName}
          </p>
        </div>

        <div className="flex items-center gap-2 shrink-0">
          {daysRemaining !== undefined && (
            <Pill
              showIcon
              glowColor={daysRemaining <= 3 ? "rose" : daysRemaining <= 7 ? "amber" : "slate"}
            >
              {daysRemaining === 1 ? "Vence mañana" : `Vence en ${daysRemaining} días`}
            </Pill>
          )}

          {to && (
            <Link
              to={to}
              className="text-xs font-medium text-zinc-500 hover:text-zinc-900 dark:hover:text-zinc-100 flex items-center gap-0.5 no-underline"
            >
              <span>Detalle</span>
              <ArrowUpRight className="w-3.5 h-3.5" />
            </Link>
          )}
        </div>
      </div>

      {/* Stacked Proportional Bar */}
      <div className="w-full my-2">
        <div className="w-full h-2 rounded-full overflow-hidden flex bg-zinc-100  gap-0.5 p-0.5">
          {approvedPct > 0 && (
            <div
              style={{ width: `${approvedPct}%` }}
              title={`Aprobados: ${approvedItems} (${approvedPct}%)`}
              className="h-full rounded-full bg-emerald-500 transition-all duration-500"
            />
          )}
          {revokedPct > 0 && (
            <div
              style={{ width: `${revokedPct}%` }}
              title={`Revocados: ${revokedItems} (${revokedPct}%)`}
              className="h-full rounded-full bg-rose-500 transition-all duration-500"
            />
          )}
          {exceptionPct > 0 && (
            <div
              style={{ width: `${exceptionPct}%` }}
              title={`Excepciones: ${exceptionItems} (${exceptionPct}%)`}
              className="h-full rounded-full bg-amber-500 transition-all duration-500"
            />
          )}
          {pendingPct > 0 && (
            <div
              style={{ width: `${pendingPct}%` }}
              title={`Pendientes: ${pendingItems} (${pendingPct}%)`}
              className="h-full rounded-full bg-zinc-300 dark:bg-zinc-600 transition-all duration-500"
            />
          )}
        </div>
      </div>

      {/* 4 Decision Categories Breakdown */}
      <div className="grid grid-cols-2 sm:grid-cols-4 gap-2 pt-3">
        {/* Approved */}
        <div className="flex flex-col py-1">
          <div className="flex items-center gap-1.5 text-xs text-zinc-500 dark:text-zinc-400">
            <span className="w-2 h-2 rounded-full bg-emerald-500 shrink-0" />
            <span>Aprobados</span>
          </div>
          <div className="flex items-baseline gap-1 mt-0.5 font-bold text-sm text-zinc-900 dark:text-zinc-100">
            <span>{approvedItems}</span>
            <span className="text-[10px] font-normal text-zinc-400">({approvedPct}%)</span>
          </div>
        </div>

        {/* Revoked */}
        <div className="flex flex-col py-1">
          <div className="flex items-center gap-1.5 text-xs text-zinc-500 dark:text-zinc-400">
            <span className="w-2 h-2 rounded-full bg-rose-500 shrink-0" />
            <span>Revocados</span>
          </div>
          <div className="flex items-baseline gap-1 mt-0.5 font-bold text-sm text-zinc-900 dark:text-zinc-100">
            <span>{revokedItems}</span>
            <span className="text-[10px] font-normal text-zinc-400">({revokedPct}%)</span>
          </div>
        </div>

        {/* Exceptions */}
        <div className="flex flex-col py-1">
          <div className="flex items-center gap-1.5 text-xs text-zinc-500 dark:text-zinc-400">
            <span className="w-2 h-2 rounded-full bg-amber-500 shrink-0" />
            <span>Excepciones</span>
          </div>
          <div className="flex items-baseline gap-1 mt-0.5 font-bold text-sm text-zinc-900 dark:text-zinc-100">
            <span>{exceptionItems}</span>
            <span className="text-[10px] font-normal text-zinc-400">({exceptionPct}%)</span>
          </div>
        </div>

        {/* Pending */}
        <div className="flex flex-col py-1">
          <div className="flex items-center gap-1.5 text-xs text-zinc-500 dark:text-zinc-400">
            <span className="w-2 h-2 rounded-full bg-zinc-400 dark:bg-zinc-500 shrink-0" />
            <span>Pendientes</span>
          </div>
          <div className="flex items-baseline gap-1 mt-0.5 font-bold text-sm text-zinc-900 dark:text-zinc-100">
            <span>{pendingItems}</span>
            <span className="text-[10px] font-normal text-zinc-400">({pendingPct}%)</span>
          </div>
        </div>
      </div>

      {/* High Risk Banner / Alert */}
      {highRiskItems > 0 && (
        <div className="mt-3 pt-2.5 border-t border-zinc-100 dark:border-zinc-800 flex items-center justify-between text-xs text-rose-600 ">
          <div className="flex items-center gap-1.5">
            <AlertTriangle className="w-3.5 h-3.5 shrink-0" />
            <span className="font-medium">
              {highRiskItems} cuentas con permisos críticos o riesgo alto
            </span>
          </div>
          <span className="text-[11px] underline cursor-pointer">Revisar prioritarias</span>
        </div>
      )}
    </div>
  );
}

export default CampaignDecisionFunnelCard;
