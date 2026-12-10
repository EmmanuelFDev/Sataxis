import { normalizeMailStyle } from './mailTemplateStyles';

export interface MailTypography {
  block: string; fontSize: string; fontFamily: string; lineHeight: string; marginTop: string; marginBottom: string;
}
export const DEFAULT_MAIL_TYPOGRAPHY: MailTypography = {
  block: 'p', fontSize: '14px', fontFamily: 'Arial,Helvetica,sans-serif', lineHeight: '1.65', marginTop: '0px', marginBottom: '18px',
};
const blockSelector = 'p,div,h1,h2,h3,li';
function elementAt(range: Range): HTMLElement | null {
  const start = range.startContainer;
  if (start instanceof HTMLElement) {
    const child = start.childNodes[range.startOffset];
    return child instanceof HTMLElement ? child : child?.parentElement ?? start;
  }
  return start.parentElement;
}
export function readMailInlineFormat(editor: HTMLElement, range: Range) {
  const element = elementAt(range) ?? editor;
  const style = editor.ownerDocument.defaultView?.getComputedStyle(element);
  let underline = false;
  for (let node: HTMLElement | null = element; node && editor.contains(node); node = node.parentElement) {
    if (node.tagName === 'U' || node.style.textDecoration.includes('underline')) underline = true;
  }
  return { bold: style?.fontWeight === 'bold' || Number(style?.fontWeight) >= 600,
    italic: style?.fontStyle === 'italic', underline };
}
export function readMailTypography(editor: HTMLElement, range: Range): MailTypography {
  const element = elementAt(range) ?? editor;
  const block = element.closest<HTMLElement>(blockSelector);
  const tag = block && block !== editor ? block.tagName.toLowerCase() : 'p';
  const isFooter = editor.getAttribute('aria-label') === 'Pie institucional';
  const size = tag === 'h1' ? 28 : tag === 'h2' ? 23 : tag === 'h3' ? 15 : isFooter ? 12 : 14;
  const style = editor.ownerDocument.defaultView?.getComputedStyle(element);
  const blockStyle = block && editor.ownerDocument.defaultView?.getComputedStyle(block);
  const fontSize = normalizeMailStyle('font-size', style?.fontSize ?? '') ?? `${size}px`;
  const line = Number.parseFloat(blockStyle?.lineHeight ?? '') / Number.parseFloat(blockStyle?.fontSize ?? '');
  return {
    block: ['h1', 'h2', 'h3'].includes(tag) ? tag : 'p', fontSize,
    fontFamily: normalizeMailStyle('font-family', style?.fontFamily ?? '') ?? DEFAULT_MAIL_TYPOGRAPHY.fontFamily,
    lineHeight: Number.isFinite(line) ? String(Number(line.toFixed(2))) : tag === 'h1' || tag === 'h2' ? '1.3' : isFooter ? '1.6' : '1.65',
    marginTop: blockStyle?.marginTop || (tag === 'h3' ? '26px' : '0px'),
    marginBottom: blockStyle?.marginBottom || (tag === 'h2' ? '20px' : tag === 'h3' ? '10px' : isFooter ? '8px' : '18px'),
  };
}

