import { useState, useContext, useMemo, type ReactNode } from 'react';
import { Pencil, Trash2 } from 'lucide-react';
import { TooltipIconButton } from '@/components/TooltipIconButton';
import { useKeyboardShortcuts } from '@/shared/hooks/useKeyboardShortcuts';
import { SplitLayout } from './SplitLayout';
import { SplitLayoutContext } from './SplitLayoutContext';
import { DetailPanel } from './DetailPanel';

export interface EditableDetailPanelRenderProps<T> {
  isEditing: boolean;
  item: T;
}

export interface EditableDetailPanelProps<T> {
  item?: T | null;
  isLoading?: boolean;
  isError?: boolean;
  loadingMessage?: ReactNode;
  errorMessage?: ReactNode;
  title?: ReactNode;
  subtitle?: ReactNode;
  tags?: ReactNode;
  aside?: ReactNode | ((props: EditableDetailPanelRenderProps<T>) => ReactNode);
  onSave?: (item?: any) => Promise<boolean | void> | boolean | void;
  onCancel?: () => Promise<boolean | void> | boolean | void;
  onDelete?: (item: T) => Promise<boolean | void> | boolean | void;
  canDelete?: boolean;
  deleteTooltip?: string;
  canEdit?: boolean;
  editDisabled?: boolean;
  canSave?: boolean;
  savePermissionDenied?: boolean;
  editTooltip?: string;
  isSaving?: boolean;
  closeOnSave?: boolean;
  saveLabel?: string;
  defaultIsEditing?: boolean;
  isEditing?: boolean;
  onIsEditingChange?: (isEditing: boolean) => void;
  scrollable?: boolean;
  fillAvailableHeight?: boolean;
  noTopPadding?: boolean;
  bodyClassName?: string;
  showFooter?: boolean;
  children: (props: EditableDetailPanelRenderProps<T>) => ReactNode;
}

