import type { FormEvent } from "react";
import type {
  PositionLaborRoleDraft,
  PositionLaborRoleLookupItem,
  PositionLaborRolePageMode,
} from "../domain/types/positionLaborRoleTypes";
import { PositionLaborRoleForm } from "./PositionLaborRoleForm";
import type { ActionExecutionMode } from "../../access-approval-policy/domain/accessApprovalPolicyTypes";

interface PositionLaborRoleDetailPanelProps {
  busy: boolean;
  dirty: boolean;
  draft: PositionLaborRoleDraft;
  impactedPeople: number;
  laborRoles: PositionLaborRoleLookupItem[];
  loading: boolean;
  mode: PositionLaborRolePageMode;
  pendingChanges: number;
  deleteMode: ActionExecutionMode;
  deletionPending: boolean;
  deletionTaskId: string | null;
  onDelete: () => void;
  onDraftChange: (field: keyof PositionLaborRoleDraft, value: string) => void;
  onLaborRolesChange: (items: PositionLaborRoleLookupItem[]) => void;
  onSubmit: (event: FormEvent) => void;
}

export function PositionLaborRoleDetailPanel(
  props: PositionLaborRoleDetailPanelProps,
) {
  return (
    <main className="premiumPanel positionLaborRoleDetailPane">
      {props.mode === "blank" && (
        <div className="positionLaborRoleBlankState">
          <span>◇</span>
          <h2>Seleccioná una posición</h2>
          <p>
            Hacé clic o doble clic en una posición para consultar sus Roles Laborales.
            Para crear una, presioná “Nueva posición”.
          </p>
        </div>
      )}
      {props.loading && (
        <div className="emptyState">Cargando la posición y sus relaciones…</div>
      )}
      {props.mode !== "blank" && !props.loading && (
        <PositionLaborRoleForm
          busy={props.busy}
          dirty={props.dirty}
          draft={props.draft}
          impactedPeople={props.impactedPeople}
          laborRoles={props.laborRoles}
          mode={props.mode}
          pendingChanges={props.pendingChanges}
          deleteMode={props.deleteMode}
          deletionPending={props.deletionPending}
          deletionTaskId={props.deletionTaskId}
          onDelete={props.onDelete}
          onDraftChange={props.onDraftChange}
          onLaborRolesChange={props.onLaborRolesChange}
          onSubmit={props.onSubmit}
        />
      )}
    </main>
  );
}
