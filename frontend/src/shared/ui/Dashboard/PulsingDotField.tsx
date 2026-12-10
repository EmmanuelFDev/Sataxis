import React from "react";
import "./PulsingDotField.css";

export interface DotBlob {
  /** posicion del centro del blob, en % del contenedor */
  x: number;
  y: number;
  /** que tan grande es el area iluminada (mayor = mas extendida) */
  spread?: number;
  /** duracion del ciclo prende/apaga en segundos */
  duration?: number;
  /** delay negativo en segundos, para desincronizar el pulso entre blobs */
  delay?: number;
}

export type DotSizePreset = "small" | "normal" | "large" | "pequeño" | "grande";

export const DOT_SIZE_PRESETS: Record<DotSizePreset, { dotSize: number; dotSpacing: number }> = {
  small: { dotSize: 0.6, dotSpacing: 18 },
  pequeño: { dotSize: 0.6, dotSpacing: 18 },
  normal: { dotSize: 0.8, dotSpacing: 22 },
  large: { dotSize: 1.2, dotSpacing: 26 },
  grande: { dotSize: 1.2, dotSpacing: 26 },
};

export type PulseSpeedPreset = "slow" | "normal" | "fast" | "lento" | "rápido" | "rapido";

export const PULSE_SPEED_MULTIPLIERS: Record<PulseSpeedPreset, number> = {
  slow: 0.6,
  lento: 0.6,
  normal: 1,
  fast: 1.8,
  rápido: 1.8,
  rapido: 1.8,
};

export interface PulsingDotFieldProps {
  /** preset de tamaño de puntos: 'pequeño' | 'normal' | 'grande' (o 'small' | 'normal' | 'large') */
  size?: DotSizePreset;
  /** preset de velocidad de pulso: 'lento' | 'normal' | 'rápido' (o 'slow' | 'normal' | 'fast') */
  speed?: PulseSpeedPreset;
  /** multiplicador numérico de velocidad (ej. 2 = el doble de rápido, 0.5 = la mitad) */
  speedMultiplier?: number;
  /** color de fondo del contenedor */
  backgroundColor?: string;
  /** color de los puntos (base tenue y blobs brillantes usan el mismo color) */
  dotColor?: string;
  /** separacion entre puntos, en px (sobrescribe el preset si se especifica) */
  dotSpacing?: number;
  /** radio de cada punto, en px (sobrescribe el preset si se especifica) */
  dotSize?: number;
  /** opacidad de la grilla de fondo, siempre visible */
  baseOpacity?: number;
  /** blobs que se prenden y apagan. Si no se pasa, usa 3 por defecto */
  blobs?: DotBlob[];
  className?: string;
  /** contenido que va ARRIBA del fondo animado */
  children?: React.ReactNode;
}

const DEFAULT_BLOBS: DotBlob[] = [
  { x: 30, y: 35, spread: 45, duration: 7, delay: 0 },
  { x: 70, y: 65, spread: 42, duration: 9, delay: -3 },
  { x: 50, y: 80, spread: 30, duration: 6, delay: -1.5 },
];

/**
 * Grilla de puntos con "manchas" de luz que pulsan (prenden y apagan)
 * sobre un fondo de puntos tenue que siempre esta visible.
 *
 * El truco: cada blob es una copia de la MISMA grilla de puntos, pero
 * recortada con un mask-image radial grande y difuminado. Animar el
 * opacity del blob completo da el efecto de "se prende esa zona".
 */
export default function PulsingDotField({
  size = "normal",
  speed = "normal",
  speedMultiplier,
  backgroundColor = "#000000",
  dotColor = "#ffffff",
  dotSpacing,
  dotSize,
  baseOpacity = 0.18,
  blobs = DEFAULT_BLOBS,
  className = "",
  children,
}: PulsingDotFieldProps) {
  const preset = DOT_SIZE_PRESETS[size] ?? DOT_SIZE_PRESETS.normal;
  const resolvedDotSize = dotSize ?? preset.dotSize;
  const resolvedDotSpacing = dotSpacing ?? preset.dotSpacing;

  const speedFactor = speedMultiplier ?? (PULSE_SPEED_MULTIPLIERS[speed] ?? 1);

  const dotStyle: React.CSSProperties = {
    backgroundImage: `radial-gradient(circle, ${dotColor} ${resolvedDotSize}px, transparent ${
      resolvedDotSize + 0.6
    }px)`,
    backgroundSize: `${resolvedDotSpacing}px ${resolvedDotSpacing}px`,
  };

  return (
    <div
      className={`relative w-full h-full overflow-hidden ${className}`}
      style={{ backgroundColor }}
    >
      {/* capa base: grilla tenue, siempre visible */}
      <div
        className="absolute inset-0"
        style={{
          ...dotStyle,
          opacity: baseOpacity,
        }}
      />

      {/* blobs: misma grilla, brillante, recortada y pulsando */}
      {blobs.map((blob, i) => {
        const duration = (blob.duration ?? 7) / speedFactor;
        const delay = (blob.delay ?? 0) / speedFactor;

        return (
          <span
            key={i}
            className="dot-field-blob absolute inset-0"
            style={
              {
                ...dotStyle,
                WebkitMaskImage: `radial-gradient(circle at ${blob.x}% ${blob.y}%, black 0%, transparent ${blob.spread ?? 40}%)`,
                maskImage: `radial-gradient(circle at ${blob.x}% ${blob.y}%, black 0%, transparent ${blob.spread ?? 40}%)`,
                animationDuration: `${duration}s`,
                animationDelay: `${delay}s`,
              } as React.CSSProperties
            }
          />
        );
      })}

      {/* contenido, siempre arriba del fondo animado */}
      {children != null && (
        <div className="relative z-10 w-full h-full">{children}</div>
      )}
    </div>
  );
}
