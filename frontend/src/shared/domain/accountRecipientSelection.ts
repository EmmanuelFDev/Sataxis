import sourceLabels from './account-recipient-selection-labels.json';

const labels = new Map<string, string>(Object.entries(sourceLabels));
export function accountRecipientSelectionLabel(source: string): string {
  return labels.get(source) ?? (source ? 'Origen de selección no disponible' : 'Sin origen registrado');
}