export function EditableDetailPanel<T>({
  item,
  isLoading = false,
  isError = false,
  loadingMessage,
  errorMessage,
  title = "",
  subtitle,
  tags,
  aside,
  onSave,
  onCancel,
  onDelete,
  canDelete = true,
  deleteTooltip,
  canEdit = true,
  editDisabled = false,
  canSave = true,
  savePermissionDenied = false,
  editTooltip,
  isSaving = false,
  closeOnSave = true,
  saveLabel = 'Guardar cambios',
  defaultIsEditing = false,
  isEditing: controlledIsEditing,
  onIsEditingChange,
  scrollable = false,
  fillAvailableHeight = false,
  noTopPadding,
  bodyClassName,
  showFooter: showFooterProp,
  children,
}: EditableDetailPanelProps<T>) {
  const [uncontrolledIsEditing, setUncontrolledIsEditing] = useState(defaultIsEditing);
  const splitCtx = useContext(SplitLayoutContext);

  const isEditing = controlledIsEditing !== undefined ? controlledIsEditing : uncontrolledIsEditing;
  const canStartEditing = canEdit && !editDisabled && !isSaving;
  const canSubmit = canEdit && !savePermissionDenied;

  const setIsEditing = (val: boolean | ((prev: boolean) => boolean)) => {
    const nextVal = typeof val === 'function' ? val(isEditing) : val;
    if (onIsEditingChange) {
      onIsEditingChange(nextVal);
    } else {
      setUncontrolledIsEditing(nextVal);
    }
  };

  // Atajo de teclado 'e' / 'E' para activar el modo edición si el panel está en modo lectura
  useKeyboardShortcuts(
    useMemo(
      () => ({
        e: () => {
          if (canStartEditing && !isEditing && !isLoading && !isError) {
            setIsEditing(true);
          }
        },
        E: () => {
          if (canStartEditing && !isEditing && !isLoading && !isError) {
            setIsEditing(true);
          }
        },
      }),
      [canStartEditing, isEditing, isLoading, isError, onIsEditingChange]
    )
  );

  const handleToggleEdit = () => {
    if (!canStartEditing) return;
    setIsEditing((prev) => !prev);
  };

  const handleCancel = async () => {
    let cancel = true;
    if (onCancel) {
      const res = await onCancel();
      if (res === false) cancel = false;
    }
    if (cancel) {
      if (isEditing) {
        setIsEditing(false);
      } else if (splitCtx?.onCloseDetail) {
        splitCtx.onCloseDetail();
      }
    }
  };

  async function handleSubmit(e: React.FormEvent) {
    e.preventDefault();
    if (!isEditing || !canSubmit || !canSave || isSaving) return;
    let success = true;
    if (onSave) {
      const res = await onSave(item);
      if (res === false) success = false;
    }
    if (success) {
      if (closeOnSave) {
        if (splitCtx?.onCloseDetail) {
          splitCtx.onCloseDetail();
        } else {
          setIsEditing(false);
        }
      } else {
        setIsEditing(false);
      }
    }
  }

  if (isLoading) {
    return <DetailPanel.Loading message={loadingMessage} />;
  }

  if (isError || !item) {
    return <DetailPanel.Error message={errorMessage} />;
  }

  const isModal = splitCtx?.layoutMode === 'modal' && !splitCtx?.isNavigatedView && !splitCtx?.isMaximized;
  const effectiveShowFooter = showFooterProp !== undefined ? showFooterProp : (isEditing || Boolean(isModal));

  const asideContent = typeof aside === 'function' ? aside({ isEditing, item }) : aside;
  const detailActionsKey = [
    isEditing ? 'editing' : 'view',
    canEdit ? 'editable' : 'edit-locked',
    editDisabled ? 'edit-disabled' : 'edit-enabled',
    canDelete ? 'deletable' : 'delete-locked',
    isSaving ? 'saving' : 'idle',
    onDelete ? 'with-delete' : 'without-delete',
    editTooltip ?? '',
    deleteTooltip ?? '',
  ].join('|');

  return (
    <>
      <SplitLayout.DetailActions key={detailActionsKey}>
        {!isEditing ? (
          <>
            {canEdit && <TooltipIconButton
              size="xs"
              tooltipText={editTooltip ?? (editDisabled ? 'Edición no disponible' : 'Editar (E)')}
              disabled={!canStartEditing}
              onClick={handleToggleEdit}
            >
              <Pencil className="size-4 shrink-0" />
            </TooltipIconButton>}
            {onDelete && item && (
              <TooltipIconButton
                size="xs"
                tooltipText={deleteTooltip ?? (canDelete ? 'Eliminar' : 'Eliminación no disponible')}
                disabled={!canDelete || isSaving}
                onClick={() => {
                  if (!canDelete) return;
                  void onDelete(item);
                }}
              /*className="hover:text-red-600 hover:bg-red-50 dark:hover:bg-red-950/30 transition-colors"*/
              >
                <Trash2 className="size-4 shrink-0" />
              </TooltipIconButton>
            )}
          </>
        ) : null}
      </SplitLayout.DetailActions>

      <DetailPanel onSubmit={handleSubmit} fillAvailableHeight={fillAvailableHeight}>
        {(title || subtitle || tags) && <DetailPanel.Header tags={tags}>
          {title && <DetailPanel.Title>{title}</DetailPanel.Title>}
          {subtitle && <DetailPanel.Subtitle>{subtitle}</DetailPanel.Subtitle>}
        </DetailPanel.Header>}

        <DetailPanel.Body
          aside={asideContent}
          scrollable={scrollable}
          fillAvailableHeight={fillAvailableHeight}
          noTopPadding={noTopPadding}
          className={bodyClassName}
        >
          {isEditing && !canSubmit && (
            <p role="status" className="shrink-0 px-4 py-2 text-sm text-secondary-color">
              Ya no tenés permiso para guardar estos cambios. Podés conservar el borrador mientras consultás la ficha.
            </p>
          )}
          {children({ isEditing, item })}
        </DetailPanel.Body>

        {effectiveShowFooter && (
          <DetailPanel.Footer
            onCancel={handleCancel}
            cancelLabel={isEditing ? 'Cancelar' : 'Cerrar'}
            saveLabel={saveLabel}
            showSave={isEditing && canSubmit}
            isSaving={isSaving}
            saveDisabled={!canSave}
          />
        )}
      </DetailPanel>
    </>
  );
}

export default EditableDetailPanel;
