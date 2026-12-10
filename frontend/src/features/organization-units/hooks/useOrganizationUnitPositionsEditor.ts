import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import {
  arePositionAssignmentsEqual,
  computeOrganizationUnitPositionsSnapshotKey,
  overlayOrganizationUnitPositionGovernance,
  type OrganizationUnitPositionsSnapshot,
  type PersistedOrganizationUnitPosition,
} from '../domain/organizationUnitPositionsEditorTypes';
import { useOrganizationUnitPositionsEditorQuery } from './useOrganizationUnitPositionsEditorQuery';
import type { ListSelectorItem } from '@/shared/ui/ItemListSelector';

const EMPTY_SNAPSHOT: OrganizationUnitPositionsSnapshot = {
  selectedPositionIds: [],
  additionalRoleIdsByPositionId: {},
  relationsByPositionId: {},
};

export interface UseOrganizationUnitPositionsEditorOptions {
  organizationUnitId?: string;
  enabled?: boolean;
  isEditing?: boolean;
}

export interface UseOrganizationUnitPositionsEditorReturn {
  initialSnapshot: OrganizationUnitPositionsSnapshot;
  selectedPositionIds: string[];
  additionalRoleIdsByPositionId: Record<string, string[]>;
  relationsByPositionId: Record<string, PersistedOrganizationUnitPosition>;
  operationErrorsByPositionId: Record<string, string>;
  discoveredPositionItems: ListSelectorItem[];
  isDirty: boolean;
  isLoading: boolean;
  error: unknown;
  setSelectedPositionIds: (ids: string[]) => void;
  setAdditionalRoles: (positionId: string, roleIds: string[]) => void;
  addAdditionalRolesToPositions: (positionIds: string[], roleIds: string[]) => void;
  registerPositionItem: (item: ListSelectorItem) => void;
  setOperationErrors: React.Dispatch<React.SetStateAction<Record<string, string>>>;
  acceptSnapshot: (snapshot: OrganizationUnitPositionsSnapshot) => void;
  restore: () => void;
  refetch: () => Promise<unknown>;
}

