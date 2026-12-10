import { useEffect, useLayoutEffect, useRef, useState } from 'react';
import { ApiError } from '@/services/api';
import { confirmDiscardUnsavedChanges } from '@/shared/forms/confirmDiscardUnsavedChanges';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { useModelReasonPolicies, type ModelReasonOperation } from '@/shared/governed-operations/useModelReasonPolicies';
import { useUnsavedChangesBeforeUnload } from '@/shared/hooks/useUnsavedChangesBeforeUnload';
import { useFreshDetailRead } from '@/shared/hooks/useFreshDetailRead';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import { useSplitLayout } from '@/shared/ui/SplitLayout/SplitLayoutContext';
import { EditableDetailPanel } from '@/shared/ui/SplitLayout/EditableDetailPanel';
import { CreateDetailPanel } from '@/shared/ui/SplitLayout/CreateDetailPanel';
import type { TechnicalPlatform } from '../api/technicalPlatformContracts';
import { technicalPlatformDraftFrom, technicalPlatformPayload, type TechnicalPlatformDraft } from '../domain/technicalPlatformModel';
import type { TechnicalPlatformsController } from '../hooks/useTechnicalPlatforms';
import { TechnicalPlatformForm } from './TechnicalPlatformForm';

interface Props { controller: TechnicalPlatformsController; item?: TechnicalPlatform; creating?: boolean; }
export function TechnicalPlatformDefinition({ controller, item, creating = false }: Props) {
  const query = controller.detailQuery;
  const fresh = useFreshDetailRead(creating ? null : item?.id, query);
  const platform = creating ? null : fresh.data;
  const layout = useSplitLayout();
  const { notifyWarning, notifyError } = useToastNotification();
  const [baseline, setBaseline] = useState<TechnicalPlatform | null>(null);
  const [draft, setDraft] = useState(() => technicalPlatformDraftFrom());
  const [operationReason, setOperationReason] = useState('');
  const resolveReasonPolicies = useModelReasonPolicies('TechnicalPlatform');
  const [errors, setErrors] = useState<Partial<Record<keyof TechnicalPlatformDraft, string>>>({});
  const [busy, setBusy] = useState(false);
  const busyRef = useRef(false);
  const discardPromise = useRef<Promise<boolean> | null>(null);
  const wasEditing = useRef(false);
  const editing = creating || controller.manager.isEditing;
  const loaded = creating || (Boolean(platform) && !query.isPlaceholderData && !fresh.isLoading);
  const blocked = Boolean(query.isError || platform?.deletionPending || platform?.governedOperations.some(hasActiveGovernedOperationWork));
  const canEdit = creating ? controller.permissions.create : Boolean(platform && controller.canEdit(platform));
  useEffect(() => {
    if (loaded && blocked && editing && !wasEditing.current) {
      controller.manager.setIsEditing(false);
      notifyWarning('Hay un cambio gobernado en curso. Podés consultar la definición.');
    }
  }, [loaded, blocked, editing, controller.manager.setIsEditing, notifyWarning]);
  useEffect(() => {
    // Una nueva respuesta puede actualizar el seguimiento, pero no el borrador ni su versión original.
    if (!creating && platform && loaded && (!editing || !wasEditing.current || !baseline)) {
      setBaseline(platform); setDraft(technicalPlatformDraftFrom(platform)); setOperationReason(''); setErrors({});
    }
    wasEditing.current = editing && loaded;
  }, [platform, loaded, editing, creating, baseline]);
  const definitionChanged = JSON.stringify(technicalPlatformPayload(draft)) !==
    JSON.stringify(technicalPlatformPayload(technicalPlatformDraftFrom(baseline)));
  const dirty = editing && (definitionChanged || operationReason !== '');
  const dirtyRef = useRef(dirty);
  useUnsavedChangesBeforeUnload(dirty, busy || controller.saving);
  dirtyRef.current = dirty;
  async function discard() {
    if (busyRef.current || controller.saving) return false;
    if (discardPromise.current) return discardPromise.current;
    if (!dirtyRef.current) return true;
    discardPromise.current = confirmDiscardUnsavedChanges();
    const accepted = await discardPromise.current.finally(() => { discardPromise.current = null; });
    if (accepted) {
      dirtyRef.current = false;
      setDraft(technicalPlatformDraftFrom(baseline)); setOperationReason(''); setErrors({});
    }
    return accepted;
  }
  const guard = useRef(discard);
  guard.current = discard;
  useLayoutEffect(() => {
    if (layout.detailOpen === false) return;
    layout.registerBeforeClose(() => guard.current());
    return () => layout.registerBeforeClose(null);
  }, [layout.registerBeforeClose, layout.detailOpen]);
  useEffect(() => {
    if (!query.error) return;
    if (!(query.error instanceof ApiError) || query.error.status !== 404) {
      notifyError(query.error, 'No se pudo cargar la plataforma técnica');
      if (!dirtyRef.current) void controller.manager.closeModal(true);
      return;
    }
    notifyWarning('La plataforma técnica ya no está disponible. Su eliminación fue aplicada.');
    if (!dirtyRef.current) void controller.manager.closeModal(true);
  }, [query.error, controller.manager.closeModal, notifyWarning, notifyError]);
  async function submit() {
    if (busyRef.current || !loaded || blocked || !canEdit) return false;
    const nextErrors: typeof errors = {};
    if (!draft.code.trim()) nextErrors.code = 'Ingresá un código.';
    if (!draft.name.trim()) nextErrors.name = 'Ingresá un nombre.';
    else if (draft.name.trim().length > 180) nextErrors.name = 'El nombre admite hasta 180 caracteres.';
    if (!draft.type.trim()) nextErrors.type = 'Seleccioná un tipo.';
    setErrors(nextErrors);
    if (Object.keys(nextErrors).length) return false;
    if (!creating && !dirty) { await controller.manager.closeModal(true); return false; }
    if (!creating && !definitionChanged) {
      notifyWarning('No hay cambios en la definición para guardar. Se conserva el Motivo del borrador.');
      return false;
    }
    const operations: ModelReasonOperation[] = [];
    if (creating || baseline?.creationPending) operations.push('Create');
    else {
      const { status, ...definition } = technicalPlatformPayload(draft);
      const { status: originalStatus, ...originalDefinition } = technicalPlatformPayload(technicalPlatformDraftFrom(baseline));
      if (JSON.stringify(definition) !== JSON.stringify(originalDefinition)) operations.push('UpdateAttributes');
      if (status !== originalStatus) operations.push(status === 'Active' ? 'Activate' : 'Deactivate');
    }
    const reasonPolicy = resolveReasonPolicies(operations);
    if (!reasonPolicy) {
      notifyWarning('No se pudo resolver la política de Motivo. Se conserva el borrador.');
      return false;
    }
    busyRef.current = true; setBusy(true);
    try {
      const reason = await confirmOperationReason(creating ? 'create' : 'edit', reasonPolicy, operationReason, setOperationReason);
      if (reason === null) return false;
      const saved = await controller.save({ ...technicalPlatformPayload(draft), operationReason: reason }, creating ? null : baseline);
      if (!saved) return false;
      dirtyRef.current = false;
      setBaseline(saved); setDraft(technicalPlatformDraftFrom(saved)); setOperationReason('');
      await controller.manager.closeModal(true);
      return false;
    } finally { busyRef.current = false; setBusy(false); }
  }
  const body = <TechnicalPlatformForm draft={draft} onChange={setDraft} platform={platform}
    beforeTaskNavigate={discard}
    editable={editing && loaded && !blocked && !busy && canEdit}
    canChangeStatus={creating || (baseline ? controller.canToggleStatus(baseline) : false)} errors={errors} />;
  if (creating) return <CreateDetailPanel onSave={submit} closeOnSave={false} isSaving={busy}
    onCancel={async () => { if (await discard()) await controller.manager.closeModal(true); }}
    saveLabel="Crear" fillAvailableHeight>{body}</CreateDetailPanel>;
  return <EditableDetailPanel item={platform} isLoading={!loaded && !query.isError}
    isEditing={editing} onIsEditingChange={controller.manager.setIsEditing}
    canEdit={canEdit} editDisabled={blocked || !loaded} editTooltip={blocked ? 'Hay un cambio gobernado en curso' : undefined}
    onSave={submit} onCancel={discard} isSaving={busy || controller.saving} closeOnSave={false}
    saveLabel="Guardar" onDelete={item => controller.remove(item)}
    canDelete={controller.permissions.delete && controller.deleteReady && !blocked && !busy && !dirty && controller.pendingId === null}
    fillAvailableHeight>{() => body}</EditableDetailPanel>;
}
