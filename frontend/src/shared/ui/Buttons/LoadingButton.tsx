import { type ButtonHTMLAttributes, type ReactNode } from "react";
import { Loader2 } from "lucide-react";
import { type VariantProps } from "class-variance-authority";
import { buttonVariants } from "@/components/ui/button";
import { cn } from "@/lib/utils";
import { useAntiFlicker, type UseAntiFlickerOptions } from "@/shared/hooks/useAntiFlicker";

export interface LoadingButtonProps
  extends ButtonHTMLAttributes<HTMLButtonElement>,
    VariantProps<typeof buttonVariants>,
    UseAntiFlickerOptions {
  /** Estado de carga */
  loading?: boolean;
  /** Texto opcional que acompaña al spinner durante la carga */
  loadingText?: string;
  /** Tamaño del spinner Loader2 (por defecto 'size-4') */
  spinnerSizeClassName?: string;
  /** Habilitar/deshabilitar la protección anti-flicker (por defecto true) */
  antiFlicker?: boolean;
  /** Contenido del botón */
  children?: ReactNode;
}

/**
 * Componente LoadingButton con protección Anti-Flicker y animación `Loader2`.
 *
 * - Si la petición termina rápido (< delayMs), el loader nunca parpadea.
 * - Si se muestra, completa un tiempo mínimo (minDurationMs) antes de desaparecer.
 * - Preserva el ancho exacto del botón sin transformar el tamaño al alternar el loader.
 */
export function LoadingButton({
  loading = false,
  loadingText,
  spinnerSizeClassName = "size-4",
  antiFlicker = true,
  delayMs = 180,
  minDurationMs = 600,
  disabled,
  children,
  className,
  variant = "default",
  size = "default",
  type = "button",
  ...props
}: LoadingButtonProps) {
  const isAntiFlickerLoading = useAntiFlicker(loading, {
    delayMs,
    minDurationMs,
  });

  const shouldShowLoader = antiFlicker ? isAntiFlickerLoading : loading;
  const isDisabled = disabled || loading || shouldShowLoader;

  return (
    <button
      type={type}
      disabled={isDisabled}
      aria-busy={shouldShowLoader}
      className={cn(
        buttonVariants({ variant, size }),
        "relative select-none transition-all cursor-pointer disabled:cursor-not-allowed disabled:opacity-60",
        className
      )}
      {...props}
    >
      {/* Contenido original: se vuelve invisible durante loading para preservar el ancho exacto */}
      <span
        className={cn(
          "inline-flex items-center justify-center gap-2 transition-opacity duration-150",
          shouldShowLoader && "invisible opacity-0"
        )}
      >
        {children}
      </span>

      {/* Overlay con Loader2 animado centrado */}
      {shouldShowLoader && (
        <span
          className="absolute inset-0 flex items-center justify-center gap-2 animate-in fade-in duration-150 text-current"
          aria-hidden="true"
        >
          <Loader2 className={cn("animate-spin shrink-0", spinnerSizeClassName)} />
          {loadingText && (
            <span className="text-xs font-medium truncate">{loadingText}</span>
          )}
        </span>
      )}
    </button>
  );
}

export default LoadingButton;
