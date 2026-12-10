// @vitest-environment jsdom
import { cleanup, render, screen } from '@testing-library/react';
import { afterEach, expect, it, vi } from 'vitest';
import { AgileExpirationExtensionDialog } from './AgileExpirationExtensionDialog';

vi.mock('@/services/systemTimeZone', () => ({ useSystemTimeZone: () => ({ data: { ianaId: 'UTC' }, isError: false }) }));

afterEach(cleanup);

it.each([
  ['Hidden', false, false],
  ['Optional', true, false],
  ['Required', true, true],
  [null, false, true],
] as const)('respeta el modo %s al prorrogar una vigencia Agile', (mode, visible, disabled) => {
  render(<AgileExpirationExtensionDialog isOpen title="Vigencia de prueba"
    expirationAt="2026-11-12T14:00:00Z" reason="" reasonMode={mode}
    onExpirationChange={vi.fn()} onReasonChange={vi.fn()} onCancel={vi.fn()} onSubmit={vi.fn()} />);
  expect(Boolean(screen.queryByRole('textbox', { name: /^Motivo/ }))).toBe(visible);
  expect((screen.getByRole('button', { name: 'Guardar' }) as HTMLButtonElement).disabled).toBe(disabled);
});
