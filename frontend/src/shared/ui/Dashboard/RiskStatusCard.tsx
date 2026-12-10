import { Sparkle as SparkleIcon } from "lucide-react";
import type { ReactNode } from "react";
import PulsingDotField, { type DotSizePreset, type PulseSpeedPreset } from "./PulsingDotField";

export type RiskLevel = "critical" | "high" | "medium" | "low";

const LEVEL_COLOR: Record<RiskLevel, string> = {
    critical: "bg-rose-500",
    high: "bg-amber-500",
    medium: "bg-yellow-400",
    low: "bg-blue-400",
};

export interface RiskItem {
    level: RiskLevel;
    label: string;
    amount?: number;
}

export interface RiskStatusCardProps {
    icon?: ReactNode;
    title: string;
    summary: string;
    items: RiskItem[];
    actionLabel: string;
    onAction?: () => void;
    /** Preset de tamaño: 'pequeño' | 'normal' | 'grande' (o 'small' | 'normal' | 'large') */
    size?: DotSizePreset;
    /** Preset de velocidad: 'lento' | 'normal' | 'rápido' (o 'slow' | 'normal' | 'fast') */
    speed?: PulseSpeedPreset;
    /** Multiplicador numérico de velocidad (ej. 2 = doble de rápido, 0.5 = mitad) */
    speedMultiplier?: number;
    /** Tamaño del punto en px (sobrescribe preset) */
    dotSize?: number;
    /** Espaciado entre puntos en px (sobrescribe preset) */
    dotSpacing?: number;
    /** Color de los puntos */
    dotColor?: string;
}

export default function RiskStatusCard({
    icon = <SparkleIcon className="text-lime-300 w-4 h-4" />,
    title,
    summary,
    items,
    actionLabel,
    onAction,
    size = "small",
    speed = "normal",
    speedMultiplier,
    dotSize,
    dotSpacing,
    dotColor = "#858585ff",
}: RiskStatusCardProps) {
    return (
        <PulsingDotField
            size={size}
            speed={speed}
            speedMultiplier={speedMultiplier}
            dotSize={dotSize}
            dotSpacing={dotSpacing}
            dotColor={dotColor}
            backgroundColor="#000000"
            className="rounded-3xl"
        >
            <section className="p-6 flex flex-col gap-2">
                <div className="flex gap-4 items-center">
                    {icon}
                    <div className="text-white font-semibold text-lg">{title}</div>
                </div>

                <div className="text-white text-lg font-medium">{summary}</div>

                <div className="flex flex-col gap-1 pb-3">
                    {items.map((item, i) => {
                        if (item.amount !== undefined && item.amount <= 0) return null;

                        return (
                            <div key={i} className="flex items-center gap-1.5">
                                <div className={`w-2.5 h-2.5 rounded-full ${LEVEL_COLOR[item.level]}`} />
                                <div className="text-zinc-400 text-sm rounded-xl w-full h-5">
                                    {item.label}
                                </div>
                            </div>
                        );
                    })}
                </div>

                <div className="flex justify-between items-center gap-1">
                    <button
                        onClick={onAction}
                        className="bg-lime-300 cursor-pointer text-black font-medium text-sm h-8 rounded-xl squircle px-2 py-0.5"
                    >
                        {actionLabel}
                    </button>
                    {/* <button
                        onClick={onDetails}
                        className="flex items-center gap-1 bg-transparent"
                    >
                        <ArrowUpRight className="w-4 h-4 text-white" />
                        <span className="text-white font-medium text-sm">{detailsLabel}</span>
                    </button> */}
                </div>
            </section>
        </PulsingDotField>
    );
}
