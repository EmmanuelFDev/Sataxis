import { useContext, useEffect, useRef } from "react";
import { SplitLayoutContext } from "@/shared/ui/SplitLayout/SplitLayoutContext";
import { Link, useNavigate } from "react-router-dom";
import { AlertTriangle, Shield, ShieldCheck } from "lucide-react";
import { CreateDetailPanel } from "@/shared/ui/SplitLayout/CreateDetailPanel";
import { EditableDetailPanel } from "@/shared/ui/SplitLayout/EditableDetailPanel";
import { DetailPanel } from "@/shared/ui/SplitLayout/DetailPanel";
import { WorkerPill } from "@/shared/ui/WorkerPill/WorkerPill";
import type { OperationalAlertItem } from "@/shared/ui/OperationalAlerts";
import type { TechnicalAccessItem } from "@/features/catalog/technicalAccessTypes";
import type { FunctionalAccessController } from "../hooks/useFunctionalAccessCatalog";
import {
  FunctionalPermissionForm,
  FunctionalRoleForm,
} from "./FunctionalAccessForms";
import { FullscreenFormHeader } from '@/shared/ui/FullscreenFormHeader';

interface Props {
  controller: FunctionalAccessController;
  item?: TechnicalAccessItem;
  creating?: boolean;
  onClose?: () => void;
  onDelete?: () => void;
  canEdit?: boolean;
  canEditProfile?: boolean;
  canChangeComposition?: boolean;
  canConfigureOperations?: boolean;
  canChangeStatus?: boolean;
}

export function FunctionalAccessDetailPane({
  controller: access,
  item,
  creating = false,
  onClose,
  onDelete,
  canEdit = true, canEditProfile = true, canChangeComposition = true, canConfigureOperations = true, canChangeStatus = true,
}: Props) {
  // El controlador vive fuera del layout: registrar aquí protege tanto su cruz como la navegación del manager.
  const layout = useContext(SplitLayoutContext);
  const navigate = useNavigate();
  const closeGuard = useRef<() => Promise<boolean>>(async () => true);
  closeGuard.current = async () =>
    access.saving || access.form.isSaving || access.connectorLoading || access.requestingReason
      ? false
      : access.form.handleCancel();
  useEffect(() => {
    layout?.registerBeforeClose(() => closeGuard.current());
    return () => layout?.registerBeforeClose(null);
  }, [layout]);
  const editing =
    (creating || access.form.isEditing) && !access.definitionBlocked;
  const operationalAlertItems: OperationalAlertItem[] = access.modelChangeTaskId
    ? [{
        id: 'model-change-proposal',
        taskId: String(access.modelChangeTaskId),
        iconOrAbbreviation: <AlertTriangle className="h-3.5 w-3.5" />,
        title: 'Propuesta del modelo pendiente',
        subtitle: (
          <Link
            to="/access-change-tasks"
            state={{ modelTaskId: String(access.modelChangeTaskId), mode: 'view' }}
            onClick={async event => {
              if (event.ctrlKey || event.metaKey || event.shiftKey || event.altKey || event.button !== 0) return;
              event.preventDefault();
              if (await closeGuard.current()) {
                navigate('/access-change-tasks', {
                  state: { modelTaskId: String(access.modelChangeTaskId), mode: 'view' },
                });
              }
            }}
          >
            <WorkerPill>Consultar propuesta del modelo</WorkerPill>
          </Link>
        ),
        variant: 'amber',
      }]
    : [];
  const formProps = {
    ...access,
    saving: access.saving || access.form.isSaving || access.connectorLoading || access.requestingReason,
    isEditing: editing && canEdit,
    canEditProfile, canChangeComposition, canConfigureOperations, canChangeStatus,
    errors: access.form.fieldErrors,
    governedOperations: access.governedOperations,
    pendingOperations: access.pendingOperations,
    operationalAlertItems,
    beforeTaskNavigate: () => closeGuard.current(),
  };
  const body = (
    <div className="flex flex-col flex-1 min-h-0 w-full">
      <FullscreenFormHeader
        title={(access.kind === 'technicalRole'
          ? access.form.formData.technicalRoleDraft.name
          : access.form.formData.technicalPermissionDraft.name)
          || (access.kind === 'technicalRole' ? 'Rol Técnico' : 'Permiso Técnico')}
        description={access.kind === 'technicalRole'
          ? 'Definición, composición y operaciones del Rol Técnico.'
          : 'Definición y operaciones del Permiso Técnico.'}
        icon={access.kind === 'technicalRole' ? <Shield size={20} /> : <ShieldCheck size={20} />}
      />
      {access.connectorLoading && (
        <p role="status" className="px-4 py-2 text-sm text-placeholder-color">
          Cargando capacidades del Conector...
        </p>
      )}
      {access.kind === "technicalRole" ? (
        <FunctionalRoleForm {...formProps} />
      ) : (
        <FunctionalPermissionForm {...formProps} />
      )}
    </div>
  );
  const onSave = async () => {
    if (!canEdit || access.savePermissionDenied) return false;
    const saved = await access.submit();
    // La propuesta ya fue aceptada. Cerrar sin repetir la guarda del borrador
    // mientras React todavía puede conservar el estado de guardado anterior.
    if (saved) onClose?.();
    return saved;
  };
  if (
    access.loading ||
    access.mode === "blank" ||
    (!creating && access.selectedId !== item?.id)
  )
    return <DetailPanel.Loading message="Cargando definición..." />;
  if (creating)
    return (
      <CreateDetailPanel
        fillAvailableHeight
        closeOnSave={false}
        onSave={onSave}
        savePermissionDenied={!canEdit || access.savePermissionDenied}
        isSaving={
          access.saving || access.form.isSaving || access.connectorLoading || access.requestingReason
        }
        onCancel={async () => {
          if (await closeGuard.current()) onClose?.();
        }}
      >
        {body}
      </CreateDetailPanel>
    );
  return (
    <EditableDetailPanel saveLabel="Guardar"
      item={item}
      isError={Boolean(access.loadError) && !access.form.hasUnsavedChanges}
      errorMessage={access.loadError}
      isEditing={editing}
      onIsEditingChange={access.form.setIsEditing}
      canEdit={canEdit}
      savePermissionDenied={access.savePermissionDenied}
      editDisabled={access.definitionBlocked}
      canDelete={Boolean(onDelete) && !access.definitionBlocked}
      onDelete={onDelete}
      editTooltip={
        access.definitionBlocked
          ? "Hay una propuesta del modelo en curso."
          : undefined
      }
      onSave={onSave}
      closeOnSave={!onClose}
      onCancel={() => closeGuard.current()}
      isSaving={
        access.saving || access.form.isSaving || access.connectorLoading || access.requestingReason
      }
      fillAvailableHeight
      showFooter
    >
      {() => body}
    </EditableDetailPanel>
  );
}
