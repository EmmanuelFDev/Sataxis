import { Link } from "react-router-dom";

interface PositionLaborRoleHeaderProps {
  onCreate: () => void;
}

export function PositionLaborRoleHeader({ onCreate }: PositionLaborRoleHeaderProps) {
  return (
    <header className="pageHero">
      <div>
        <span className="eyebrow">ORGANIZACIÓN FORMAL</span>
        <h1>Posiciones laborales</h1>
        <p>
          La posición agrupa Roles Laborales. La ficha abre únicamente al seleccionar
          una posición o presionar “Nueva posición”.
        </p>
      </div>
      <div className="heroActions">
        <Link className="secondaryButton" to="/access-change-tasks">
          Tareas pendientes
        </Link>
        <button type="button" className="primaryButton" onClick={onCreate}>
          Nueva posición
        </button>
      </div>
    </header>
  );
}
