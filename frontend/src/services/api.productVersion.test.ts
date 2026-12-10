// @vitest-environment jsdom
import { afterEach, describe, expect, it, vi } from 'vitest';
import { clearRuntimeConfigCache, getProductVersion, getProductBuildInfo, getProductVersionDetails } from './api';

afterEach(() => { clearRuntimeConfigCache(); vi.unstubAllGlobals(); });

describe('versión instalada del producto', () => {
  it('lee un producto nuevo desde el runtime sin recompilar la web', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(JSON.stringify({ version: '2.0.0', uiVersion: '1.5.0.0' }))));
    expect(await getProductVersion()).toBe('2.0.0');
  });

  it.each([undefined, '', '2.0.0.1', 200])('omite una versión ausente o inválida %s', async version => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(JSON.stringify({ version }))));
    expect(await getProductVersion()).toBeNull();
  });

  it('omite el número cuando falla la carga', async () => {
    vi.stubGlobal('fetch', vi.fn().mockRejectedValue(new Error('Sin conexión')));
    expect(await getProductVersion()).toBeNull();
  });
  it('conserva la identificación completa de una compilación de desarrollo', async () => {
    const data = { version: '1.0.0', buildId: 'a'.repeat(32), channel: 'development' };
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(JSON.stringify(data))));
    expect(await getProductVersion()).toBe('1.0.0');
    expect(await getProductBuildInfo()).toEqual({ buildId: data.buildId, channel: data.channel });
  });
  it.each([undefined, null, 0, -1, 1.5, '2', 2147483648])('rechaza una tanda QA inválida %s', async qaSequence => {
    const data = { version: '1.1.0', channel: 'qa', buildId: 'b'.repeat(32), qaSequence };
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(JSON.stringify(data))));
    expect(await getProductBuildInfo()).toBeNull();
    expect(await getProductVersion()).toBeNull();
  });

  it.each(['qa', 'release', 'otro'])('reconoce el canal efectivo %s', async channel => {
    const buildId = 'b'.repeat(32);
    const data = { version: '1.1.0', channel, buildId, qaSequence: 2 };
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(JSON.stringify(data))));
    expect(await getProductBuildInfo()).toEqual(channel === 'qa' ? { buildId, channel, qaSequence: 2 } :
      channel === 'release' ? { buildId, channel } : null);
    expect(await getProductVersion()).toBe(channel === 'otro' ? null : '1.1.0');
  });

  it.each(['v1.0.0-rc.3', 'v1.0.0-rc.2'])('coteja el tag %s con la identidad QA', async rcTag => {
    const buildId = 'b'.repeat(32);
    const data = { version: '1.0.0', channel: 'qa', buildId, qaSequence: 3, rcTag };
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(JSON.stringify(data))));
    expect(await getProductBuildInfo()).toEqual(rcTag.endsWith('.3') ? { buildId, channel: 'qa', qaSequence: 3, rcTag } : null);
  });

  it('omite una identificación incompleta en lugar de inventarla', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(JSON.stringify({ version: '1.0.0' }))));
    expect(await getProductBuildInfo()).toBeNull();
  });

  it.each([
    { rcTag: 'v1.1.0-rc.2', uiVersion: '1.0.2.0', webVersion: '1.0.2.0', sourceCandidate: 'v1.1.0-rc.2' },
    { rcTag: 'v1.2.0-rc.2', uiVersion: '1.0.2', webVersion: null, sourceCandidate: null },
  ])('lee solo detalles publicados y válidos para el producto', async ({ rcTag, uiVersion, webVersion, sourceCandidate }) => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(JSON.stringify({ version: '1.1.0', channel: 'release', rcTag, uiVersion }))));
    expect(await getProductVersionDetails()).toEqual({ webVersion, sourceCandidate });
  });
});
