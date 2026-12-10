/** Autoridad calculada por el servidor para el usuario y estado actuales. */
export interface OperationActionCapability {
  allowed: boolean;
  blockReason: string;
  visible: boolean;
}
