import React, { type CSSProperties, type ReactNode } from 'react';
import { motion } from 'framer-motion';
import { X } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { ModalDialog } from './ModalDialog';
import { cn } from '@/lib/utils';
import { useAutoModalHeight } from '../SplitLayout/hooks/useAutoModalHeight';

import {
  resolveModalHeight,
  resolveModalMinHeight,
  resolveModalWidth,
  type SplitModalHeight,
  type SplitModalMinHeight,
  type SplitModalWidth,
} from '../SplitLayout/types';

export interface ActionModalStepView {
  title: ReactNode;
  subtitle?: ReactNode;
  headerContent?: ReactNode;
  headerActions?: ReactNode;
  children: ReactNode;
  footer?: ReactNode;
  onClose?: () => void;
  disabled?: boolean;
  isSubmitting?: boolean;
  modalWidth?: SplitModalWidth;
  modalHeight?: SplitModalHeight;
  modalMinHeight?: SplitModalMinHeight;
  bodyClassName?: string;
  ariaLabel?: string;
}

export interface ActionModalLayoutProps {
  open: boolean;
  onClose: () => void;
  title: ReactNode;
  subtitle?: ReactNode;
  headerContent?: ReactNode;
  headerActions?: ReactNode;
  children: ReactNode;
  footer?: ReactNode;
  isSubmitting?: boolean;
  disabled?: boolean;
  maxWidth?: string;
  modalHeight?: SplitModalHeight;
  modalMinHeight?: SplitModalMinHeight;
  modalWidth?: SplitModalWidth;
  className?: string;
  headerClassName?: string;
  bodyClassName?: string;
  footerClassName?: string;
  style?: CSSProperties;
  hasTabs?: boolean;
  onKeyDown?: React.KeyboardEventHandler<HTMLDivElement>;
  ariaLabel?: string;
  activeStepView?: ActionModalStepView | null;
}

/**
 * Layout unificado y agnóstico para diálogos modales de acción en formularios (DRY).
 * Encapsula la estructura canónica de:
 * 1. Encabezado con título y botón de cierre compacto 'X' a su misma altura, con subtítulo debajo.
 * 2. Cuerpo aislado para formularios sin etiquetas form padre que provoquen submits accidentales.
 * 3. Pie de diálogo (footer) con acciones de confirmación y cancelación.
 */
const MODAL_WIDTH_PIXELS_MAP: Record<string, number> = {
  compact: 672,
  standard: 768,
  medium: 896,
  wide: 1024,
  'extra-wide': 1152,
  sm: 640,
  md: 448,
  lg: 512,
  xl: 576,
  '2xl': 672,
  '3xl': 768,
  '4xl': 896,
  '5xl': 1024,
  '6xl': 1152,
  '7xl': 1280,
  small: 576,
  large: 1024,
};

const MAX_WIDTH_CLASS_PIXELS_MAP: Record<string, number> = {
  'max-w-sm': 384,
  'max-w-md': 448,
  'max-w-lg': 512,
  'max-w-xl': 576,
  'max-w-2xl': 672,
  'max-w-3xl': 768,
  'max-w-4xl': 896,
  'max-w-5xl': 1024,
  'max-w-6xl': 1152,
  'max-w-7xl': 1280,
};

function resolveActionModalWidthStyle(
  modalWidth?: SplitModalWidth,
  maxWidthClass?: string,
): CSSProperties | undefined {
  let px: number | undefined;
  if (typeof modalWidth === 'number') {
    px = modalWidth;
  } else if (modalWidth && MODAL_WIDTH_PIXELS_MAP[modalWidth]) {
    px = MODAL_WIDTH_PIXELS_MAP[modalWidth];
  } else if (!modalWidth && maxWidthClass) {
    const pxMatch = maxWidthClass.match(/\bw-\[(\d+)px\]/);
    if (pxMatch) {
      px = Number(pxMatch[1]);
    } else {
      for (const token of maxWidthClass.split(/\s+/)) {
        if (MAX_WIDTH_CLASS_PIXELS_MAP[token]) {
          px = MAX_WIDTH_CLASS_PIXELS_MAP[token];
          break;
        }
      }
    }
  }
  if (!px || !Number.isFinite(px) || px <= 0) return undefined;
  const responsive = `min(calc(100vw - 2.75rem), ${px}px)`;
  return { width: responsive, minWidth: responsive, maxWidth: responsive, flex: 'none' };
}

