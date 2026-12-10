// @vitest-environment jsdom
import { act, renderHook } from '@testing-library/react';
import { expect, it } from 'vitest';
import { useEditBaseline } from './useEditBaseline';

type Item = { id: string; name: string; rowVersion: string };

it('conserva la versión inicial durante la edición y adopta la nueva al cancelarla', () => {
  const initial: Item = { id: 'uno', name: 'Inicial', rowVersion: 'v1' };
  const changed: Item = { id: 'uno', name: 'Desde otra sesión', rowVersion: 'v2' };
  const hook = renderHook(
    ({ item, isEditing }: { item: Item; isEditing: boolean }) =>
      useEditBaseline(item, { isEditing }),
    { initialProps: { item: initial, isEditing: false } },
  );

  act(() => {
    hook.result.current.prepareEditing(initial);
    hook.result.current.onIsEditingChange(true);
  });
  hook.rerender({ item: initial, isEditing: true });
  hook.rerender({ item: changed, isEditing: true });
  expect(hook.result.current.baseline).toEqual(initial);

  hook.rerender({ item: changed, isEditing: false });
  expect(hook.result.current.baseline).toEqual(changed);
});

it('usa la lectura fresca al entrar en edición aunque el render todavía tenga la anterior', () => {
  const initial: Item = { id: 'uno', name: 'Inicial', rowVersion: 'v1' };
  const fresh: Item = { id: 'uno', name: 'Actual', rowVersion: 'v2' };
  const hook = renderHook(
    ({ item, isEditing }: { item: Item; isEditing: boolean }) =>
      useEditBaseline(item, { isEditing }),
    { initialProps: { item: initial, isEditing: false } },
  );

  act(() => {
    hook.result.current.prepareEditing(fresh);
    hook.result.current.onIsEditingChange(true);
  });
  hook.rerender({ item: fresh, isEditing: true });
  expect(hook.result.current.baseline).toEqual(fresh);
});

it('mantiene un guardado confirmado hasta que la ficha observe su versión', () => {
  const initial: Item = { id: 'uno', name: 'Inicial', rowVersion: 'v1' };
  const saved: Item = { id: 'uno', name: 'Guardado', rowVersion: 'v2' };
  const hook = renderHook(
    ({ item }: { item: Item }) => useEditBaseline(item),
    { initialProps: { item: initial } },
  );

  act(() => hook.result.current.acceptSaved(saved));
  expect(hook.result.current.baseline).toEqual(saved);
  hook.rerender({ item: { ...initial } });
  expect(hook.result.current.baseline).toEqual(saved);
  hook.rerender({ item: { ...saved } });
  expect(hook.result.current.baseline).toEqual(saved);
});
