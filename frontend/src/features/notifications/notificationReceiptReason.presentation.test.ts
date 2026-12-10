import { expect, it } from 'vitest';
import { notificationReceiptReasonPresentation } from './notificationReceiptReason';

it('conserva un destino con separadores sin inventar funciones adicionales', () => {
  const raw = 'Responsable técnico de Aplicación: Ventas; Norte · AD: Nova';
  const value = notificationReceiptReasonPresentation(raw);
  expect(value.functions).toEqual([]);
  expect(value.text).toContain(raw);
});

it('conserva el fragmento histórico abreviado y separa sólo funciones reconocidas', () => {
  const value = notificationReceiptReasonPresentation('Solicitante del cambio; Responsable de Unidad Organizativa: Ventas; Responsable técnico de Con…');
  expect(value.functions).toEqual(['Solicitante del cambio', 'Responsable de Unidad Organizativa: Ventas']);
  expect(value.abbreviated).toBe('Responsable técnico de Con…');
});
