import { translatePositionLevel } from "../domain/positionLaborRolePresentation";
import type {
  PositionLaborRoleListItem,
  PositionLaborRolePageMode,
  PositionLaborRolePageResult,
} from "../domain/types/positionLaborRoleTypes";
import type { EntityId } from "@/shared/entityId";

interface PositionLaborRoleCatalogProps {
  mode: PositionLaborRolePageMode;
  page: number;
  pages: number;
  result: PositionLaborRolePageResult;
  search: string;
  selectedId: EntityId | null;
  onNextPage: () => void;
  onPreviousPage: () => void;
  onSearchChange: (value: string) => void;
  onSelect: (row: PositionLaborRoleListItem) => void;
}

export function PositionLaborRoleCatalog(props: PositionLaborRoleCatalogProps) {
  return (
    <aside className="premiumPanel positionLaborRoleCatalogPane">
      <div className="enterprisePaneHeader">
        <div>
          <span className="eyebrow">CATÁLOGO PAGINADO</span>
          <h2>Posiciones</h2>
        </div>
        <span className="countBadge">{props.result.total}</span>
      </div>

      <input
        className="catalogSearch"
        value={props.search}
        onChange={(event) => props.onSearchChange(event.target.value)}
        placeholder="Buscar por nombre, código o descripción..."
      />

      <div className="positionLaborRoleCompactList">
        {props.result.items.map((row) => (
          <button
            type="button"
            key={row.id}
            className={
              props.mode === "view" && props.selectedId === row.id
                ? "selected"
                : ""
            }
            onDoubleClick={() => void props.onSelect(row)}
            onClick={() => void props.onSelect(row)}
          >
            <span>
              <strong>{row.name}</strong>
              <small>{row.code} · {translatePositionLevel(row.status)}</small>
              {row.deletionPending && (
                <small
                  className="stateChip warningChip"
                  title={row.deletionTaskId ? `Tarea ${row.deletionTaskId}` : undefined}
                >
                  Eliminación pendiente
                </small>
              )}
            </span>
            <span className="positionLaborRoleListMetrics">
              <b>{translatePositionLevel(row.criticality)}</b>
              <small>criticidad</small>
            </span>
          </button>
        ))}
      </div>

      <div className="positionLaborRolePagination">
        <button
          type="button"
          className="ghostButton"
          disabled={props.page <= 1}
          onClick={props.onPreviousPage}
        >
          Anterior
        </button>
        <span>
          Página {props.page} de {props.pages} · {props.result.total} resultados
        </span>
        <button
          type="button"
          className="ghostButton"
          disabled={props.page >= props.pages}
          onClick={props.onNextPage}
        >
          Siguiente
        </button>
      </div>
    </aside>
  );
}
