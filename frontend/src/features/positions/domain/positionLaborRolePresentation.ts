export function translatePositionLevel(value: string) {
  switch (value) {
    case "Low": return "Baja";
    case "Medium": return "Media";
    case "High": return "Alta";
    case "Critical": return "Crítica";
    case "Active": return "Activa";
    case "Inactive": return "Inactiva";
    default: return value;
  }
}
