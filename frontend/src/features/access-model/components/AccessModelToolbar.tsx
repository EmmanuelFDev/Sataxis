interface AccessModelToolbarProps {
  search: string;
  onSearchChange: (value: string) => void;
}

export function AccessModelToolbar(props: AccessModelToolbarProps) {
  return (
    <div className="tableToolbar resourceToolbar">
      <div>
        <span className="eyebrow subtleEyebrow">Catálogo certificable</span>
        <h2>Mapa de roles por aplicación</h2>
      </div>
      <div className="searchBox">
        <input
          value={props.search}
          onChange={(event) => props.onSearchChange(event.target.value)}
          placeholder="Buscar plataforma, aplicación, rol o permiso..."
        />
      </div>
    </div>
  );
}
