// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { MailTemplateEditorDialog } from './MailTemplateEditorDialog';
import { editorElementToTemplateHtml, templateDefinitions, templateHtmlToEditorHtml } from '../domain/mailTemplateRichText';
import { formatMailBlocks, formatMailBlockType, formatMailSelection } from '../domain/mailTemplateFormatting';
import { normalizeMailStyle } from '../domain/mailTemplateStyles';
import { createMemoryRouter, RouterProvider } from 'react-router-dom';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { UnsavedChangesNavigationProvider } from '@/shared/hooks/UnsavedChangesNavigationProvider';

beforeEach(() => {
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
  Object.defineProperty(HTMLElement.prototype, 'scrollIntoView', { configurable: true, value: vi.fn() });
  Object.defineProperty(HTMLElement.prototype, 'hasPointerCapture', { configurable: true, value: () => false });
  Object.defineProperty(HTMLElement.prototype, 'setPointerCapture', { configurable: true, value: vi.fn() });
  Object.defineProperty(HTMLElement.prototype, 'releasePointerCapture', { configurable: true, value: vi.fn() });
});
afterEach(() => { cleanup(); document.querySelectorAll('.test-mail-root').forEach(root => root.remove()); vi.restoreAllMocks(); vi.unstubAllGlobals(); });
function editor(html: string) {
  const root = document.createElement('div'); root.className = 'test-mail-root';
  root.innerHTML = templateHtmlToEditorHtml(html, new Set(['{resource}'])); document.body.append(root); return root;
}
it('conserva tipografía y espaciado al editar y rechaza CSS ajeno al correo', () => {
  const root = editor('<p style="text-align:center;font-size:18px;line-height:1.8;margin-top:12px;margin-bottom:24px;position:fixed;background:url(https://externo.test)"><span style="font-family:Georgia,serif">{resource}</span></p>');
  const html = editorElementToTemplateHtml(root);
  for (const style of ['font-size:18px', 'line-height:1.8', 'margin-top:12px', 'font-family:Georgia,serif']) expect(html).toContain(style);
  expect(html).not.toContain('externo'); expect(html).not.toContain('position'); expect(html).toContain('{resource}');
  expect(normalizeMailStyle('font-size', '400px')).toBeNull(); expect(normalizeMailStyle('margin-top', '-8px')).toBeNull();
  expect(normalizeMailStyle('line-height', 'calc(1 + 1)')).toBeNull();
});
it('aplica negrita a la variable completa y conserva el token al quitarla o cambiar su tamaño', () => {
  const root = editor('<p>«{resource}»</p>'); const range = document.createRange(); range.selectNodeContents(root.firstChild!);
  const formatted = formatMailSelection(root, range, { fontWeight: 'bold', fontSize: '20px' });
  expect(editorElementToTemplateHtml(root)).toContain('<strong>«{resource}»</strong>');
  expect(editorElementToTemplateHtml(root)).toContain('font-size:20px');
  formatMailSelection(root, formatted, { fontWeight: 'normal' });
  expect(editorElementToTemplateHtml(root)).not.toContain('<strong>'); expect(editorElementToTemplateHtml(root)).toContain('{resource}');
  expect(root.querySelector('[data-template-var]')?.getAttribute('contenteditable')).toBe('false');
});
it('prepara el formato antes de insertar una variable sin emitir caracteres invisibles', () => {
  const root = editor('<p></p>'); const range = document.createRange(); range.selectNodeContents(root.firstChild!); range.collapse(true);
  const caret = formatMailSelection(root, range, { fontWeight: 'bold' });
  const token = document.createElement('span'); token.dataset.templateVar = '{resource}'; token.textContent = 'Recurso'; caret.insertNode(token);
  expect(editorElementToTemplateHtml(root)).toContain('<strong>{resource}</strong>'); expect(editorElementToTemplateHtml(root)).not.toContain('\u200B');
});
it('quita el subrayado de una selección sin quitarlo al texto anterior y posterior', () => {
  const root = editor('<p><u>Antes <em>{resource}</em> después</u></p>');
  const range = document.createRange(); range.selectNodeContents(root.querySelector('em')!);
  formatMailSelection(root, range, { textDecoration: 'none' });
  const token = root.querySelector('[data-template-var]')!;
  expect(token.closest('u')).toBeNull(); expect(token.closest('em')).not.toBeNull();
  const html = editorElementToTemplateHtml(root);
  expect(html).toContain('<u>Antes '); expect(html).toContain(' después</u>'); expect(html).toContain('{resource}');
});
it('aplica interlineado y espaciado sólo a los párrafos seleccionados', () => {
  const root = editor('<p>Primero</p><p>Segundo</p>'); const range = document.createRange(); range.selectNodeContents(root.firstChild!);
  formatMailBlocks(root, range, 'lineHeight', '1.8'); formatMailBlocks(root, range, 'marginBottom', '24px');
  expect((root.firstChild as HTMLElement).style.lineHeight).toBe('1.8'); expect((root.lastChild as HTMLElement).getAttribute('style')).toBeNull();
});
it('aplica el tamaño a varios bloques sin envolver párrafos dentro de un span', () => {
  const root = editor('<h2>Título</h2><p>{resource}</p>'); const range = document.createRange(); range.selectNodeContents(root);
  formatMailSelection(root, range, { fontSize: '20px' });
  expect(root.querySelector('span > p, span > h2')).toBeNull();
  expect(root.querySelector('h2 > span')?.getAttribute('style')).toContain('font-size: 20px');
  expect(root.querySelector('p > span')?.getAttribute('style')).toContain('font-size: 20px');
});
it('cambia el párrafo completo junto a variables sin anidar bloques y conserva el cursor', () => {
  const root = editor('<h2>Operación<br/>«{resource}»</h2><p>Siguiente</p>');
  const quote = root.querySelector('h2')!.lastChild!; const range = document.createRange(); range.setStart(quote,1); range.collapse(true);
  const next = formatMailBlockType(root, range, 'p');
  expect(root.querySelector('h2')).toBeNull(); expect(root.children).toHaveLength(2);
  expect(root.querySelector('p p')).toBeNull(); expect(next.startContainer).toBe(quote); expect(next.startOffset).toBe(1);
  expect(editorElementToTemplateHtml(root)).toContain('«{resource}»');
  formatMailBlockType(root, next, 'h3'); expect(root.firstElementChild?.tagName).toBe('H3');
});
it('restaura la selección al elegir tamaño desde el control real y conserva el pie y asunto', async () => {
  const user = userEvent.setup(); const accept = vi.fn();
  render(<MailTemplateEditorDialog template={templateDefinitions.find(x => x.id === 'ApprovalLevelCompleted')!}
    initialSubject="Nivel {level}" initialBody="<p>Texto elegido</p>" initialFooter="Firma" onAccept={accept} onClose={vi.fn()} />);
  expect(screen.getByRole('combobox', {name:'Tipo de texto'})).toBeTruthy();
  expect(screen.getByRole('combobox', {name:'Tamaño de texto'})).toBeTruthy();
  expect(screen.queryByRole('button', {name:'Insertar párrafo'})).toBeNull();
  expect(screen.queryByRole('button', {name:'Insertar salto de línea'})).toBeNull();
  const body = screen.getByRole('textbox', { name: 'Contenido del correo' }); fireEvent.focus(body);
  const range = document.createRange(); range.selectNodeContents(body.firstChild!);
  document.getSelection()!.removeAllRanges(); document.getSelection()!.addRange(range); fireEvent.mouseUp(body);
  await user.click(screen.getByRole('combobox', { name: 'Tamaño de texto' })); await user.click(screen.getByRole('option', { name: /^20 px$/ }));
  await waitFor(() => expect(body.innerHTML).toContain('font-size: 20px'));
  await waitFor(() => expect(document.activeElement).toBe(body));
  await user.click(screen.getByRole('button', {name:'Estilo de párrafo'}));
  await user.click(screen.getByRole('combobox', {name:'Estilo'}));
  await user.click(screen.getByRole('option', {name:/^Subtítulo$/}));
  expect(body.firstElementChild?.tagName).toBe('H3');
  await waitFor(() => expect(document.activeElement).toBe(body));
  const formattedBody = body.innerHTML;
  await user.click(screen.getByRole('button', {name:'Estilo de párrafo'}));
  expect(screen.getByRole('combobox', {name:'Tamaño de texto'})).toBeTruthy();
  expect(body.innerHTML).toBe(formattedBody);
  fireEvent.click(screen.getByRole('button', { name: /^Aceptar$/ }));
  expect(accept).toHaveBeenCalledWith(expect.objectContaining({ subject: 'Nivel {level}', footer: 'Firma', body: expect.stringContaining('font-size:20px') }));
}, 15000);
it('Escape cierra sólo el selector y conserva el borrador limpio o modificado', async () => {
  const user = userEvent.setup(); const close = vi.fn();
  const router = createMemoryRouter([{path:'*',element:<UnsavedChangesNavigationProvider><SataxisDialogHost />
    <MailTemplateEditorDialog template={templateDefinitions.find(x => x.id === 'ApprovalLevelCompleted')!}
      initialSubject="Asunto" initialBody="<p>Texto original</p>" initialFooter="Firma" onAccept={vi.fn()} onClose={close} />
  </UnsavedChangesNavigationProvider>}]);
  render(<RouterProvider router={router} />);
  const body = screen.getByRole('textbox', {name:'Contenido del correo'});
  for (const modified of [false,true]) {
    if (modified) { body.textContent = 'Borrador conservado'; fireEvent.input(body); }
    await user.click(screen.getByRole('combobox', {name:'Tipo de texto'}));
    await user.keyboard('{Escape}');
    expect(screen.queryByRole('listbox')).toBeNull(); expect(close).not.toHaveBeenCalled();
    expect(screen.queryByRole('dialog', {name:'Cambios sin guardar'})).toBeNull();
    expect(body.textContent).toBe(modified ? 'Borrador conservado' : 'Texto original');
  }
});
