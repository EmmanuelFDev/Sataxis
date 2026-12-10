// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, expect, it, vi } from 'vitest';
import { MailTemplateEditorDialog } from './MailTemplateEditorDialog';
import { editorElementToTemplateHtml, templateDefinitions, templateHtmlToEditorHtml } from '../domain/mailTemplateRichText';
import { normalizeMailTemplateHref } from '../domain/mailTemplateLinks';
import { readMailImage } from '../domain/mailTemplateImages';
import { createMemoryRouter, RouterProvider } from 'react-router-dom';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { UnsavedChangesNavigationProvider } from '@/shared/hooks/UnsavedChangesNavigationProvider';

vi.mock('../domain/mailTemplateImages', async original => ({ ...await original<typeof import('../domain/mailTemplateImages')>(), readMailImage: vi.fn() }));
const png = 'data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jL1sAAAAASUVORK5CYII=';
afterEach(() => { cleanup(); vi.restoreAllMocks(); });

function setup(body = '<p>Antes Revisar Después</p>', templateId = 'ApprovalRequested') {
  const accept = vi.fn();
  render(<MailTemplateEditorDialog template={templateDefinitions.find(x => x.id === templateId)!} initialSubject="Solicitud" initialBody={body}
    initialFooter="SATAxis" onAccept={accept} onClose={vi.fn()} />);
  return { accept, body: screen.getByRole('textbox', { name: 'Contenido del correo' }) };
}
function select(node: Node, start: number, end = start) {
  const range = document.createRange(); range.setStart(node, start); range.setEnd(node, end);
  document.getSelection()!.removeAllRanges(); document.getSelection()!.addRange(range);
}

it('inserta un enlace al aviso con texto elegido, y edita o quita el mismo enlace sin duplicarlo', () => {
  const { body, accept } = setup(); fireEvent.focus(body);
  select(body.querySelector('p')!.firstChild!, 6, 13); fireEvent.mouseUp(body);
  fireEvent.click(screen.getByRole('button', { name: 'Insertar enlace' }));
  let dialog = within(screen.getByRole('dialog', { name: 'Insertar enlace' }));
  expect((dialog.getByLabelText('Texto visible') as HTMLInputElement).value).toBe('Revisar');
  expect(dialog.getByRole('combobox', { name: 'Destino del enlace' }).textContent).toContain('Detalle del aviso en SATAxis');
  fireEvent.change(dialog.getByLabelText('Texto visible'), { target: { value: 'Revisar solicitud' } });
  fireEvent.click(dialog.getByRole('button', { name: 'Aplicar' }));
  expect(body.querySelector('a')?.getAttribute('href')).toBe('{detailUrl}');
  expect(body.textContent).toBe('Antes Revisar solicitud Después');
  select(body.querySelector('a')!.firstChild!, 2); fireEvent.mouseUp(body);
  fireEvent.click(screen.getByRole('button', { name: 'Insertar enlace' }));
  dialog = within(screen.getByRole('dialog', { name: 'Editar enlace' }));
  fireEvent.change(dialog.getByLabelText('Texto visible'), { target: { value: 'Consultar aviso' } });
  fireEvent.click(dialog.getByRole('button', { name: 'Aplicar' }));
  expect(body.querySelectorAll('a')).toHaveLength(1); expect(body.querySelector('a')?.textContent).toBe('Consultar aviso');
  select(body.querySelector('a')!.firstChild!, 2); fireEvent.mouseUp(body);
  fireEvent.click(screen.getByRole('button', { name: 'Insertar enlace' }));
  fireEvent.click(within(screen.getByRole('dialog', { name: 'Editar enlace' })).getByRole('button', { name: 'Quitar enlace' }));
  expect(body.querySelector('a')).toBeNull(); expect(body.textContent).toBe('Antes Consultar aviso Después');
  fireEvent.click(screen.getByRole('button', { name: 'Aceptar' }));
  expect(accept).toHaveBeenCalledWith(expect.objectContaining({ body: '<p>Antes Consultar aviso Después</p>' }));
});

it('ofrece sólo web en plantillas sin contexto y rechaza destinos incompatibles antes de modificar el cuerpo', () => {
  const { body } = setup('<p>Enlace externo</p>', 'notification'); fireEvent.focus(body);
  select(body.querySelector('p')!.firstChild!, 0, 14); fireEvent.mouseUp(body);
  fireEvent.click(screen.getByRole('button', { name: 'Insertar enlace' }));
  const dialog = within(screen.getByRole('dialog', { name: 'Insertar enlace' }));
  expect(dialog.queryByText('Detalle del aviso en SATAxis')).toBeNull();
  fireEvent.change(dialog.getByLabelText('Dirección web'), { target: { value: 'mailto:persona@example.test' } });
  fireEvent.click(dialog.getByRole('button', { name: 'Aplicar' }));
  expect(dialog.getByRole('alert').textContent).toContain('HTTP'); expect(body.querySelector('a')).toBeNull();
  fireEvent.change(dialog.getByLabelText('Dirección web'), { target: { value: 'novasys.com.ar/contacto' } });
  fireEvent.click(dialog.getByRole('button', { name: 'Aplicar' }));
  expect(body.querySelector('a')?.getAttribute('href')).toBe('https://novasys.com.ar/contacto');
});

