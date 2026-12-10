export function formatOperationReasonOrigin(origin?: string | null): string {
  switch (origin) {
    case 'HumanCaptured': return 'Ingresado por una persona';
    case 'HumanReused': return 'Reutilizado de una solicitud humana';
    case 'HumanProvidedLater': return 'Ingresado después en la tarea pendiente';
    case 'SystemGenerated': return 'Generado por SATAxis';
    case 'Absent': return 'Sin motivo registrado';
    case 'Unknown': return 'No registrada';
    default: return 'No registrada';
  }
}
