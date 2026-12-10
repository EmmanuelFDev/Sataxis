import { useEffect, useRef, useState, type MouseEvent } from "react";
import { RotateCw } from "lucide-react";
import { TooltipIconButton } from "@/components/TooltipIconButton";
import { cn } from "@/lib/utils";

const INITIAL_LOADING_ANIMATION_DELAY_MS = 450;

export interface RefreshButtonProps {
  onRefresh?: () => void;
  onClick?: (event: MouseEvent<HTMLButtonElement>) => void;
  loading?: boolean;
  size?: "xs" | "sm" | "md";
  label?: string;
  loadingLabel?: string;
  className?: string;
  disabled?: boolean;
}

/**
 * Botón estandarizado de Actualizar / Refrescar con tooltip, estado de carga
 * y animación de giro, unificado con TooltipIconButton.
 */
export function RefreshButton({
  onRefresh,
  onClick,
  loading = false,
  size = "xs",
  label = "Actualizar",
  loadingLabel = "Actualizando...",
  className = "",
  disabled = false,
}: RefreshButtonProps) {
  const [animating, setAnimating] = useState(false);
  const [showInitialLoadingAnimation, setShowInitialLoadingAnimation] = useState(false);
  const timerRef = useRef<ReturnType<typeof setTimeout> | null>(null);
  const completedInitialLoadRef = useRef(!loading);

  const isBusy = loading || animating;
  const showLoadingAnimation = animating
    || (loading && (completedInitialLoadRef.current || showInitialLoadingAnimation));

  const handleRefresh = (event: MouseEvent<HTMLButtonElement>) => {
    if (isBusy || disabled) return;

    setAnimating(true);
    if (timerRef.current) clearTimeout(timerRef.current);
    timerRef.current = setTimeout(() => {
      setAnimating(false);
    }, 500);

    if (onClick) onClick(event);
    else onRefresh?.();
  };

  useEffect(() => {
    if (!loading) {
      completedInitialLoadRef.current = true;
      setShowInitialLoadingAnimation(false);
      return;
    }

    if (completedInitialLoadRef.current) return;

    const initialLoadingTimer = setTimeout(() => {
      setShowInitialLoadingAnimation(true);
    }, INITIAL_LOADING_ANIMATION_DELAY_MS);

    return () => clearTimeout(initialLoadingTimer);
  }, [loading]);

  useEffect(() => {
    return () => {
      if (timerRef.current) clearTimeout(timerRef.current);
    };
  }, []);

  const displayText = isBusy ? loadingLabel : label;

  return (
    <TooltipIconButton
      size={size}
      tooltipText={displayText}
      disabled={disabled || isBusy}
      onClick={handleRefresh}
      className={cn(
        "transition-all duration-150 text-secondary-color hover:text-primary-color",
        className
      )}
      aria-label={displayText}
    >
      <RotateCw
        className={cn(
          "size-4 shrink-0 transition-transform duration-300",
          showLoadingAnimation && "animate-spin text-primary-color"
        )}
      />
    </TooltipIconButton>
  );
}

export default RefreshButton;