it('enlaza una imagen seleccionada y conserva sus bytes al editar o quitar el vínculo', () => {
  const { body } = setup(`<p><img src="${png}" alt="Marca" width="1" /></p>`);
  fireEvent.focus(body); const image = body.querySelector('img')!;
  const range = document.createRange(); range.selectNode(image);
  document.getSelection()!.removeAllRanges(); document.getSelection()!.addRange(range); fireEvent.mouseUp(body);
  fireEvent.click(screen.getByRole('button', { name: 'Insertar enlace' }));
  const dialog = within(screen.getByRole('dialog', { name: 'Insertar enlace' }));
  fireEvent.change(dialog.getByLabelText('Descripción de la imagen'), { target: { value: 'Marca institucional' } });
  fireEvent.click(dialog.getByRole('button', { name: 'Aplicar' }));
  expect(body.querySelector('a img')?.getAttribute('src')).toBe(png);
  expect(body.querySelector('a img')?.getAttribute('alt')).toBe('Marca institucional');
  select(body.querySelector('a')!, 0); fireEvent.mouseUp(body);
  fireEvent.click(screen.getByRole('button', { name: 'Insertar enlace' }));
  fireEvent.click(within(screen.getByRole('dialog', { name: 'Editar enlace' })).getByRole('button', { name: 'Quitar enlace' }));
  expect(body.querySelector('a')).toBeNull(); expect(body.querySelector('img')?.getAttribute('src')).toBe(png);
});

it('conserva imágenes seguras y enlaces heredados al editar, y descarta contenido activo o remoto', () => {
  const root = document.createElement('div');
  root.innerHTML = templateHtmlToEditorHtml(`<p><a href="{{DetailUrl}}">Revisar</a><img src="${png}" alt="Marca" width="120" onerror="alert(1)" /></p><img src="https://externo.test/a.png" />`, new Set(['{detailUrl}']));
  const html = editorElementToTemplateHtml(root);
  expect(html).toContain('href="{detailUrl}"'); expect(html).toContain(png); expect(html).toContain('width="120"');
  expect(html).not.toContain('onerror'); expect(html).not.toContain('externo.test');
  expect(normalizeMailTemplateHref('javascript:alert(1)')).toBeNull();
  expect(normalizeMailTemplateHref('https://usuario:clave@example.test')).toBeNull();
});

it('protege el borrador del enlace anidado ante Escape y conserva el editor padre', async () => {
  const close = vi.fn();
  const router = createMemoryRouter([{ path: '*', element: <UnsavedChangesNavigationProvider><SataxisDialogHost />
    <MailTemplateEditorDialog template={templateDefinitions.find(x => x.id === 'ApprovalRequested')!}
      initialSubject="Solicitud" initialBody="<p>Mensaje</p>" initialFooter="SATAxis" onAccept={vi.fn()} onClose={close} />
  </UnsavedChangesNavigationProvider> }]);
  render(<RouterProvider router={router} />);
  fireEvent.click(screen.getByRole('button', { name: 'Insertar enlace' }));
  fireEvent.change(screen.getByLabelText('Texto visible'), { target: { value: 'Borrador del enlace' } });
  fireEvent.keyDown(window, { key: 'Escape' });
  fireEvent.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  await waitFor(() => expect(screen.queryByRole('button', { name: 'Seguir editando' })).toBeNull());
  expect((screen.getByLabelText('Texto visible') as HTMLInputElement).value).toBe('Borrador del enlace');
  fireEvent.click(within(screen.getByRole('dialog', { name: 'Insertar enlace' })).getByRole('button', { name: 'Cancelar' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Descartar' }));
  await waitFor(() => expect(screen.queryByRole('dialog', { name: 'Insertar enlace' })).toBeNull());
  expect(close).not.toHaveBeenCalled(); expect(screen.getByRole('textbox', { name: 'Contenido del correo' }).textContent).toBe('Mensaje');
});

it('inserta imágenes en cuerpo y pie sin cambiarlos por defecto, y permite repetir la selección del archivo', async () => {
  vi.mocked(readMailImage).mockResolvedValue({ source: png, width: 1, alt: 'Marca' });
  const { body, accept } = setup('<p>Mensaje</p>');
  const footer = screen.getByRole('textbox', { name: 'Pie institucional' });
  expect(body.querySelector('img')).toBeNull(); expect(footer.querySelector('img')).toBeNull();
  const file = new File(['imagen'], 'marca.png', { type: 'image/png' });
  for (const editor of [body, footer]) {
    fireEvent.focus(editor); select(editor.querySelector('p')!.firstChild!, editor.textContent!.length); fireEvent.mouseUp(editor);
    fireEvent.click(screen.getByRole('button', { name: 'Insertar imagen' }));
    fireEvent.change(screen.getByLabelText('Archivo de imagen'), { target: { files: [file] } });
    await waitFor(() => expect(editor.querySelector('img')?.getAttribute('src')).toBe(png));
  }
  expect(screen.getByRole('button', { name: 'Insertar variable' }).hasAttribute('disabled')).toBe(true);
  fireEvent.click(screen.getByRole('button', { name: 'Aceptar' }));
  expect(accept).toHaveBeenCalledWith(expect.objectContaining({ body: expect.stringContaining(png), footer: expect.stringContaining(png) }));
});
