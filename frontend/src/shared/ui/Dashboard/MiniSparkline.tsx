import { cn } from "@/lib/utils";

export interface MiniSparklineProps {
  /** Puntos numéricos de la serie temporal (ej. [10, 14, 18, 12, 24, 28, 32]) */
  data: number[];
  /** Color de la línea y el gradiente */
  tone?: "emerald" | "rose" | "blue" | "amber" | "zinc";
  /** Altura del gráfico en píxeles (por defecto 36) */
  height?: number;
  /** Mostrar gradiente de relleno */
  showArea?: boolean;
  className?: string;
}

const TONE_CONFIG = {
  emerald: {
    stroke: "#10b981",
    stopColor: "#10b981",
  },
  rose: {
    stroke: "#f43f5e",
    stopColor: "#f43f5e",
  },
  blue: {
    stroke: "#3b82f6",
    stopColor: "#3b82f6",
  },
  amber: {
    stroke: "#f59e0b",
    stopColor: "#f59e0b",
  },
  zinc: {
    stroke: "#71717a",
    stopColor: "#71717a",
  },
};

/**
 * MiniSparkline: Gráfico SVG ultraligero de curva suave para métricas y tendencias.
 * Cero dependencias externas, adaptativo y con gradiente sutil.
 */
export function MiniSparkline({
  data,
  tone = "emerald",
  height = 36,
  showArea = true,
  className,
}: MiniSparklineProps) {
  if (!data || data.length < 2) return null;

  const min = Math.min(...data);
  const max = Math.max(...data);
  const range = max - min === 0 ? 1 : max - min;

  const width = 120;
  const paddingY = 4;
  const usableHeight = height - paddingY * 2;

  // Normalizar coordenadas
  const points = data.map((val, idx) => {
    const x = (idx / (data.length - 1)) * width;
    const y = height - paddingY - ((val - min) / range) * usableHeight;
    return { x, y };
  });

  // Generar curva Bezier suave
  const linePath = points.reduce((acc, point, i, arr) => {
    if (i === 0) return `M ${point.x},${point.y}`;
    const prev = arr[i - 1];
    const cpX = (prev.x + point.x) / 2;
    return `${acc} C ${cpX},${prev.y} ${cpX},${point.y} ${point.x},${point.y}`;
  }, "");

  const areaPath = `${linePath} L ${width},${height} L 0,${height} Z`;

  const gradientId = `sparkline-grad-${tone}-${Math.random().toString(36).slice(2, 7)}`;
  const cfg = TONE_CONFIG[tone];

  return (
    <div className={cn("w-full overflow-hidden select-none", className)}>
      <svg
        viewBox={`0 0 ${width} ${height}`}
        className="w-full h-auto overflow-visible"
        style={{ height: `${height}px` }}
        preserveAspectRatio="none"
      >
        <defs>
          <linearGradient id={gradientId} x1="0" y1="0" x2="0" y2="1">
            <stop offset="0%" stopColor={cfg.stopColor} stopOpacity="0.25" />
            <stop offset="100%" stopColor={cfg.stopColor} stopOpacity="0.0" />
          </linearGradient>
        </defs>

        {showArea && <path d={areaPath} fill={`url(#${gradientId})`} />}

        <path
          d={linePath}
          fill="none"
          stroke={cfg.stroke}
          strokeWidth="1.75"
          strokeLinecap="round"
          strokeLinejoin="round"
        />
      </svg>
    </div>
  );
}

export default MiniSparkline;
