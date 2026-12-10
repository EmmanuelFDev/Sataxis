import React from 'react';
import Button from '@/components/ui/AxisButton/Button';
import { cn } from '@/lib/utils';
import { SplitLayoutContext } from './SplitLayoutContext';

export interface DetailPanelFooterProps {
  onSave?: () => void;
  onCancel?: () => void;
  cancelLabel?: string;
  saveLabel?: string;
  showSave?: boolean;
  isSaving?: boolean;
  disabled?: boolean;
  saveDisabled?: boolean;
  className?: string;
  extraActions?: React.ReactNode;
}

/**
 * Reusable standardized footer for DetailPanel, EditableDetailPanel and CreateDetailPanel.
 * Single Responsibility: Renders form action buttons pinned at the bottom with a standardized top border.
 */
export function DetailPanelFooter({
  onSave,
  onCancel,
  cancelLabel = 'Cancelar',
  saveLabel = 'Guardar cambios',
  showSave = true,
  isSaving = false,
  disabled = false,
  saveDisabled = false,
  className = '',
  extraActions,
}: DetailPanelFooterProps) {
  const splitLayout = React.useContext(SplitLayoutContext);
  const pageOwnsScroll = splitLayout?.isNavigatedView ?? false;

  return (
    <div
      className={cn(
        'w-full shrink-0 border-t border-soft px-4 py-3',
        pageOwnsScroll && 'mt-auto',
        className
      )}
    >
      <div className="flex items-center justify-end gap-3 w-full">
        {extraActions}
        {onCancel && (
          <Button
            type="button"
            variant="noStyle"
            size="md"
            onClick={() => onCancel()}
            disabled={disabled || isSaving}
            className="text-xs font-semibold text-slate-600 hover:text-slate-900 transition-colors px-2 cursor-pointer disabled:opacity-50"
          >
            {cancelLabel}
          </Button>
        )}
        {showSave && (
          <Button
            type="submit"
            variant="primary"
            size="md"
            disabled={disabled || saveDisabled || isSaving}
            onClick={
              onSave
                ? (e) => {
                    const form = (e.currentTarget as HTMLElement).closest('form');
                    if (!form) {
                      e.preventDefault();
                      onSave();
                    }
                  }
                : undefined
            }
          >
            {isSaving ? 'Guardando...' : saveLabel}
          </Button>
        )}
      </div>
    </div>
  );
}

export default DetailPanelFooter;