export function useOrganizationUnitPositionsEditor({
  organizationUnitId,
  enabled = true,
  isEditing = false,
}: UseOrganizationUnitPositionsEditorOptions = {}): UseOrganizationUnitPositionsEditorReturn {
  const query = useOrganizationUnitPositionsEditorQuery(organizationUnitId, enabled);

  const [initialSnapshot, setInitialSnapshot] = useState<OrganizationUnitPositionsSnapshot>(EMPTY_SNAPSHOT);
  const [selectedPositionIds, setSelectedPositionIdsState] = useState<string[]>([]);
  const [additionalRoleIdsByPositionId, setAdditionalRoleIdsByPositionId] = useState<Record<string, string[]>>({});
  const [operationErrorsByPositionId, setOperationErrorsByPositionId] = useState<Record<string, string>>({});
  const [discoveredPositionItems, setDiscoveredPositionItems] = useState<ListSelectorItem[]>([]);

  const lastAppliedSnapshotKeyRef = useRef<string | null>(null);
  const lastOrganizationUnitIdRef = useRef(organizationUnitId);

  // Dirty checking determinista entre el snapshot base y el estado actual
  const isDirty = useMemo(() => {
    return !arePositionAssignmentsEqual(initialSnapshot, {
      selectedPositionIds,
      additionalRoleIdsByPositionId,
    });
  }, [additionalRoleIdsByPositionId, initialSnapshot, selectedPositionIds]);
  const presentedRelationsByPositionId = useMemo(
    () => overlayOrganizationUnitPositionGovernance(
      initialSnapshot.relationsByPositionId,
      query.snapshot.relationsByPositionId,
    ),
    [initialSnapshot.relationsByPositionId, query.snapshot.relationsByPositionId],
  );
  const presentedInitialSnapshot = useMemo(() => ({
    ...initialSnapshot,
    relationsByPositionId: presentedRelationsByPositionId,
  }), [initialSnapshot, presentedRelationsByPositionId]);

  // Aplicar el snapshot remoto únicamente cuando:
  // 1. No esté cargando ni en error
  // 2. snapshotKey cambió respecto al último aplicado
  // 3. No hay una edición abierta ni cambios locales; la primera carga fija su base.
  useEffect(() => {
    if (query.isLoading || query.isError) return;
    if (!query.snapshotKey) return;

    const entityChanged = organizationUnitId !== lastOrganizationUnitIdRef.current;
    if (entityChanged || (query.snapshotKey !== lastAppliedSnapshotKeyRef.current
        && !isDirty && (!isEditing || lastAppliedSnapshotKeyRef.current === null))) {
      setInitialSnapshot(query.snapshot);
      setSelectedPositionIdsState(query.snapshot.selectedPositionIds);
      setAdditionalRoleIdsByPositionId(query.snapshot.additionalRoleIdsByPositionId);
      lastAppliedSnapshotKeyRef.current = query.snapshotKey;
      lastOrganizationUnitIdRef.current = organizationUnitId;
    }
  }, [isDirty, isEditing, organizationUnitId, query.isError, query.isLoading, query.snapshot, query.snapshotKey]);

  useEffect(() => {
    if (query.discoveredPositionItems.length === 0) return;
    setDiscoveredPositionItems((current) => {
      let hasChanges = false;
      const byId = new Map(current.map((item) => [item.id, item]));
      for (const item of query.discoveredPositionItems) {
        const existing = byId.get(item.id);
        if (!existing || existing.name !== item.name || existing.secondaryText !== item.secondaryText) {
          byId.set(item.id, item);
          hasChanges = true;
        }
      }
      return hasChanges ? Array.from(byId.values()) : current;
    });
  }, [query.discoveredPositionItems]);

  const registerPositionItem = useCallback((item: ListSelectorItem) => {
    setDiscoveredPositionItems((current) => {
      const index = current.findIndex((candidate) => candidate.id === item.id);
      if (index < 0) return [...current, item];
      if (current[index].name === item.name && current[index].secondaryText === item.secondaryText) return current;
      const next = [...current];
      next[index] = item;
      return next;
    });
  }, []);

  // Modificar selección de posiciones limpiando errores de las posiciones modificadas
  const setSelectedPositionIds = useCallback((ids: string[]) => {
    setSelectedPositionIdsState((currentIds) => {
      const nextIdSet = new Set(ids);
      const currentIdSet = new Set(currentIds);
      const changedIds = new Set([
        ...currentIds.filter((id) => !nextIdSet.has(id)),
        ...ids.filter((id) => !currentIdSet.has(id)),
      ]);

      if (changedIds.size > 0) {
        setOperationErrorsByPositionId((currentErrors) => {
          const nextErrors = { ...currentErrors };
          changedIds.forEach((id) => delete nextErrors[id]);
          return nextErrors;
        });
      }

      return ids;
    });

    setAdditionalRoleIdsByPositionId((current) => {
      const activeIds = new Set(ids);
      const next: Record<string, string[]> = {};
      for (const posId of Object.keys(current)) {
        if (activeIds.has(posId)) {
          next[posId] = current[posId];
        }
      }
      return next;
    });
  }, []);

  // Modificar roles adicionales limpiando error de la posición modificada
  const setAdditionalRoles = useCallback((positionId: string, roleIds: string[]) => {
    setOperationErrorsByPositionId((current) => {
      if (!current[positionId]) return current;
      const next = { ...current };
      delete next[positionId];
      return next;
    });

    setAdditionalRoleIdsByPositionId((current) => ({
      ...current,
      [positionId]: roleIds,
    }));
  }, []);

  // Agregar roles a múltiples posiciones en una sola actualización de estado (operación aditiva)
  const addAdditionalRolesToPositions = useCallback((positionIds: string[], roleIds: string[]) => {
    if (positionIds.length === 0 || roleIds.length === 0) return;
    setAdditionalRoleIdsByPositionId((current) => {
      const next = { ...current };
      for (const positionId of positionIds) {
        next[positionId] = Array.from(new Set([
          ...(current[positionId] ?? []),
          ...roleIds,
        ]));
      }
      return next;
    });
  }, []);

  // Aceptar directamente el snapshot post-guardado sin esperar a React Query
  const acceptSnapshot = useCallback((savedSnapshot: OrganizationUnitPositionsSnapshot) => {
    const key = computeOrganizationUnitPositionsSnapshotKey(savedSnapshot);
    setInitialSnapshot(savedSnapshot);
    setSelectedPositionIdsState(savedSnapshot.selectedPositionIds);
    setAdditionalRoleIdsByPositionId(savedSnapshot.additionalRoleIdsByPositionId);
    setOperationErrorsByPositionId({});
    lastAppliedSnapshotKeyRef.current = key;
  }, []);

  // Restaurar al snapshot base (ej. al cancelar o descartar)
  const restore = useCallback(() => {
    setSelectedPositionIdsState(initialSnapshot.selectedPositionIds);
    setAdditionalRoleIdsByPositionId(initialSnapshot.additionalRoleIdsByPositionId);
    setOperationErrorsByPositionId({});
  }, [initialSnapshot]);

  return {
    initialSnapshot: presentedInitialSnapshot,
    selectedPositionIds,
    additionalRoleIdsByPositionId,
    relationsByPositionId: presentedRelationsByPositionId,
    operationErrorsByPositionId,
    discoveredPositionItems,
    isDirty,
    isLoading: query.isLoading,
    error: query.error,
    setSelectedPositionIds,
    setAdditionalRoles,
    addAdditionalRolesToPositions,
    registerPositionItem,
    setOperationErrors: setOperationErrorsByPositionId,
    acceptSnapshot,
    restore,
    refetch: query.refetch,
  };
}
