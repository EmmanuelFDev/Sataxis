import type { FormEvent } from "react";
import { Link } from "react-router-dom";
import { EnterpriseLookupPicker, type EnterpriseLookupItem } from "../../catalog/EnterpriseLookupPicker";
import {
  POSITION_CRITICALITY_OPTIONS,
  POSITION_STATUS_OPTIONS,
} from "../constants";
import { translatePositionLevel } from "../domain/positionLaborRolePresentation";
import type {
  PositionLaborRoleDraft,
  PositionLaborRoleLookupItem,
  PositionLaborRolePageMode,
} from "../domain/types/positionLaborRoleTypes";
import type { ActionExecutionMode } from "../../access-approval-policy/domain/accessApprovalPolicyTypes";

interface PositionLaborRoleFormProps {
  busy: boolean;
  dirty: boolean;
  draft: PositionLaborRoleDraft;
  impactedPeople: number;
  laborRoles: PositionLaborRoleLookupItem[];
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

function toPickerItem(item: PositionLaborRoleLookupItem): EnterpriseLookupItem {
  return { ...item };
}

function fromPickerItem(item: EnterpriseLookupItem): PositionLaborRoleLookupItem {
  return {
    id: item.id,
    code: item.code,
    name: item.name,
    secondary: item.secondary,
    description: item.description,
    status: item.status,
    kind: item.kind,
  };
}

export function PositionLaborRoleForm(props: PositionLaborRoleFormProps) {
  const readOnly = props.busy || props.deletionPending || props.pendingChanges > 0;
  const pendingRoleRemovalCount = props.laborRoles.filter((item) => item.deletionPending).length;
  return (
    <form onSubmit={props.onSubmit}>
      <div className="detailHeader">
        <div>
          <span className="eyebrow">
            {props.mode === "create" ? "NUEVA POSICIÓN" : "FICHA DE POSICIÓN"}
          </span>
          <h2>{props.draft.name || "Nueva posición laboral"}</h2>
           <p>
            {props.laborRoles.length} Rol(es) Laboral(es) · {props.impactedPeople} Identidad(s)
            impactada(s) · {props.pendingChanges} cambio(s) pendiente(s) · {props.dirty
              ? "Cambios sin guardar"
              : "Sin cambios pendientes"}
           </p>
          {pendingRoleRemovalCount > 0 && <span className="stateChip warningChip">{pendingRoleRemovalCount} baja(s) de Rol Laboral pendiente(s); continúan vigentes</span>}
          {props.deletionPending && (
            <span className="stateChip warningChip" title={props.deletionTaskId ? `Tarea ${props.deletionTaskId}` : undefined}>
              Eliminación pendiente
            </span>
          )}
          {!props.deletionPending && props.pendingChanges > 0 && (
            <span className="stateChip warningChip">
              Cambio de modelo pendiente
            </span>
          )}
        </div>
        {props.mode === "view" && <button type="button" className="dangerButtonSoft" onClick={props.onDelete} disabled={readOnly}>Eliminar</button>}
        <button className="primaryButton" disabled={readOnly}>
          {props.busy
            ? "Guardando…"
            : props.mode === "create"
              ? "Crear posición"
              : "Guardar"}
        </button>
      </div>

      <div className="formGrid">
        <label className="field">
          <span>Código *</span>
          <input
            value={props.draft.code}
            disabled={readOnly}
            onChange={(event) => props.onDraftChange("code", event.target.value)}
          />
        </label>
        <label className="field">
          <span>Nombre *</span>
          <input
            value={props.draft.name}
            disabled={readOnly}
            onChange={(event) => props.onDraftChange("name", event.target.value)}
          />
        </label>
        <label className="field">
          <span>Criticidad</span>
          <select
            value={props.draft.criticality}
            disabled={readOnly}
            onChange={(event) => props.onDraftChange("criticality", event.target.value)}
          >
            {POSITION_CRITICALITY_OPTIONS.map((value) => (
              <option key={value} value={value}>{translatePositionLevel(value)}</option>
            ))}
          </select>
        </label>
        <label className="field">
          <span>Estado</span>
          <select
            value={props.draft.status}
            disabled={readOnly}
            onChange={(event) => props.onDraftChange("status", event.target.value)}
          >
            {POSITION_STATUS_OPTIONS.map((value) => (
              <option key={value} value={value}>{translatePositionLevel(value)}</option>
            ))}
          </select>
        </label>
        <label className="field wide">
          <span>Descripción</span>
          <textarea
            value={props.draft.description}
            disabled={readOnly}
            onChange={(event) => props.onDraftChange("description", event.target.value)}
          />
        </label>
      </div>

      <section className="positionLaborRolePositionRoles">
        <div className="sectionHeader">
          <div>
            <h3>Roles Laborales de la posición ({props.laborRoles.length})</h3>
            <p>
              El selector consulta 30 elementos por página y conserva la selección. La
              composición técnica se mantiene dentro de cada Rol Laboral.
            </p>
          </div>
          <Link className="secondaryButton compactButton" to="/laborroles">
            Administrar Roles Laborales
          </Link>
        </div>
        <EnterpriseLookupPicker
          kind="laborroles"
          label="Agregar o quitar Roles Laborales"
          selected={props.laborRoles.map(toPickerItem)}
          disabled={readOnly}
          onChange={(items) => props.onLaborRolesChange(items.map(fromPickerItem))}
        />
      </section>

      <label className="field fullWidth">
        <span>Motivo</span>
        <textarea
          value={props.draft.reason}
          maxLength={4000}
          disabled={readOnly}
          onChange={(event) => props.onDraftChange("reason", event.target.value)}
        />
      </label>

      <div className="infoBanner">
        <strong>Impacto real:</strong> el alta y todo cambio de estado o de Roles Laborales
        se registran como una propuesta gobernada. Hasta que el Worker la aplique, una nueva
        Posición permanece pendiente y una Posición existente conserva su modelo efectivo.
        Los cambios sólo descriptivos se aplican de inmediato porque no modifican accesos.
      </div>
    </form>
  );
}
