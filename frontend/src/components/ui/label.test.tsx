// @vitest-environment jsdom
import { cleanup, render, screen } from '@testing-library/react';
import { afterEach, expect, it } from 'vitest';
import { Label } from './label';
import { OperationReasonField } from '@/shared/governed-operations/OperationReasonField';

afterEach(cleanup);

it('el asterisco de espacio no se anuncia en etiquetas opcionales', () => {
  const { container } = render(<><Label htmlFor="optional">Campo</Label><input id="optional" /></>);
  expect(screen.getByRole('textbox', { name: 'Campo' })).toBeTruthy();
  expect(container.querySelector('.opacity-0')?.getAttribute('aria-hidden')).toBe('true');
});

it('Motivo opcional y obligatorio conservan etiquetas accesibles distintas', () => {
  const { rerender } = render(<OperationReasonField id="reason" requiredByApproval={false} mode="Optional" value="" onChange={() => {}} />);
  expect(screen.getByRole('textbox', { name: 'Motivo (opcional)' })).toBeTruthy();
  expect(screen.getByText('(opcional)').className).toContain('ml-1 font-normal text-secondary-color');
  rerender(<OperationReasonField id="reason" requiredByApproval={false} mode="Required" value="" onChange={() => {}} />);
  expect(screen.getByRole('textbox', { name: /^Motivo\s*\*$/ })).toBeTruthy();
  expect(screen.queryByText('(opcional)')).toBeNull();
});
