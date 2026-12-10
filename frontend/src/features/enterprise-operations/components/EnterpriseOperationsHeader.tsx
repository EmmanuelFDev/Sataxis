import { Link } from "react-router-dom";

export function EnterpriseOperationsHeader() {
  return (
    <section className="pageHeader heroHeader">
      <div>
        <span className="eyebrow">Centro operativo</span>
        <h1>Mapa funcional de SATAxis</h1>
        <p>
          Esta pantalla presenta el proceso de negocio completo y permite
          ingresar al módulo operativo correspondiente.
        </p>
      </div>
      <Link className="enterpriseAction primary" to="/certification-process">
        Ejecutar certificación
      </Link>
    </section>
  );
}
