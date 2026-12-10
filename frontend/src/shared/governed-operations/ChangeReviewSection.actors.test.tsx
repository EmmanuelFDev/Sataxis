// @vitest-environment jsdom
import { cleanup, render, screen } from '@testing-library/react';
import { afterEach, expect, it } from 'vitest';
import { ChangeReviewSection } from './ChangeReviewSection';
import type { ChangeReviewContext } from './changeReview';

afterEach(cleanup);

const requester = { userId: 'requester', username: 'aperez', personName: 'Ana Pérez', isSystem: false };
const system = { userId: null, username: 'SATAxis', personName: '', isSystem: true };
const context: ChangeReviewContext = {
  operation: 'Revocar acceso', resource: '', requestedBy: '',
  requestReason: 'Cambio de función', observations: '', changes: [],
};

it('muestra al solicitante con su Persona una sola vez si inició el cambio y aportó el Motivo', () => {
  render(<ChangeReviewSection context={{ ...context, taskActors: { requester, initiator: requester, reasonAuthor: requester } }} />);

  expect(screen.getByText('Solicitado por')).toBeTruthy();
  expect(screen.getAllByText('aperez (Ana Pérez)')).toHaveLength(1);
  expect(screen.queryByText('Iniciador')).toBeNull();
  expect(screen.queryByText('Aportado por')).toBeNull();
  expect(screen.getByText('Cambio de función')).toBeTruthy();
});

it('muestra al usuario que aportó el Motivo según su identidad aunque los nombres de Persona coincidan', () => {
  const reasonAuthor = { ...requester, userId: 'other', username: 'operador' };
  render(<ChangeReviewSection context={{ ...context, taskActors: { requester, initiator: requester, reasonAuthor } }} />);

  expect(screen.getByText('Aportado por').parentElement?.textContent).toBe('Aportado poroperadorAna Pérez');
  expect(screen.getByText('aperez (Ana Pérez)')).toBeTruthy();
  expect(screen.queryByText('Iniciador')).toBeNull();
});

it('presenta el origen autónomo y la autoría del Motivo generado por SATAxis', () => {
  render(<ChangeReviewSection context={{ ...context, taskActors: { initiator: system, reasonAuthor: system } }} />);

  expect(screen.getByText('Origen').parentElement?.textContent).toBe('OrigenSATAxis');
  expect(screen.getByText('Generado por SATAxis')).toBeTruthy();
  expect(screen.queryByText('Solicitado por')).toBeNull();
});
