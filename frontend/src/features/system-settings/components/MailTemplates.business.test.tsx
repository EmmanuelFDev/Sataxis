// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { createMemoryRouter, RouterProvider } from 'react-router-dom';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { UnsavedChangesNavigationProvider } from '@/shared/hooks/UnsavedChangesNavigationProvider';
import { api } from '@/services/api';
import { templateDefinitions, templateHtmlToEditorHtml, editorElementToTemplateHtml } from '../domain/mailTemplateRichText';
import { MailTemplateEditorDialog } from './MailTemplateEditorDialog';

const originalScrollIntoView = Object.getOwnPropertyDescriptor(HTMLElement.prototype, 'scrollIntoView');
beforeEach(() => {
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
  Object.defineProperty(HTMLElement.prototype, 'scrollIntoView', { configurable: true, value: vi.fn() });
});
afterEach(() => {
  cleanup(); vi.restoreAllMocks(); vi.unstubAllGlobals();
  if (originalScrollIntoView) Object.defineProperty(HTMLElement.prototype, 'scrollIntoView', originalScrollIntoView);
  else Reflect.deleteProperty(HTMLElement.prototype, 'scrollIntoView');
});

it('filtra por etiqueta, descripción y token sin perder la posición del borrador; Escape cierra sólo el selector', async () => {
  const close = vi.fn();
  const accept = vi.fn();
  const template = templateDefinitions.find(x => x.id === 'ApprovalRequested')!;
  render(<MailTemplateEditorDialog template={template} initialSubject="Solicitud" initialBody="<p>Antes Después</p>" initialFooter="SATAxis" onAccept={accept} onClose={close} />);
  const body = screen.getByRole('textbox', { name: 'Contenido del correo' });
  fireEvent.focus(body);
  const text = body.querySelector('p')!.firstChild!;
  const range = document.createRange(); range.setStart(text, 6); range.collapse(true);
  document.getSelection()!.removeAllRanges(); document.getSelection()!.addRange(range);
  fireEvent.mouseUp(body);
  fireEvent.click(screen.getByRole('button', { name: 'Insertar variable' }));
  const search = await screen.findByRole('combobox', { name: 'Filtrar variables' });
  fireEvent.change(search, { target: { value: 'justificacion' } });
  const option = await screen.findByRole('option', { name: /Motivo de la solicitud/ });
  fireEvent.click(option);
  expect(body.textContent).toContain('Antes Motivo de la solicitud Después');
  expect(close).not.toHaveBeenCalled();
  fireEvent.click(screen.getByRole('button', { name: 'Insertar variable' }));
  fireEvent.change(await screen.findByRole('combobox', { name: 'Filtrar variables' }), { target: { value: 'currentLevel' } });
  await screen.findByRole('option', { name: /Nivel actual/ });
  fireEvent.keyDown(window, { key: 'Escape' });
  await waitFor(() => expect(screen.queryByRole('combobox', { name: 'Filtrar variables' })).toBeNull());
  expect(close).not.toHaveBeenCalled();
  fireEvent.click(screen.getByRole('button', { name: 'Aceptar' }));
  expect(accept).toHaveBeenCalledWith(expect.objectContaining({ body: '<p>Antes {operationReason} Después</p>' }));
});

it('conserva las variables, las llaves heredadas y el enlace dinámico al editar HTML', () => {
  const root = document.createElement('div');
  root.innerHTML = templateHtmlToEditorHtml('<p>{{Message}}</p><p><a href="{{DetailUrl}}">Abrir en SATAxis</a></p>', new Set(['{message}', '{detailUrl}']));
  expect(root.textContent).toContain('Mensaje');
  expect(editorElementToTemplateHtml(root)).toBe('<p>{message}</p><p><a href="{detailUrl}">Abrir en SATAxis</a></p>');
  expect(templateDefinitions.filter(x => x.subjectKey.startsWith('MailTemplateApproval'))).toHaveLength(2);
});

it('conserva títulos, separadores, nombre destacado y saltos al editar una plantilla profesional', () => {
  const html = '<h2>Solicitud aprobada</h2><p><strong>«{resource}»</strong></p><p>{message}<br/>Otra línea</p><h3>Cambios</h3><p>{changes}</p><hr />';
  const root = document.createElement('div');
  root.innerHTML = templateHtmlToEditorHtml(html, new Set(['{resource}', '{message}', '{changes}']));
  expect(editorElementToTemplateHtml(root)).toBe(html);
});

it('protege el borrador ante Cancelar y Escape con el diálogo real, y conserva lo ingresado al rechazar el descarte', async () => {
  const close = vi.fn();
  const template = templateDefinitions.find(x => x.id === 'ApprovalRequested')!;
  const router = createMemoryRouter([{ path: '*', element: <UnsavedChangesNavigationProvider><SataxisDialogHost />
    <MailTemplateEditorDialog template={template} initialSubject="Solicitud {reference}" initialBody="<p>{message}</p>" initialFooter="SATAxis" onAccept={vi.fn()} onClose={close} />
  </UnsavedChangesNavigationProvider> }]);
  render(<RouterProvider router={router} />);
  const footer = screen.getByRole('textbox', { name: 'Pie institucional' });
  footer.innerHTML = '<p>Pie conservado</p>'; fireEvent.input(footer);
  fireEvent.click(screen.getByRole('button', { name: 'Cancelar' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  await waitFor(() => expect(screen.queryByRole('button', { name: 'Seguir editando' })).toBeNull());
  expect(close).not.toHaveBeenCalled(); expect(footer.textContent).toBe('Pie conservado');
  fireEvent.keyDown(document, { key: 'Escape' });
  fireEvent.click(await screen.findByRole('button', { name: 'Descartar' }));
  await waitFor(() => expect(close).toHaveBeenCalledTimes(1));
});

it('solicita la vista previa al renderizador del servidor sin enviar ni guardar el borrador', async () => {
  const raw = vi.spyOn(api, 'raw').mockResolvedValue({ subject: 'Solicitud SOL-001', body: '<p>María Pérez</p>' });
  const accept = vi.fn();
  render(<MailTemplateEditorDialog template={templateDefinitions.find(x => x.id === 'ApprovalRequested')!}
    initialSubject="Solicitud {reference}" initialBody="<p>{message}</p>" initialFooter="SATAxis" publicBaseUrl="https://sataxis.example" onAccept={accept} onClose={vi.fn()} />);
  const previewToggle = screen.getByRole('button', { name: 'Vista previa' });
  const closeButton = screen.getByTitle('Cerrar');
  expect(previewToggle.parentElement).toBe(closeButton.parentElement);
  expect(previewToggle.nextElementSibling).toBe(closeButton);
  expect(previewToggle.getAttribute('aria-pressed')).toBe('false');
  fireEvent.click(previewToggle);
  await screen.findByText('Solicitud SOL-001'); expect(raw).toHaveBeenCalledWith('/api/configuration/mail/preview', expect.objectContaining({ method: 'POST' }));
  expect(previewToggle.getAttribute('aria-pressed')).toBe('true');
  expect(screen.getByTitle('Contenido del correo').getAttribute('sandbox')).toBe(''); expect(accept).not.toHaveBeenCalled();
  fireEvent.click(previewToggle);
  expect(screen.queryByTitle('Contenido del correo')).toBeNull();
  expect(previewToggle.getAttribute('aria-pressed')).toBe('false');
});
