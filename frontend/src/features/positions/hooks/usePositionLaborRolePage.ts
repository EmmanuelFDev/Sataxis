import { useEffect, useMemo, useState, type FormEvent } from "react";
import { sataxisAlert } from "../../dialogs/SataxisDialogs";
import { confirmEntityDeletion } from "@/shared/deletion";
import { useDebouncedValue } from "../../../hooks/useDebouncedValue";
import {
  createPositionLaborRoleModel,
  deletePosition,
  getPositionLaborRoleModel,
  listPositions,
  updatePositionLaborRoleModel,
} from "../api/positionsRepository";
import {
  createEmptyPositionLaborRoleDraft,
  POSITION_LABOR_ROLE_PAGE_SIZE,
} from "../constants";
import {
  mapPositionLaborRoleDraftToPayload,
  mapPositionLaborRoleModelToDraft,
} from "../domain/mappers/positionLaborRoleMapper";
import type {
  PositionLaborRoleDraft,
  PositionLaborRoleListItem,
  PositionLaborRoleLookupItem,
  PositionLaborRolePageMode,
  PositionLaborRolePageResult,
} from "../domain/types/positionLaborRoleTypes";
import { getPositionLaborRoleValidationMessage } from "../domain/validators/positionLaborRoleValidator";
import type { EntityId } from "@/shared/entityId";
import { useActionExecutionPolicy } from "../../access-approval-policy/hooks/useActionExecutionPolicy";
import { confirmFormSubmission } from "@/shared/forms/confirmFormSubmission";
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';

const emptyResult = (): PositionLaborRolePageResult => ({
  items: [],
  total: 0,
  page: 1,
  pageSize: POSITION_LABOR_ROLE_PAGE_SIZE,
});

