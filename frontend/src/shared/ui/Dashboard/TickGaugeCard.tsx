import { useEffect, useState, type ReactNode } from 'react';
import { Link } from 'react-router-dom';
import { ArrowUpRight } from 'lucide-react';
import { useMotionValue, useSpring } from 'framer-motion';
import { cn } from '@/lib/utils';
import CountUp from '@/shared/ui/CountUp/CountUp';

export interface TickGaugeCardProps {
  /** Contenido del header; admite un título simple o un control contextual. */
  title: ReactNode;
  /** Porcentaje 0–100 */
  percentage: number;
  /** Texto debajo del número (e.g. "listo para enviar") */
  label?: string;
  /** Texto izquierdo del footer (e.g. nombre de entidad) */
  footerLabel?: ReactNode;
  /** Texto derecho del footer (e.g. "23 / 23 completados") */
  footerMeta?: ReactNode;
  /** Navegación del botón superior derecho */
  to?: string;
  /** Estado asociado a la entrada de React Router. */
  state?: unknown;
  /** Cantidad de ticks del gauge (default 52) */
  tickCount?: number;
  /** Color de fondo del card (clase Tailwind, default lime) */
  bgClassName?: string;
  /** Color de fondo cuando el porcentaje es 0 (clase Tailwind, default zinc-200) */
  zeroBgClassName?: string;
  /** Color de los ticks activos (clase Tailwind fill/stroke, default zinc-900) */
  activeTickColor?: string;
  /** Color de los ticks inactivos */
  inactiveTickColor?: string;
  /** Color de los ticks inactivos cuando el porcentaje es 0 */
  zeroInactiveTickColor?: string;
  className?: string;
}

export interface TickGaugeTheme {
  bgClassName: string;
  inactiveTickColor: string;
}

/** Tema canónico compartido por todos los gauges porcentuales del dashboard. */
export function getTickGaugeTheme(
  percentage: number,
  total: number,
  hasFailures = false
): TickGaugeTheme {
  if (hasFailures) {
    return {
      bgClassName: 'bg-rose-200',
      inactiveTickColor: '#fda4af',
    };
  }
  if (total === 0 || percentage === 0) {
    return {
      bgClassName: 'bg-zinc-200',
      inactiveTickColor: '#d4d4d8',
    };
  }
  if (percentage >= 80) {
    return {
      bgClassName: 'bg-lime-200',
      inactiveTickColor: '#a3e635',
    };
  }
  if (percentage >= 40) {
    return {
      bgClassName: 'bg-blue-200',
      inactiveTickColor: '#93c5fd',
    };
  }
  return {
    bgClassName: 'bg-amber-200',
    inactiveTickColor: '#fcd34d',
  };
}

/**
 * TickGaugeCard
 *
 * Card con fondo de color y semicírculo de ticks estilo "Package compliance".
 * Los ticks negros representan el porcentaje completado; el resto son tenues.
 * Totalmente agnóstico a los datos.
 */
