// @vitest-environment jsdom
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { modelSubmissionKey } from './modelSubmission';

const key = 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa';
const receipt = { id: 'bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb', applicationStatus: 'Applied', approvalStatus: 'NotRequired' };
beforeEach(() => { vi.resetModules(); localStorage.clear(); });
afterEach(() => { vi.unstubAllGlobals(); localStorage.clear(); });

it('genera una intención por guardado y excluye comandos técnicos y formularios de archivos', () => {
  const save = { method: 'POST', body: '{}' };
  const first = modelSubmissionKey('/api/businessprocesses', save);
  expect(first).toBeTruthy();
  expect(modelSubmissionKey('/api/businessprocesses', save)).not.toBe(first);
  expect(modelSubmissionKey('/api/accesschangetasks/actiongovernance/policies', save)).toBeTruthy();
  expect(modelSubmissionKey(`/api/sysusers/${key}/sysroles/sync`, save)).toBeTruthy();
  for (const path of ['/api/reports/query', '/api/reports/exports', `/api/scheduledjobs/${key}/runnow`,
    `/api/securitymatrices/${key}/publish`, `/api/accesschangetasks/${key}/retryapplication`]) {
    expect(modelSubmissionKey(path, save)).toBeUndefined();
  }
  expect(modelSubmissionKey('/api/securitymatrices', { ...save, body: new FormData() })).toBeUndefined();
});

it('conserva la misma clave al enviar una edición de cualquiera de las rutas locales', () => {
  const options = { method: 'PUT', body: '{}', headers: { 'Idempotency-Key': key } };
  for (const path of [
    `organizationtree/admin/nodes/unit/${key}`, `positions/${key}/laborrolemodel`, `laborroles/${key}/model`,
    `agile/roles/${key}/model`, `agile/tribes/${key}`, `technicalaccessmodels/technicalroles/${key}`,
    `technicalaccessmodels/technicalpermissions/${key}`, `businessapplications/${key}/definition`, `connectors/${key}`,
    `applications/${key}`, `applications/${key}/definition`,
    `technicalconnections/${key}`, `persons/${key}`, `persons/${key}/applicationconnectoraccountrecipients/mainaccount`,
    `persons/${key}/applicationconnectoraccountrecipients/accounts/${key}/model`,
  ]) expect(modelSubmissionKey(`/api/${path}`, options)).toBe(key);
  expect(modelSubmissionKey(`/api/businessapplications/${key}/execute`, options)).toBeUndefined();
  expect(modelSubmissionKey(`/api/applications/${key}/connectors`, { ...options, method: 'POST' })).toBe(key);
  expect(modelSubmissionKey(`/api/applications/${key}/connectors/${key}`, { ...options, method: 'DELETE' })).toBe(key);
  expect(modelSubmissionKey(`/api/applications/${key}/connectors/${key}/testaccountresolution`, { ...options, method: 'POST' })).toBeUndefined();
});

it.each(['corte', 'repetición'])('recupera una ficha sin repetir la escritura ni convertirla en una entidad por %s', async mode => {
  const writes: string[] = [];
  let reads = 0;
  vi.stubGlobal('fetch', vi.fn(async (url: string, options: RequestInit) => {
    if (url.includes('sataxis-runtime-config.json')) return Response.json({ apiBaseUrl: 'https://sataxis.example.invalid' });
    if (url.endsWith('/api/businessprocesses')) {
      writes.push(new Headers(options.headers).get('Idempotency-Key') ?? '');
      if (mode === 'corte') throw new TypeError('Desconexión');
      return Response.json(receipt, { headers: { 'Idempotency-Replayed': 'true' } });
    }
    if (url.endsWith('/api/modelchangesubmissions/' + key)) {
      reads++;
      return Response.json(receipt);
    }
    throw new Error('Ruta inesperada');
  }));
  const { api } = await import('./api');
  await expect(api.post('/api/businessprocesses', { name: 'Ventas' }, { headers: { 'Idempotency-Key': key } }))
    .rejects.toMatchObject({ name: 'ModelSubmissionRecovered', receipt });
  expect(writes).toEqual([key]);
  expect(reads).toBe(mode === 'corte' ? 1 : 0);
});
