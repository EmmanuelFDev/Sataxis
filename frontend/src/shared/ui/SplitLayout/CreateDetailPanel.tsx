import { useContext, type ReactNode } from 'react';
import { DetailPanel } from './DetailPanel';
import { SplitLayoutContext } from './SplitLayoutContext';

export interface CreateDetailPanelProps {
  title?: ReactNode;
  subtitle?: ReactNode;
  tags?: ReactNode;
  aside?: ReactNode;
  onSave?: () => Promise<boolean | void> | boolean | void;
  onCancel?: () => void;
  isSaving?: boolean;
  canSave?: boolean;
  savePermissionDenied?: boolean;
  closeOnSave?: boolean;
  saveLabel?: string;
  cancelLabel?: string;
  scrollable?: boolean;
  fillAvailableHeight?: boolean;
  showFooter?: boolean;
  children: ReactNode;
}

export function CreateDetailPanel({
  title,
  subtitle,
  tags,
  aside,
  onSave,
  onCancel,
  isSaving = false,
  canSave = true,
  savePermissionDenied = false,
  closeOnSave = true,
  saveLabel = 'Crear',
  cancelLabel = 'Cancelar',
  scrollable = false,
  fillAvailableHeight = false,
  showFooter = true,
  children,
}: CreateDetailPanelProps) {
  const splitCtx = useContext(SplitLayoutContext);

  async function handleSubmit(e: React.FormEvent) {
    e.preventDefault();
    if (!canSave || savePermissionDenied || isSaving) return;
    let success = true;
    if (onSave) {
      const res = await onSave();
      if (res === false) success = false;
    }
    if (success && closeOnSave && splitCtx?.onCloseDetail) {
      splitCtx.onCloseDetail();
    }
  }

  const hasHeader = Boolean(title || subtitle || tags);

  return (
    <DetailPanel onSubmit={handleSubmit} fillAvailableHeight={fillAvailableHeight}>
      {hasHeader && (
        <DetailPanel.Header tags={tags}>
          {title && <DetailPanel.Title>{title}</DetailPanel.Title>}
          {subtitle && <DetailPanel.Subtitle>{subtitle}</DetailPanel.Subtitle>}
        </DetailPanel.Header>
      )}

      <DetailPanel.Body
        aside={aside}
        scrollable={scrollable}
        fillAvailableHeight={fillAvailableHeight}
      >
        {savePermissionDenied && (
          <p role="status" className="shrink-0 px-4 py-2 text-sm text-secondary-color">
            Ya no tenés permiso para crear con estos cambios. El borrador se conserva.
          </p>
        )}
        {children}
      </DetailPanel.Body>

      {showFooter && (
        <DetailPanel.Footer
          onCancel={onCancel ?? splitCtx?.onCloseDetail}
          cancelLabel={cancelLabel}
          saveLabel={saveLabel}
          showSave={!savePermissionDenied}
          saveDisabled={!canSave}
          isSaving={isSaving}
        />
      )}
    </DetailPanel>
  );
}

export default CreateDetailPanel;