export function TickGaugeCard({
  title,
  percentage,
  label,
  footerLabel,
  footerMeta,
  to,
  state,
  tickCount = 52,
  bgClassName = 'bg-lime-200',
  zeroBgClassName = 'bg-zinc-200',
  activeTickColor = '#18181b',   // zinc-900
  inactiveTickColor = '#a3e635', // lime-400 (un tono más oscuro que el fondo lime-200)
  zeroInactiveTickColor = '#d4d4d8', // zinc-300 (un tono más oscuro que el fondo zinc-200)
  className,
}: TickGaugeCardProps) {
  const safePct = Math.min(100, Math.max(0, percentage));
  const isZero = safePct === 0;
  const computedBgClassName = isZero ? zeroBgClassName : bgClassName;
  const computedInactiveTickColor = isZero ? zeroInactiveTickColor : inactiveTickColor;

  // Animación del gauge sincronizada con CountUp (mismos parámetros de damping y stiffness)
  const duration = 1.5;
  const damping = 20 + 40 * (1 / duration);
  const stiffness = 100 * (1 / duration);
  const motionValue = useMotionValue(0);
  const springValue = useSpring(motionValue, { damping, stiffness });
  const [animatedPct, setAnimatedPct] = useState(0);

  useEffect(() => {
    motionValue.set(safePct);
  }, [safePct, motionValue]);

  useEffect(() => {
    const unsubscribe = springValue.on('change', (latest: number) => {
      setAnimatedPct(Math.min(100, Math.max(0, latest)));
    });
    return () => unsubscribe();
  }, [springValue]);

  const activeTicks = Math.round((animatedPct / 100) * tickCount);

  // Geometría del SVG
  const viewW = 240;
  const viewH = 140;
  const cx = viewW / 2;
  const cy = viewH - 10; // centro en la parte baja
  const R = 104;          // radio exterior
  const tickLen = 16;     // longitud del tick
  const tickWidth = 2.8;  // grosor del tick

  // Generamos los ticks de izquierda (180°) a derecha (0°)
  const ticks = Array.from({ length: tickCount }, (_, i) => {
    const angleDeg = 180 - (i / (tickCount - 1)) * 180;
    const rad = (angleDeg * Math.PI) / 180;
    const x1 = cx + (R - tickLen) * Math.cos(rad);
    const y1 = cy - (R - tickLen) * Math.sin(rad);
    const x2 = cx + R * Math.cos(rad);
    const y2 = cy - R * Math.sin(rad);
    const isActive = i < activeTicks;
    return { x1, y1, x2, y2, isActive };
  });

  return (
    <div className='flex gap-3 flex-col'>
      <div className="flex items-center justify-between px-0">
        <div className="min-w-0 text-sm font-semibold text-primary-color tracking-tight">
          {title}
        </div>
        {to && (
          <Link
            to={to}
            state={state}
            className="flex items-center justify-center size-7 rounded-full bg-zinc-100 hover:bg-zinc-200 transition-colors"
          >
            <ArrowUpRight className="size-3.5 text-zinc-600" />
          </Link>
        )}
      </div>
      <div className={cn('flex flex-col gap-0 select-none rounded-2xl overflow-hidden', className)}>
        {/* Header — fuera del área verde */}

        {/* Cuerpo con el gauge y transición suave de fondo */}
        <div className={cn('flex flex-col transition-colors duration-500 ease-in-out', computedBgClassName)}>
          {/* SVG gauge */}
          <div className="flex items-center justify-center pt-2 pb-0">
            <svg
              viewBox={`0 0 ${viewW} ${viewH}`}
              className="w-full max-w-[240px]"
              style={{ overflow: 'visible' }}
              aria-hidden
            >
              {ticks.map((tick, idx) => (
                <line
                  key={idx}
                  x1={tick.x1}
                  y1={tick.y1}
                  x2={tick.x2}
                  y2={tick.y2}
                  stroke={tick.isActive ? activeTickColor : computedInactiveTickColor}
                  strokeWidth={tickWidth}
                  strokeLinecap="round"
                  className="transition-[stroke] duration-500 ease-in-out"
                />
              ))}
            </svg>
          </div>

          {/* Número centrado — superpuesto visualmente */}
          <div className="flex flex-col items-center -mt-14 mb-5 gap-0.5">
            <div className="flex items-end gap-0.5 leading-none">
              <CountUp
                to={safePct}
                from={0}
                duration={1.5}
                className="text-5xl font-black tracking-tight text-zinc-900"
              />
              <span className="text-xl font-bold text-zinc-700 mb-1">%</span>
            </div>
            {label && (
              <span className="text-xs font-medium text-zinc-700">
                {label}
              </span>
            )}
          </div>

          {/* Footer dentro del área verde */}
          {(footerLabel || footerMeta) && (
            <div className="flex items-center justify-between px-4 py-3 border-t border-black/10">
              {footerLabel && (
                <span className="text-xs font-semibold text-zinc-800 truncate">
                  {footerLabel}
                </span>
              )}
              {footerMeta && (
                <span className="text-xs text-zinc-700 font-medium whitespace-nowrap ml-2">
                  {footerMeta}
                </span>
              )}
            </div>
          )}
        </div>
      </div>

    </div>

  );
}

export default TickGaugeCard;
