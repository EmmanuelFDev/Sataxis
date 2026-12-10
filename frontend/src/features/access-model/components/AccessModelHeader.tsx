interface AccessModelHeaderProps {
  onRefresh: () => void;
}

export function AccessModelHeader({ onRefresh }: AccessModelHeaderProps) {
  return (
    <div className="pageHeader cleanHeader certificationHeader">
      <div>
        <span className="eyebrow subtleEyebrow">Arquitectura tecnológica</span>
        <h1>
          <span className="pageIcon softIcon">◎</span>
          Roles de aplicaciones y permisos por rol
        </h1>
        <p>
          Este es el modelo de accesos vigente: plataformas, aplicaciones,
          roles/perfiles, permisos y la relación rol-permiso que después se usa para
          certificar accesos.
        </p>
      </div>
      <div className="headerActions">
        <button className="ghostButton" onClick={onRefresh}>↻ Actualizar</button>
      </div>
    </div>
  );
}
