interface AccessDeviationsToolbarProps {
  filter: string;
  onFilterChange: (value: string) => void;
}

export function AccessDeviationsToolbar({
  filter,
  onFilterChange,
}: AccessDeviationsToolbarProps) {
  return (
    <div className="cardTitle enterpriseTitle">
      <div>
        <span className="eyebrow">Análisis</span>
        <h2>Resultado detallado</h2>
      </div>
      <input
        className="searchBox"
        placeholder="Filtrar por identidad, permiso, plataforma técnica..."
        value={filter}
        onChange={(event) => onFilterChange(event.target.value)}
      />
    </div>
  );
}
