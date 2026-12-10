import { z } from 'zod';
import { api } from '@/services/api';
import { sataxisChooseWithReason } from '@/features/dialogs/SataxisDialogs';
import type { OperationReasonPolicy } from '@/shared/governed-operations/confirmOperationReason';

export const RECIPIENT_RETENTION_PARAMETER = 'AccountRecipientRetention.Mode';
export const recipientRetentionModeSchema = z.enum(['Inherit', 'Retire', 'Keep']);
export type RecipientRetentionMode = z.infer<typeof recipientRetentionModeSchema>;
export interface RecipientRetentionDefaults { mode: string; version: string; isValid: boolean; error?: string | null }
export interface RecipientRetentionPolicyState {
  configuredMode: string; generalMode: string; effectiveMode: string | null;
  source: 'General' | 'Connector'; generalVersion: string; isValid: boolean; error?: string | null;
}
export interface RecipientRetentionReviewReceipt { id: string; status: string }

const defaultsSchema = z.object({ mode: z.string(), version: z.string(), isValid: z.boolean(), error: z.string().nullable().optional() });
export async function readRecipientRetentionDefaults(signal?: AbortSignal): Promise<RecipientRetentionDefaults> {
  return defaultsSchema.parse(await api.raw('/api/connectors/recipientretentiondefaults', { signal }));
}
export function effectiveRecipientRetentionMode(mode: RecipientRetentionMode | '', general: string): string {
  return mode === 'Inherit' ? general : mode;
}
export function requiresRecipientRetentionReview(before: string | undefined, after: string | undefined): boolean {
  return before === 'Keep' && after === 'Retire';
}
export function recipientRetentionModeLabel(mode: string | null | undefined): string {
  return mode === 'Retire' ? 'Retirar el vínculo con la Aplicación'
    : mode === 'Keep' ? 'Conservar el vínculo con la Aplicación' : 'Configuración no disponible';
}
export async function confirmRecipientRetentionReview(policy?: OperationReasonPolicy,
  reason = '', onReasonChange?: (value: string) => void) {
  const result = await sataxisChooseWithReason(
    'Está cambiando de conservar a retirar los vínculos. ¿Quiere revisar ahora los vínculos existentes alcanzados por este cambio?\n\nEl Worker retirará sólo los que ya no se necesiten y cumplan las verificaciones. Los demás se conservarán con su motivo. La Cuenta y su identidad externa se mantienen.',
    'Revisar vínculos existentes', [{ value: 'Review', label: 'Revisar ahora' }, { value: 'Save', label: 'Sólo guardar' }] as const,
    { reason, reasonMode: policy?.mode ?? 'Hidden', onReasonChange });
  return result === null ? null : { review: result.choice === 'Review', reason: result.reason };
}
