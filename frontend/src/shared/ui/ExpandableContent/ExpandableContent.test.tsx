// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, expect, it, vi } from 'vitest';
import { ExpandableText } from './ExpandableContent';

afterEach(() => { cleanup(); vi.restoreAllMocks(); });

function overflow() {
  vi.spyOn(HTMLElement.prototype, 'clientHeight', 'get').mockReturnValue(48);
  vi.spyOn(HTMLElement.prototype, 'scrollHeight', 'get').mockReturnValue(144);
}

it('expande y contrae sin alterar texto, saltos ni propagar acciones a la fila', () => {
  overflow(); const row = vi.fn(); const double = vi.fn();
  const text = 'Nombre: A · B; C\nSegunda línea completa';
  render(<div onClick={row} onDoubleClick={double}><ExpandableText text={text} label="Descripción" /></div>);
  const more = screen.getByRole('button', { name: 'Ver más: Descripción' });
  expect(more.getAttribute('aria-expanded')).toBe('false');
  fireEvent.click(more);
  expect(screen.getByRole('button', { name: 'Ver menos: Descripción' }).getAttribute('aria-expanded')).toBe('true');
  expect(document.body.textContent).toContain(text);
  fireEvent.doubleClick(more); expect(double).not.toHaveBeenCalled(); expect(row).not.toHaveBeenCalled();
  fireEvent.click(more); expect(more.getAttribute('aria-expanded')).toBe('false');
});

it('no muestra expansión cuando el contenido entra y reinicia la expansión al cambiar de valor', () => {
  overflow(); const view = render(<ExpandableText text="Original" />);
  fireEvent.click(screen.getByRole('button'));
  view.rerender(<ExpandableText text="Otra ficha" />);
  expect(screen.getByRole('button').getAttribute('aria-expanded')).toBe('false');
  vi.spyOn(HTMLElement.prototype, 'scrollHeight', 'get').mockReturnValue(20);
  view.rerender(<ExpandableText text="Corto" />);
  expect(screen.queryByRole('button')).toBeNull();
});

it('conserva la activación nativa con Enter y Espacio aunque la grilla consuma esas teclas', () => {
  overflow(); const parentKey = vi.fn();
  render(<div onKeyDown={event => { parentKey(event.key); event.preventDefault(); }}>
    <ExpandableText text="Texto extenso" />
  </div>);
  const button = screen.getByRole('button');
  expect(fireEvent.keyDown(button, { key: 'Enter' })).toBe(true);
  expect(fireEvent.keyDown(button, { key: ' ' })).toBe(true);
  expect(parentKey).not.toHaveBeenCalled();
  fireEvent.keyDown(button, { key: 'ArrowDown' });
  expect(parentKey).toHaveBeenCalledWith('ArrowDown');
});
