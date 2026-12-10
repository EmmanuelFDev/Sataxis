import React, { useState } from 'react';
import { Check, Copy } from 'lucide-react';
import { cn } from '@/lib/utils';
import { UiTooltip } from '@/components/tooltip/tooltip';

export interface CopyButtonProps {
  /** Texto o contenido que se copiará al portapapeles */
  text: string;
  /** Etiqueta cuando está en reposo (opcional) */
  label?: string;
  /** Etiqueta cuando ya fue copiado (opcional) */
  copiedLabel?: string;
  /** Si debe mostrar el texto junto al icono (por defecto true si se pasa label) */
  showText?: boolean;
  /** Duración en milisegundos del estado copiado (por defecto 2000) */
  duration?: number;
  /** Tooltip a mostrar en hover */
  tooltipText?: string;
  /** Tamaño del botón */
  size?: 'xs' | 'sm' | 'md';
  /** Clases CSS adicionales */
  className?: string;
  /** Callback al copiar */
  onCopy?: () => void;
}

/**
 * Componente genérico CopyButton del sistema de diseño SATAxis:
 * Permite copiar texto al portapapeles sin colores verdes ni bordes alterados.
 * Mantiene la sobriedad visual del sistema alternando limpiamente el icono de Copy a Check.
 */
export function CopyButton({
  text,
  label = 'Copiar',
  copiedLabel = 'Copiado',
  showText = true,
  duration = 2000,
  tooltipText,
  size = 'xs',
  className,
  onCopy,
}: CopyButtonProps) {
  const [copied, setCopied] = useState(false);

  const handleCopy = async (e: React.MouseEvent) => {
    e.stopPropagation();
    try {
      await navigator.clipboard.writeText(text);
      setCopied(true);
      onCopy?.();
      setTimeout(() => setCopied(false), duration);
    } catch (err) {
      console.error('Error al copiar al portapapeles:', err);
    }
  };

  const sizeClasses = {
    xs: 'px-2 py-1 text-[11px] gap-1',
    sm: 'px-2.5 py-1 text-xs gap-1.5',
    md: 'px-3 py-1.5 text-xs gap-2',
  }[size];

  const iconSizes = {
    xs: 'size-3',
    sm: 'size-3.5',
    md: 'size-4',
  }[size];

  const buttonContent = (
    <button
      type="button"
      onClick={handleCopy}
      aria-label={copied ? copiedLabel : label}
      className={cn(
        'inline-flex items-center justify-center font-medium font-sans rounded-md border border-soft bg-transparent text-secondary-color hover:text-primary-color hover:bg-zinc-200/70 dark:hover:bg-zinc-800 transition-colors cursor-pointer select-none',
        sizeClasses,
        className
      )}
    >
      {copied ? (
        <Check className={cn(iconSizes, 'shrink-0 text-primary-color stroke-[2.5]')} />
      ) : (
        <Copy className={cn(iconSizes, 'shrink-0')} />
      )}
      {showText && <span>{copied ? copiedLabel : label}</span>}
    </button>
  );

  if (tooltipText) {
    return (
      <UiTooltip text={copied ? copiedLabel : tooltipText} side="top">
        {buttonContent}
      </UiTooltip>
    );
  }

  return buttonContent;
}

export default CopyButton;
