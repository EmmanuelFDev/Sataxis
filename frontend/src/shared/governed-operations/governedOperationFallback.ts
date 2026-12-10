import {
  hasPendingGovernedOperationWork,
  type GovernedOperationSummary,
} from './governedOperationSchema';

export const GOVERNED_OPERATION_FALLBACK_INTERVAL_MS = 15_000;

export function governedOperationFallbackInterval(
  operations: readonly GovernedOperationSummary[] | undefined,
): number | false {
  // SignalR acelera la actualización, pero no garantiza que la pantalla haya estado
  // montada cuando llegó el evento terminal. El padre puede estar finalizado mientras
  // sus hijos siguen activos, por lo que ambos estados mantienen el sondeo acotado.
  return operations?.some(hasPendingGovernedOperationWork)
    ? GOVERNED_OPERATION_FALLBACK_INTERVAL_MS
    : false;
}

export function governedOperationRefetchOnMount(
  operations: readonly GovernedOperationSummary[] | undefined,
  isInvalidated = false,
): 'always' | false {
  // Las fichas exigen su propia lectura fresca. Las tablas conservan su caché
  // reconciliada y confirman al abrir trabajo pendiente o una invalidación.
  return isInvalidated || operations?.some(hasPendingGovernedOperationWork) ? 'always' : false;
}
