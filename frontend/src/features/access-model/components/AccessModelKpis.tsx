import type { AccessModelKpis as AccessModelKpiValues } from "../domain/types/accessModelTypes";

interface AccessModelKpisProps {
  values: AccessModelKpiValues;
}

export function AccessModelKpis({ values }: AccessModelKpisProps) {
  return (
    <section className="homeKpiRow accessModelKpis">
      <article className="homeKpi">
        <span>Roles cargados</span><strong>{values.roles}</strong>
      </article>
      <article className="homeKpi">
        <span>Permisos cargados</span><strong>{values.permissions}</strong>
      </article>
      <article className="homeKpi">
        <span>Relaciones rol-permiso</span><strong>{values.rolePermissions}</strong>
      </article>
      <article className="homeKpi">
        <span>Roles sin permisos</span><strong>{values.withoutPermissions}</strong>
      </article>
      <article className="homeKpi critical">
        <span>Permisos críticos</span><strong>{values.criticalPermissions}</strong>
      </article>
    </section>
  );
}
