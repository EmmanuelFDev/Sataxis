// @vitest-environment jsdom
import { useState } from 'react';
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import * as accountsRepository from '../api/accountsRepository';
import type { Account, AccountViewDetail } from '../api/accountContracts';
import { AccountDetailDrawer } from './AccountDetailDrawer';

const account: Account = {
  id: '44444444-4444-4444-8444-444444444444', personId: null,
  technicalPlatformId: '66666666-6666-4666-8666-666666666666', technicalPlatformName: 'SQL', technicalPlatformCode: 'SQL',
  personName: null, personEmployeeNumber: null, username: 'cuenta-prueba', domain: null,
  accountType: 'Personal', status: 'Active', lastLoginAt: null, createdOnPlatformAt: null, expiresAt: null,
  isPrivileged: false, isTechnical: false, isOrphan: true, source: 'Manual', notes: 'Observación anterior',
  createdAt: '2026-11-19T00:00:00Z', createdBy: null, updatedAt: null, updatedBy: null, deletedAt: null, deletedBy: null,
  isDeleted: false, deletionPending: false, deletionTaskId: null, ownershipChangePending: false,
  ownershipChangeTaskId: null, governedOperations: [], pendingOperations: [], rowVersion: 'AQ==',
};
const clients: QueryClient[] = [];

function AccountPage({ keepId, nested }: { keepId: boolean; nested: boolean }) {
  const [open, setOpen] = useState(false);
  return <>
    <button onClick={() => setOpen(true)}>Abrir Cuenta de prueba</button>
    <AccountDetailDrawer accountId={!nested && (open || keepId) ? account.id : null}
      accountGroup={nested && (open || keepId) ? { accountId: account.id, accountName: account.username,
        platformName: 'SQL', status: account.status, accountDeletionPending: false, source: account, items: [] } : null}
      open={keepId ? open : undefined} readOnly onClose={() => setOpen(false)} />
  </>;
}

afterEach(() => {
  cleanup();
  clients.splice(0).forEach(client => client.clear());
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

it.each([[false, false], [true, false], [false, true], [true, true]])('confirma la misma Cuenta al reabrir aunque la caché siga fresca (conserva ID: %s, anidada: %s)', async (keepId, nested) => {
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
  vi.stubGlobal('matchMedia', () => ({ matches: false, addListener() {}, removeListener() {},
    addEventListener() {}, removeEventListener() {}, dispatchEvent() { return true; } }));
  let notes = account.notes;
  let detailReads = 0;
  vi.spyOn(accountsRepository, 'loadAccountViewDetail').mockImplementation(async id => {
    expect(id).toBe(account.id);
    detailReads++;
    const view: AccountViewDetail = { detail: { account: { ...account, notes }, technicalConnections: [] },
      hasPerson: false, groups: [], items: [] };
    return view;
  });
  vi.spyOn(api, 'raw').mockResolvedValue({ ianaId: 'America/Buenos_Aires', windowsId: 'Argentina Standard Time' });
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 120_000 } } });
  clients.push(client);
  render(<MemoryRouter><QueryClientProvider client={client}><AccountPage keepId={keepId} nested={nested} /></QueryClientProvider></MemoryRouter>);
  expect(detailReads).toBe(0);
  fireEvent.click(screen.getByRole('button', { name: 'Abrir Cuenta de prueba' }));
  await screen.findByText('Observación anterior');
  expect(detailReads).toBe(1);
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar detalle' }));
  await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
  notes = 'Observación confirmada después de perder el evento';
  fireEvent.click(screen.getByRole('button', { name: 'Abrir Cuenta de prueba' }));
  await screen.findByText(notes);
  expect(detailReads).toBe(2);
  expect(screen.getByRole('dialog', { name: 'cuenta-prueba' })).toBeTruthy();
});