export type MailInlineStyles = Partial<Pick<CSSStyleDeclaration, 'fontSize' | 'fontFamily' | 'fontWeight' | 'fontStyle' | 'textDecoration'>>;
/** Cambia el bloque completo, sin depender de formatBlock sobre variables no editables. */
export function formatMailBlockType(editor: HTMLElement, range: Range, tag: 'p' | 'h1' | 'h2' | 'h3'): Range {
  const start = range.startContainer; const end = range.endContainer;
  const startOffset = range.startOffset; const endOffset = range.endOffset;
  let blocks = Array.from(editor.querySelectorAll<HTMLElement>(blockSelector)).filter(block =>
    range.collapsed ? block.contains(start) : range.intersectsNode(block));
  if (!blocks.length && range.collapsed) {
    const block = elementAt(range)?.closest<HTMLElement>(blockSelector);
    if (block && block !== editor && editor.contains(block)) blocks = [block];
  }
  blocks = blocks.filter(block => !blocks.some(other => other !== block && block.contains(other)));
  const replacements = new Map<Node, Node>();
  if (!blocks.length) {
    const block = editor.ownerDocument.createElement(tag);
    block.append(...Array.from(editor.childNodes));
    if (!block.childNodes.length) block.append(editor.ownerDocument.createElement('br'));
    editor.append(block); replacements.set(editor, block);
  } else for (const block of blocks) {
    if (block.tagName.toLowerCase() === tag) continue;
    const replacement = editor.ownerDocument.createElement(tag); replacement.style.cssText = block.style.cssText;
    replacement.append(...Array.from(block.childNodes));
    if (block.tagName === 'LI') block.append(replacement);
    else block.replaceWith(replacement);
    replacements.set(block, replacement);
  }
  const next = editor.ownerDocument.createRange();
  next.setStart(replacements.get(start) ?? start, startOffset); next.setEnd(replacements.get(end) ?? end, endOffset);
  const selection = editor.ownerDocument.getSelection(); selection?.removeAllRanges(); selection?.addRange(next);
  return next;
}
/** Separa el formato anterior y posterior. Un subrayado del padre no admite anularse en un hijo. */
function clearInlineAncestors(editor: HTMLElement, wrapper: HTMLElement, styles: MailInlineStyles) {
  for (let ancestor = wrapper.parentElement; ancestor && ancestor !== editor && !ancestor.matches(blockSelector);) {
    const next = ancestor.parentElement;
    const clearWeight = styles.fontWeight === 'normal' && (ancestor.matches('b,strong') || !!ancestor.style.fontWeight);
    const clearItalic = styles.fontStyle === 'normal' && (ancestor.matches('i,em') || !!ancestor.style.fontStyle);
    const clearUnderline = styles.textDecoration === 'none' && (ancestor.matches('u') || !!ancestor.style.textDecoration);
    if (clearWeight || clearItalic || clearUnderline) {
      const beforeRange = editor.ownerDocument.createRange(); beforeRange.selectNodeContents(ancestor); beforeRange.setEndBefore(wrapper);
      const before = ancestor.cloneNode(false) as HTMLElement; before.append(beforeRange.extractContents());
      const afterRange = editor.ownerDocument.createRange(); afterRange.selectNodeContents(ancestor); afterRange.setStartAfter(wrapper);
      const after = ancestor.cloneNode(false) as HTMLElement; after.append(afterRange.extractContents());
      const middle = ancestor.matches('b,strong,i,em,u')
        ? editor.ownerDocument.createElement('span') : ancestor.cloneNode(false) as HTMLElement;
      middle.style.cssText = ancestor.style.cssText;
      if (clearWeight) middle.style.fontWeight = '';
      if (clearItalic) middle.style.fontStyle = '';
      if (clearUnderline) middle.style.textDecoration = '';
      // Si el elemento también aportaba otro formato, conservarlo.
      if (!clearWeight && ancestor.matches('b,strong')) middle.style.fontWeight = 'bold';
      if (!clearItalic && ancestor.matches('i,em')) middle.style.fontStyle = 'italic';
      if (!clearUnderline && ancestor.matches('u')) middle.style.textDecoration = 'underline';
      middle.append(...Array.from(ancestor.childNodes));
      ancestor.replaceWith(before, middle, after);
    }
    ancestor = next;
  }
}
/** Formatea la selección completa, incluidas las variables atómicas. No modifica sus tokens. */
export function formatMailSelection(editor: HTMLElement, range: Range, styles: MailInlineStyles): Range {
  const blocks = Array.from(editor.querySelectorAll<HTMLElement>(blockSelector))
    .filter(block => range.intersectsNode(block))
    .filter((block, _, all) => !all.some(other => other !== block && block.contains(other)));
  if (!range.collapsed && blocks.length > 1) {
    const parts = blocks.map(block => {
      const part = range.cloneRange();
      if (!block.contains(range.startContainer)) part.setStart(block, 0);
      if (!block.contains(range.endContainer)) part.setEnd(block, block.childNodes.length);
      return part;
    });
    const results = parts.map(part => formatMailSelection(editor, part, styles));
    const next = editor.ownerDocument.createRange();
    next.setStart(results[0].startContainer, results[0].startOffset);
    next.setEnd(results.at(-1)!.endContainer, results.at(-1)!.endOffset);
    const selection = editor.ownerDocument.getSelection(); selection?.removeAllRanges(); selection?.addRange(next);
    return next;
  }
  for (const token of editor.querySelectorAll('[data-template-var]')) {
    if (token.contains(range.startContainer)) range.setStartBefore(token);
    if (token.contains(range.endContainer)) range.setEndAfter(token);
  }
  const collapsed = range.collapsed;
  const wrapper = editor.ownerDocument.createElement('span');
  const fragment = range.extractContents();
  for (const property of ['fontSize', 'fontFamily', 'fontWeight', 'fontStyle', 'textDecoration'] as const) {
    const value = styles[property];
    if (value === undefined) continue;
    wrapper.style[property] = value;
    for (const child of fragment.querySelectorAll<HTMLElement>('[style]')) child.style[property] = '';
  }
  const strip = [styles.fontWeight ? 'strong,b' : '', styles.fontStyle ? 'em,i' : '', styles.textDecoration ? 'u' : ''].filter(Boolean).join(',');
  if (strip) for (const child of fragment.querySelectorAll(strip)) child.replaceWith(...Array.from(child.childNodes));
  wrapper.append(fragment);
  if (collapsed) wrapper.append(editor.ownerDocument.createTextNode('\u200B'));
  range.insertNode(wrapper);
  clearInlineAncestors(editor, wrapper, styles);
  const next = editor.ownerDocument.createRange();
  if (collapsed) { next.setStart(wrapper.firstChild!, 1); next.collapse(true); }
  else next.selectNodeContents(wrapper);
  const selection = editor.ownerDocument.getSelection(); selection?.removeAllRanges(); selection?.addRange(next);
  return next;
}

export function formatMailBlocks(editor: HTMLElement, range: Range, property: 'lineHeight' | 'marginTop' | 'marginBottom', value: string) {
  let blocks = Array.from(editor.querySelectorAll<HTMLElement>(blockSelector)).filter(block =>
    range.collapsed ? block.contains(range.startContainer) : range.intersectsNode(block));
  // No aplicar dos veces a contenedores externos si ya hay párrafos internos.
  blocks = blocks.filter(block => !blocks.some(other => other !== block && block.contains(other)));
  if (!blocks.length) {
    const block = editor.ownerDocument.createElement('p');
    if (!editor.querySelector(blockSelector)) { block.append(...Array.from(editor.childNodes)); editor.append(block); }
    else { block.append(editor.ownerDocument.createElement('br')); range.insertNode(block); }
    blocks = [block];
  }
  for (const block of blocks) block.style[property] = value;
}