export function usePositionLaborRolePage() {
  const [search, setSearch] = useState("");
  const debounced = useDebouncedValue(search, 300);
  const [page, setPage] = useState(1);
  const [mode, setMode] = useState<PositionLaborRolePageMode>("blank");
  const [selectedId, setSelectedId] = useState<EntityId | null>(null);
  const [draft, setDraft] = useState<PositionLaborRoleDraft>(
    createEmptyPositionLaborRoleDraft(),
  );
  const [initialDraft, setInitialDraft] = useState<PositionLaborRoleDraft>(
    createEmptyPositionLaborRoleDraft(),
  );
  const [laborRoles, setLaborRoles] = useState<PositionLaborRoleLookupItem[]>([]);
  const [initialLaborRoles, setInitialLaborRoles] = useState<PositionLaborRoleLookupItem[]>([]);
  const [rowVersion, setRowVersion] = useState("");
  const [impactedPeople, setImpactedPeople] = useState(0);
  const [pendingChanges, setPendingChanges] = useState(0);
  const deletePolicy = useActionExecutionPolicy({
    entityType: "Position",
    operationType: "Delete",
  });
  const deleteMode = deletePolicy.mode;
  const [selectedDeletionPending, setSelectedDeletionPending] = useState(false);
  const [selectedDeletionTaskId, setSelectedDeletionTaskId] = useState<string | null>(null);
  const [loadingDetail, setLoadingDetail] = useState(false);
  const [busy, setBusy] = useState(false);
  const [notice, setNotice] = useState("");
  const [error, setError] = useState("");
  const [result, setResult] = useState<PositionLaborRolePageResult>(emptyResult());

  useEffect(() => setPage(1), [debounced]);

  useEffect(() => {
    const controller = new AbortController();
    setError("");
    void listPositions(page, POSITION_LABOR_ROLE_PAGE_SIZE, debounced, undefined, controller.signal)
      .then(setResult)
      .catch((reason) => {
        if (!controller.signal.aborted) {
          setError(
            reason instanceof Error
              ? reason.message
              : "No se pudieron cargar las posiciones.",
          );
        }
      });
    return () => controller.abort();
  }, [debounced, page]);

  const pages = Math.max(
    1,
    Math.ceil(result.total / POSITION_LABOR_ROLE_PAGE_SIZE),
  );

  const dirty = useMemo(
    () => JSON.stringify({
      draft,
      ids: laborRoles.map((item) => item.id).sort((a, b) => a.localeCompare(b)),
    }) !== JSON.stringify({
      draft: initialDraft,
      ids: initialLaborRoles.map((item) => item.id).sort((a, b) => a.localeCompare(b)),
    }),
    [draft, initialDraft, initialLaborRoles, laborRoles],
  );

  const guard = useUnsavedChangesGuard((mode === 'create' || mode === 'view') && dirty, busy);

  function updateDraft(field: keyof PositionLaborRoleDraft, value: string) {
    setDraft((previous) => ({ ...previous, [field]: value }));
  }

  function updateLaborRoles(items: PositionLaborRoleLookupItem[]) {
    const pending = laborRoles.filter((item) => item.deletionPending);
    const merged = [...items];
    for (const item of pending) {
      if (!merged.some((current) => current.id === item.id)) merged.push(item);
    }
    if (merged.length !== items.length)
      setNotice("La asignación del Rol Laboral continúa vigente hasta que el Worker procese la desasignación.");
    setLaborRoles(merged);
  }

  function createNew() {
    return guard.discardThen(() => {
    const next = createEmptyPositionLaborRoleDraft();
    setMode("create");
    setSelectedId(null);
    setDraft(next);
    setInitialDraft(next);
    setLaborRoles([]);
    setInitialLaborRoles([]);
    setRowVersion("");
    setImpactedPeople(0);
    setPendingChanges(0);
    setSelectedDeletionPending(false);
    setSelectedDeletionTaskId(null);
    setNotice("");
    setError("");
    });
  }

  async function openPosition(row: PositionLaborRoleListItem) {
    if (!(await guard.confirmDiscard())) return;
    const id = row.id;
    setMode("view");
    setSelectedId(id);
    setSelectedDeletionPending(row.deletionPending);
    setSelectedDeletionTaskId(row.deletionTaskId ?? null);
    setNotice("");
    setError("");
    setLoadingDetail(true);
    try {
      const model = await getPositionLaborRoleModel(id);
      const next = mapPositionLaborRoleModelToDraft(model, true);
      setDraft(next);
      setInitialDraft(next);
      setLaborRoles(model.laborRoles);
      setInitialLaborRoles(model.laborRoles);
      setRowVersion(model.rowVersion);
      setImpactedPeople(model.impactedPeople);
      setPendingChanges(model.pendingChanges);
    } catch (reason) {
      setError(
        reason instanceof Error
          ? reason.message
          : "No se pudo cargar la ficha de la posición.",
      );
    } finally {
      setLoadingDetail(false);
    }
  }

  async function save(event: FormEvent) {
    event.preventDefault();
    if (selectedDeletionPending) {
      await sataxisAlert("La Posición tiene una eliminación pendiente y no puede modificarse.", {
        title: "Eliminación pendiente",
        tone: "danger",
      });
      return;
    }
    if (pendingChanges > 0) {
      await sataxisAlert("La Posición tiene un cambio de modelo pendiente y no puede modificarse hasta que la tarea se resuelva.", {
        title: "Cambio pendiente",
        tone: "danger",
      });
      return;
    }
    const validationMessage = getPositionLaborRoleValidationMessage(draft);
    if (validationMessage) {
      await sataxisAlert(validationMessage, {
        title: "Datos obligatorios",
        tone: "danger",
      });
      return;
    }
    if (!dirty && mode !== "create") {
      setNotice("No hay cambios pendientes en la ficha.");
      return;
    }

    const creating = mode === "create";
    const confirmed = await confirmFormSubmission(creating ? "create" : "edit");
    if (!confirmed) return;

    setBusy(true);
    setError("");
    setNotice("");
    try {
      const payload = mapPositionLaborRoleDraftToPayload(
        draft,
        laborRoles,
        rowVersion,
      );
      const model = creating
        ? await createPositionLaborRoleModel(payload)
        : await updatePositionLaborRoleModel(selectedId!, payload,
          mapPositionLaborRoleDraftToPayload(initialDraft, initialLaborRoles, rowVersion));
      const next = mapPositionLaborRoleModelToDraft(model, false);

      setMode("view");
      setSelectedId(model.id);
      setDraft(next);
      setInitialDraft(next);
      setLaborRoles(model.laborRoles);
      setInitialLaborRoles(model.laborRoles);
      setRowVersion(model.rowVersion);
      setImpactedPeople(model.impactedPeople);
      setPendingChanges(model.pendingChanges);
      setSelectedDeletionPending(false);
      setSelectedDeletionTaskId(null);
      setNotice(creating
        ? "Solicitud creada. La Posición permanece pendiente y sin efecto hasta que el Worker aplique la tarea gobernada."
        : "Solicitud creada. El estado y los Roles Laborales efectivos no cambian hasta que el Worker aplique la tarea gobernada.");
      setResult(
        await listPositions(page, POSITION_LABOR_ROLE_PAGE_SIZE, debounced),
      );
    } catch (reason) {
      setError(
        reason instanceof Error
          ? reason.message
          : "No se pudo guardar la posición.",
      );
    } finally {
      setBusy(false);
    }
  }

  async function removeSelected() {
    if (!selectedId) return;
    if (!deleteMode || selectedDeletionPending || pendingChanges > 0) return;
    const accepted = await confirmEntityDeletion({
      mode: deleteMode,
      title: "Eliminar Posición laboral",
      governedEntityPhrase: "de esta Posición",
      immediateEntityPhrase: "esta Posición",
      confirmLabel: "Eliminar",
    });
    if (!accepted) return;
    setBusy(true);
    setError("");
    try {
      await deletePosition(selectedId, null);
      const refreshed = await listPositions(page, POSITION_LABOR_ROLE_PAGE_SIZE, debounced);
      setResult(refreshed);
      if (deleteMode === "Governed") {
        const current = refreshed.items.find((item) => item.id === selectedId);
        setSelectedDeletionPending(current?.deletionPending ?? true);
        setSelectedDeletionTaskId(current?.deletionTaskId ?? null);
        setNotice("Solicitud creada. La Posición y sus Roles Laborales siguen vigentes hasta que el Worker revalide y aplique la tarea.");
      } else {
        setMode("blank");
        setSelectedId(null);
        setSelectedDeletionPending(false);
        setSelectedDeletionTaskId(null);
        setNotice("Posición eliminada lógicamente. Sus relaciones PositionLaborRole también se dieron de baja lógica y se conservaron para historia.");
      }
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : "No se pudo eliminar la Posición.");
    } finally {
      setBusy(false);
    }
  }

  return {
    busy,
    createNew,
    deleteMode,
    dirty,
    draft,
    error,
    impactedPeople,
    laborRoles,
    loadingDetail,
    mode,
    nextPage: () => setPage((value) => Math.min(pages, value + 1)),
    notice,
    openPosition,
    page,
    pages,
    pendingChanges,
    previousPage: () => setPage((value) => Math.max(1, value - 1)),
    result,
    save,
    search,
    selectedId,
    selectedDeletionPending,
    selectedDeletionTaskId,
    setLaborRoles: updateLaborRoles,
    setSearch,
    removeSelected,
    updateDraft,
  };
}
