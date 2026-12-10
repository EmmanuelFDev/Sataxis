import { Link } from "react-router-dom";
import { enterpriseModules } from "../domain/enterpriseOperationsContent";

export function OperationsModulesGrid() {
  return (
    <section className="enterpriseCard">
      <div className="cardTitle enterpriseTitle">
        <div>
          <span className="eyebrow">Módulos principales</span>
          <h2>Accesos directos operativos</h2>
        </div>
      </div>
      <div className="moduleCardsGrid">
        {enterpriseModules.map((module) => (
          <Link key={module.title} className="moduleCard" to={module.to}>
            <span>{module.icon}</span>
            <strong>{module.title}</strong>
            <small>{module.detail}</small>
          </Link>
        ))}
      </div>
    </section>
  );
}
