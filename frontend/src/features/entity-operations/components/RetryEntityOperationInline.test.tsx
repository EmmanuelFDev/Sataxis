// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, expect, it, vi } from 'vitest';
import { RetryEntityOperationInline } from './RetryEntityOperationInline';
import { RetryRootOperationInline } from './RetryRootOperationInline';
import type { OperationReasonMode } from '@/features/access-approval-policy/domain/accessApprovalPolicyTypes';

let reasonMode: OperationReasonMode = 'Optional';
vi.mock('@/shared/governed-operations/useGeneralOperationReasonMode', () => ({
  useGeneralOperationReasonMode: () => reasonMode,
}));
vi.mock('@/shared/hooks/useToastNotification', () => ({
  useToastNotification: () => ({ notifyPromise: (request: Promise<unknown>) => request }),
}));
vi.mock('@/shared/hooks/useUnsavedChangesGuard', () => ({
  useUnsavedChangesGuard: () => ({
    discardThen: (action: () => void) => action(),
    markSaved: vi.fn(),
  }),
}));

afterEach(() => { cleanup(); reasonMode = 'Optional'; });

const variants = [
  ['principal', 'Hidden'], ['principal', 'Optional'], ['principal', 'Required'],
  ['derivados', 'Hidden'], ['derivados', 'Optional'], ['derivados', 'Required'],
] as const;

function setup(kind: 'principal' | 'derivados', dismissOnSubmit = false) {
  let accept!: (value: { accepted: number; skipped: number; messages: string[] }) => void;
  let reject!: (reason: Error) => void;
  const request = new Promise<{ accepted: number; skipped: number; messages: string[] }>((resolve, fail) => {
    accept = resolve; reject = fail;
  });
  const confirm = vi.fn(() => request);
  const close = vi.fn(); const completed = vi.fn(); const pending = vi.fn();
  render(kind === 'principal' ? <RetryRootOperationInline onConfirm={confirm} onCancel={vi.fn()}
    onClose={close} onCompleted={completed} allowed dismissOnSubmit={dismissOnSubmit} /> : <RetryEntityOperationInline
    plan={{ rootId: 'root', rootRowVersion: 'version', failedCount: 1, blockedCount: 0,
      targets: [{ id: 'child', rowVersion: 'child-version' }], blockReasons: [] }}
    presentation="menu" onConfirm={confirm} onCancel={vi.fn()} onClose={close}
    onCompleted={completed} onPendingChange={pending} dismissOnSubmit={dismissOnSubmit} />);
  if (reasonMode !== 'Hidden') fireEvent.change(screen.getByRole('textbox', { name: /^Motivo/ }),
    { target: { value: 'Conservar lo revisado' } });
  return { accept, reject, confirm, close, completed, pending };
}

it.each(variants)('espera la aceptación HTTP del reintento %s con Motivo %s', async (kind, mode) => {
  reasonMode = mode;
  const context = setup(kind);
  fireEvent.click(screen.getByRole('button', { name: 'Reintentar' }));
  expect(context.confirm).toHaveBeenCalledOnce();
  expect(context.close).not.toHaveBeenCalled();
  expect(context.completed).not.toHaveBeenCalled();
  expect((screen.getByRole('button', { name: 'Cancelar' }) as HTMLButtonElement).disabled).toBe(true);
  expect(screen.queryByRole('textbox') === null).toBe(mode === 'Hidden');
  if (kind === 'derivados') expect(context.pending).toHaveBeenLastCalledWith(true);
  await act(async () => context.accept({ accepted: 1, skipped: 0, messages: [] }));
  await waitFor(() => expect(context.completed).toHaveBeenCalledOnce());
  expect(context.close).not.toHaveBeenCalled();
  if (kind === 'derivados') expect(context.pending).toHaveBeenLastCalledWith(false);
});

it.each(['principal', 'derivados'] as const)('cierra al enviar el reintento %s desde la píldora y deja el resultado al toast', kind => {
  const context = setup(kind, true);
  fireEvent.click(screen.getByRole('button', { name: 'Reintentar' }));

  expect(context.confirm).toHaveBeenCalledOnce();
  expect(context.close).toHaveBeenCalledOnce();
  expect(context.completed).not.toHaveBeenCalled();
  expect(context.pending).not.toHaveBeenCalled();
});

it.each(variants)('conserva la confirmación y muestra el rechazo del reintento %s con Motivo %s', async (kind, mode) => {
  reasonMode = mode;
  const context = setup(kind);
  fireEvent.click(screen.getByRole('button', { name: 'Reintentar' }));
  await act(async () => context.reject(new Error('No se aceptó el reintento')));
  expect(await screen.findByText('No se aceptó el reintento')).toBeTruthy();
  expect(context.close).not.toHaveBeenCalled(); expect(context.completed).not.toHaveBeenCalled();
  expect((screen.getByRole('button', { name: 'Reintentar' }) as HTMLButtonElement).disabled).toBe(false);
  if (mode === 'Hidden') expect(screen.queryByRole('textbox')).toBeNull();
  else expect((screen.getByRole('textbox', { name: /^Motivo/ }) as HTMLTextAreaElement).value).toBe('Conservar lo revisado');
  if (kind === 'derivados') expect(context.pending).toHaveBeenLastCalledWith(false);
});