export function ActionModalLayout({
  open,
  onClose,
  title,
  subtitle,
  headerContent,
  headerActions,
  children,
  footer,
  isSubmitting = false,
  disabled = false,
  maxWidth = 'w-[480px]',
  modalHeight,
  modalMinHeight,
  modalWidth,
  className,
  headerClassName,
  bodyClassName,
  footerClassName,
  style,
  hasTabs = false,
  onKeyDown,
  ariaLabel,
  activeStepView,
}: ActionModalLayoutProps) {
  const effectiveModalHeight = activeStepView?.modalHeight ?? modalHeight;
  const effectiveModalMinHeight = activeStepView?.modalMinHeight ?? modalMinHeight;
  const effectiveModalWidth = activeStepView?.modalWidth ?? modalWidth;
  const effectiveOnClose = activeStepView?.onClose ?? onClose;
  const effectiveTitle = activeStepView ? activeStepView.title : title;
  const effectiveSubtitle = activeStepView ? activeStepView.subtitle : subtitle;
  const effectiveHeaderContent = activeStepView ? activeStepView.headerContent : headerContent;
  const effectiveHeaderActions = activeStepView ? activeStepView.headerActions : headerActions;
  const effectiveFooter = activeStepView ? activeStepView.footer : footer;
  const effectiveBodyClassName = activeStepView?.bodyClassName ?? bodyClassName;
  const effectiveDisabled = activeStepView ? Boolean(activeStepView.disabled) : disabled;
  const effectiveSubmitting = activeStepView ? Boolean(activeStepView.isSubmitting) : isSubmitting;
  const effectiveAriaLabel = activeStepView?.ariaLabel
    ?? (activeStepView ? undefined : ariaLabel)
    ?? (typeof effectiveTitle === 'string' ? effectiveTitle : undefined);

  const isAutoHeight = effectiveModalHeight === 'auto';
  const heightConfig = effectiveModalHeight ? resolveModalHeight(effectiveModalHeight) : undefined;
  const minHeightConfig = effectiveModalMinHeight !== undefined
    ? resolveModalMinHeight(effectiveModalMinHeight)
    : undefined;
  const widthConfig = effectiveModalWidth ? resolveModalWidth(effectiveModalWidth) : undefined;
  const canonicalWidthStyle = resolveActionModalWidthStyle(
    effectiveModalWidth,
    isAutoHeight ? maxWidth : undefined,
  );
  // Cuando animamos ancho + alto, evitamos clases Tailwind !important de ancho (`w-[480px]`, `max-w-*`)
  // para que no bloqueen la transición inline de `width`.
  const applyTailwindWidthClass = !(isAutoHeight && canonicalWidthStyle);

  const restoredStyle = {
    width: typeof canonicalWidthStyle?.width === 'string'
      ? canonicalWidthStyle.width
      : typeof widthConfig?.style?.width === 'string'
        ? widthConfig.style.width
        : undefined,
    minWidth: typeof canonicalWidthStyle?.minWidth === 'string' ? canonicalWidthStyle.minWidth : undefined,
    maxWidth: typeof canonicalWidthStyle?.maxWidth === 'string' ? canonicalWidthStyle.maxWidth : undefined,
    minHeight: typeof minHeightConfig?.style?.minHeight === 'string' ? minHeightConfig.style.minHeight : undefined,
  };

  const layoutKey = `${activeStepView ? 'step' : 'base'}:${restoredStyle.width ?? maxWidth}:${restoredStyle.minHeight ?? ''}`;
  const isWaitingExternalConfirmation = !activeStepView && isSubmitting;

  const { cardRef, headerRef, contentMeasureRef } = useAutoModalHeight({
    enabled: open && isAutoHeight && !isWaitingExternalConfirmation,
    transitionDurationMs: 220,
    easing: 'cubic-bezier(0.22, 1, 0.36, 1)',
    animateWidth: Boolean(isAutoHeight && canonicalWidthStyle),
    layoutKey,
    restoredStyle,
  });

  if (!open) return null;

  const isBusy = effectiveDisabled || effectiveSubmitting;

  return (
    <ModalDialog open={open} onClose={effectiveOnClose}>
      <div
        ref={cardRef}
        role="dialog"
        aria-label={effectiveAriaLabel}
        aria-modal="true"
        className={cn(
          'flex flex-col rounded-xl bg-white shadow-xl border border-soft overflow-hidden',
          applyTailwindWidthClass && 'w-full max-w-full',
          applyTailwindWidthClass && (widthConfig?.className ?? maxWidth),
          effectiveModalHeight && effectiveModalHeight !== 'auto' && heightConfig?.className,
          isAutoHeight && 'max-h-[90vh]',
          minHeightConfig?.className,
          className,
        )}
        style={{
          ...widthConfig?.style,
          ...canonicalWidthStyle,
          ...(effectiveModalHeight && effectiveModalHeight !== 'auto' ? heightConfig?.style : undefined),
          ...minHeightConfig?.style,
          ...style,
        }}
      >
        {/* Encabezado unificado */}
        <div
          ref={headerRef}
          className={cn(
            'flex flex-col gap-1 px-4 pt-3 shrink-0',
            hasTabs && !activeStepView ? 'pb-2' : 'pb-3 border-b border-soft',
            headerClassName,
          )}
        >
          <div className="flex items-center justify-between gap-2">
            {typeof effectiveTitle === 'string' ? (
              <h3 className="text-base font-semibold text-primary-color">{effectiveTitle}</h3>
            ) : (
              effectiveTitle
            )}
            <div className="flex shrink-0 items-center gap-1.5">
              {effectiveHeaderActions}
              <Button
                type="button"
                variant="ghost"
                size="sm"
                onClick={(e) => {
                  e.preventDefault();
                  e.stopPropagation();
                  effectiveOnClose();
                }}
                disabled={isBusy}
                className="size-6 p-0 rounded-md text-secondary-color hover:text-primary-color"
                title="Cerrar"
              >
                <X size={14} />
              </Button>
            </div>
          </div>
          {effectiveSubtitle && (
            <p className="text-xs text-secondary-color">
              {effectiveSubtitle}
            </p>
          )}
          {effectiveHeaderContent}
        </div>

        {/* Contenido / Cuerpo del modal */}
        <div
          ref={contentMeasureRef}
          onKeyDown={activeStepView ? undefined : onKeyDown}
          className={cn(
            'flex flex-col gap-4 px-4 pb-4 flex-1 min-h-0',
            hasTabs && !activeStepView ? 'pt-0' : 'pt-3',
            isAutoHeight && 'overflow-y-auto',
            effectiveBodyClassName,
          )}
        >
          {activeStepView ? (
            <>
              <div className="hidden" aria-hidden="true">{children}</div>
              <motion.div
                key={layoutKey}
                initial={{ opacity: 0, y: 4 }}
                animate={{ opacity: 1, y: 0 }}
                transition={{ duration: 0.18, delay: 0.04, ease: [0.22, 1, 0.36, 1] }}
                className="flex flex-col gap-4"
              >
                {activeStepView.children}
              </motion.div>
            </>
          ) : (
            children
          )}
        </div>

        {/* Pie de modal (footer) */}
        {effectiveFooter && (
          <div
            className={cn(
              'flex items-center justify-end gap-2 p-3 border-t border-soft shrink-0',
              footerClassName,
            )}
          >
            {effectiveFooter}
          </div>
        )}
      </div>
    </ModalDialog>
  );
}

export default ActionModalLayout;
