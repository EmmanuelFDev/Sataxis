import {
  useCallback,
  useEffect,
  useMemo,
  useRef,
  useState,
  type ClipboardEvent,
  type KeyboardEvent as ReactKeyboardEvent,
  type MouseEvent as ReactMouseEvent,
} from "react";
import {
  AlignCenter,
  AlignJustify,
  AlignLeft,
  AlignRight,
  Bold,
  Eye,
  EyeOff,
  ImagePlus,
  Italic,
  Link,
  List,
  ListOrdered,
  Minus,
  RemoveFormatting,
  Underline,
} from "lucide-react";
import Button from "@/components/ui/AxisButton/Button";
import { cn } from "@/lib/utils";
import './MailTemplateEditorDialog.css';
import { MailTemplateTypographyToolbar } from './MailTemplateTypographyToolbar';
import { DEFAULT_MAIL_TYPOGRAPHY, formatMailBlocks, formatMailBlockType, formatMailSelection, readMailInlineFormat, readMailTypography, type MailTypography } from '../domain/mailTemplateFormatting';
import { normalizeMailStyle } from '../domain/mailTemplateStyles';
import { MailTemplatePreviewResult, useMailTemplatePreview } from './MailTemplatePreview';
import { MailTemplateVariablePicker } from './MailTemplateVariablePicker';
import { MailTemplateLinkDialog, type MailLinkDraft } from './MailTemplateLinkDialog';
import { NOTICE_DETAIL_HREF } from '../domain/mailTemplateLinks';
import { MAX_MAIL_CONTENT_LENGTH, readMailImage } from '../domain/mailTemplateImages';
import { useUnsavedChangesGuard } from "@/shared/hooks/useUnsavedChangesGuard";
import { ActionModalLayout } from "@/shared/ui/Modal/ActionModalLayout";
import {
  createVariableTokenElement,
  editorElementToTemplateHtml,
  editorElementToTemplateSubject,
  footerHtmlToEditorHtml,
  templateDefinitions,
  templateHtmlToEditorHtml,
  templateSubjectToEditorHtml,
  upgradeTypedVariablesInElement,
} from "../domain/mailTemplateRichText";

export type MailTemplateDefinition = (typeof templateDefinitions)[number];

export interface MailTemplateDraft {
  subject: string;
  body: string;
  footer: string;
}

export interface MailTemplateEditorDialogProps {
  template: MailTemplateDefinition;
  initialSubject: string;
  initialBody: string;
  initialFooter: string;
  publicBaseUrl?: string;
  onAccept: (draft: MailTemplateDraft) => void;
  onClose: () => void;
}

const TOOLBAR_BTN_CLASS =
  "!p-0 !m-0 !border-0 !rounded-md h-8 w-8 inline-flex items-center justify-center bg-transparent text-zinc-500 hover:bg-zinc-100 hover:text-zinc-900 active:bg-zinc-200/70 focus:bg-transparent transition-colors cursor-pointer !font-normal shrink-0";

interface ActiveFormatState {
  bold: boolean;
  italic: boolean;
  underline: boolean;
  alignLeft: boolean;
  alignCenter: boolean;
  alignRight: boolean;
  alignJustify: boolean;
  unorderedList: boolean;
  link: boolean;
}

const EMPTY_FORMAT_STATE: ActiveFormatState = {
  bold: false,
  italic: false,
  underline: false,
  alignLeft: false,
  alignCenter: false,
  alignRight: false,
  alignJustify: false,
  unorderedList: false,
  link: false,
};

function safeQueryCommandState(command: string): boolean {
  try {
    return typeof document.queryCommandState === "function"
      ? document.queryCommandState(command)
      : false;
  } catch {
    return false;
  }
}

export function MailTemplateEditorDialog({
  template,
  initialSubject,
  initialBody,
  initialFooter,
  publicBaseUrl = "https://sataxis.example",
  onAccept,
  onClose,
}: MailTemplateEditorDialogProps) {
  const [typography, setTypography] = useState<MailTypography>(DEFAULT_MAIL_TYPOGRAPHY);
  const [subject, setSubject] = useState(initialSubject);
  const [body, setBody] = useState(initialBody);
  const [footer, setFooter] = useState(initialFooter);
  const [activeField, setActiveField] = useState<"subject" | "body" | "footer">("body");
  const [linkDraft, setLinkDraft] = useState<MailLinkDraft | null>(null);
  const [imageBusy, setImageBusy] = useState(false);
  const [imageError, setImageError] = useState('');
  const imageInputRef = useRef<HTMLInputElement>(null);
  const mountedRef = useRef(true);
  const imageTargetRef = useRef<{ field: 'body' | 'footer'; range: Range | null } | null>(null);
  const linkTargetRef = useRef<{ editor: HTMLDivElement; range: Range; anchor: HTMLAnchorElement | null; image: HTMLImageElement | null } | null>(null);
  useEffect(() => { mountedRef.current = true; return () => { mountedRef.current = false; }; }, []);
  const [formatState, setFormatState] =
    useState<ActiveFormatState>(EMPTY_FORMAT_STATE);

  const subjectEditorRef = useRef<HTMLDivElement | null>(null);
  const bodyEditorRef = useRef<HTMLDivElement | null>(null);
  const footerEditorRef = useRef<HTMLDivElement | null>(null);
  const savedFooterRangeRef = useRef<Range | null>(null);

  const subjectValueRef = useRef(subject);
  subjectValueRef.current = subject;
  const footerValueRef = useRef(footer);
  footerValueRef.current = footer;
  const bodyValueRef = useRef(body);
  bodyValueRef.current = body;

  const savedSubjectRangeRef = useRef<Range | null>(null);
  const savedBodyRangeRef = useRef<Range | null>(null);
  const lastEmittedSubjectRef = useRef<string | null>(null);
  const lastEmittedBodyRef = useRef<string | null>(null);
  const lastSubjectTemplateIdRef = useRef<string>("");
  const lastBodyTemplateIdRef = useRef<string>("");

  const dirty =
    subject !== initialSubject ||
    body !== initialBody ||
    footer !== initialFooter || imageBusy;

  const guard = useUnsavedChangesGuard(dirty, false, {
    blockSearchChanges: true,
    blockStateChanges: true,
    registerBeforeClose: false,
  });

  const close = () => {
    void guard.discardThen(onClose);
  };

  const accept = () => {
    guard.markSaved();
    onAccept({ subject, body, footer });
    onClose();
  };

  const allowedVariables = useMemo(
    () => new Set<string>(template.variables),
    [template.variables],
  );

  const usedVariables = useMemo(() => {
    const combined = `${subject}\n${body}`;
    const found = new Set<string>();
    for (const variable of template.variables) {
      if (combined.includes(variable)) {
        found.add(variable);
      }
    }
    return found;
  }, [body, subject, template.variables]);

  const preview = useMailTemplatePreview({
    templateKey: template.subjectKey.replace(/^MailTemplate/, '').replace(/Subject$/, ''),
    subject,
    body,
    footer,
    publicBaseUrl,
  });

  const attachSubjectEditor = useCallback(
    (el: HTMLDivElement | null) => {
      const previous = subjectEditorRef.current;
      subjectEditorRef.current = el;
      if (!el || previous === el) return;
      el.innerHTML = templateSubjectToEditorHtml(
        subjectValueRef.current,
        allowedVariables,
      );
      lastEmittedSubjectRef.current = subjectValueRef.current;
      lastSubjectTemplateIdRef.current = template.id;
      savedSubjectRangeRef.current = null;
    },
    [allowedVariables, template.id],
  );

  const attachBodyEditor = useCallback(
    (el: HTMLDivElement | null) => {
      const previous = bodyEditorRef.current;
      bodyEditorRef.current = el;
      if (!el || previous === el) return;
      el.innerHTML = templateHtmlToEditorHtml(
        bodyValueRef.current,
        allowedVariables,
      );
      lastEmittedBodyRef.current = bodyValueRef.current;
      lastBodyTemplateIdRef.current = template.id;
      savedBodyRangeRef.current = null;
    },
    [allowedVariables, template.id],
  );

  const attachFooterEditor = useCallback((el: HTMLDivElement | null) => {
    const previous = footerEditorRef.current;
    footerEditorRef.current = el;
    if (el && previous !== el) el.innerHTML = footerHtmlToEditorHtml(footerValueRef.current);
  }, []);

  useEffect(() => {
    const el = subjectEditorRef.current;
    if (!el) return;
    const templateChanged = lastSubjectTemplateIdRef.current !== template.id;
    if (!templateChanged && lastEmittedSubjectRef.current === subject) {
      return;
    }
    el.innerHTML = templateSubjectToEditorHtml(subject, allowedVariables);
    lastEmittedSubjectRef.current = subject;
    lastSubjectTemplateIdRef.current = template.id;
    savedSubjectRangeRef.current = null;
  }, [allowedVariables, subject, template.id]);

  useEffect(() => {
    const el = bodyEditorRef.current;
    if (!el) return;
    const templateChanged = lastBodyTemplateIdRef.current !== template.id;
    if (!templateChanged && lastEmittedBodyRef.current === body) {
      return;
    }
    el.innerHTML = templateHtmlToEditorHtml(body, allowedVariables);
    lastEmittedBodyRef.current = body;
    lastBodyTemplateIdRef.current = template.id;
    savedBodyRangeRef.current = null;
  }, [allowedVariables, body, template.id]);

  const refreshFormatState = useCallback(() => {
    const selection = document.getSelection();
    const bodyEl = selection && footerEditorRef.current?.contains(selection.anchorNode) ? footerEditorRef.current : bodyEditorRef.current;
    if (
      !bodyEl ||
      !selection ||
      selection.rangeCount === 0 ||
      !bodyEl.contains(selection.anchorNode)
    ) {
      setFormatState(EMPTY_FORMAT_STATE);
      return;
    }
    setTypography(readMailTypography(bodyEl, selection.getRangeAt(0)));
    const anchorEl =
      selection.anchorNode?.nodeType === Node.ELEMENT_NODE
        ? (selection.anchorNode as HTMLElement)
        : selection.anchorNode?.parentElement;

    setFormatState({
      ...readMailInlineFormat(bodyEl, selection.getRangeAt(0)),
      alignLeft: safeQueryCommandState("justifyLeft"),
      alignCenter: safeQueryCommandState("justifyCenter"),
      alignRight: safeQueryCommandState("justifyRight"),
      alignJustify: safeQueryCommandState("justifyFull"),
      unorderedList: safeQueryCommandState("insertUnorderedList"),
      link: Boolean(anchorEl?.closest("a")),
    });
  }, []);

  const captureSelection = useCallback(() => {
    const selection = document.getSelection();
    if (!selection || selection.rangeCount === 0) return;
    const range = selection.getRangeAt(0);
    if (bodyEditorRef.current?.contains(range.commonAncestorContainer)) {
      savedBodyRangeRef.current = range.cloneRange();
      refreshFormatState();
    } else if (footerEditorRef.current?.contains(range.commonAncestorContainer)) {
      savedFooterRangeRef.current = range.cloneRange();
      refreshFormatState();
    } else if (subjectEditorRef.current?.contains(range.commonAncestorContainer)) {
      savedSubjectRangeRef.current = range.cloneRange();
    }
  }, [refreshFormatState]);

  useEffect(() => {
    document.addEventListener("selectionchange", captureSelection);
    return () => {
      document.removeEventListener("selectionchange", captureSelection);
    };
  }, [captureSelection]);

  const emitSubjectFromDom = useCallback(() => {
    const el = subjectEditorRef.current;
    if (!el) return;
    upgradeTypedVariablesInElement(el, allowedVariables);
    const serialized = editorElementToTemplateSubject(el);
    lastEmittedSubjectRef.current = serialized;
    setSubject(serialized);
  }, [allowedVariables]);

  const emitBodyFromDom = useCallback(() => {
    const el = bodyEditorRef.current;
    if (!el) return;
    upgradeTypedVariablesInElement(el, allowedVariables);
    const serialized = editorElementToTemplateHtml(el);
    lastEmittedBodyRef.current = serialized;
    setBody(serialized);
  }, [allowedVariables]);

  const emitFooterFromDom = useCallback(() => {
    if (footerEditorRef.current) {
      const html = editorElementToTemplateHtml(footerEditorRef.current);
      setFooter(html && !html.trimStart().startsWith('<') ? `<div>${html}</div>` : html);
    }
  }, []);
  const emitContentFromDom = useCallback((editor: HTMLDivElement) => {
    if (editor === footerEditorRef.current) emitFooterFromDom(); else emitBodyFromDom();
  }, [emitFooterFromDom, emitBodyFromDom]);

  const restoreRangeIn = (
    container: HTMLElement,
    savedRange: Range | null,
  ): Range => {
    container.focus();
    const selection = document.getSelection();
    let range: Range;
    if (savedRange && container.contains(savedRange.commonAncestorContainer)) {
      range = savedRange.cloneRange();
    } else if (
      selection &&
      selection.rangeCount > 0 &&
      container.contains(selection.getRangeAt(0).commonAncestorContainer)
    ) {
      range = selection.getRangeAt(0);
    } else {
      range = document.createRange();
      range.selectNodeContents(container);
      range.collapse(false);
    }
    if (selection) {
      selection.removeAllRanges();
      selection.addRange(range);
    }
    return range;
  };

  const insertVariable = (variable: string) => {
    if (activeField === "footer") return;
    if (variable === NOTICE_DETAIL_HREF && activeField === "body") { handleOpenLink(); return; }
    const isSubject = activeField === "subject";
    const container = isSubject
      ? subjectEditorRef.current
      : bodyEditorRef.current;
    if (!container) return;

    const savedRange = isSubject
      ? savedSubjectRangeRef.current
      : savedBodyRangeRef.current;
    const range = restoreRangeIn(container, savedRange);

    range.deleteContents();
    const tokenEl = createVariableTokenElement(
      document,
      variable,
      allowedVariables,
    );
    const trailingSpace = document.createTextNode(" ");

    const fragment = document.createDocumentFragment();
    fragment.appendChild(tokenEl);
    fragment.appendChild(trailingSpace);
    range.insertNode(fragment);

    const nextRange = document.createRange();
    nextRange.setStart(trailingSpace, trailingSpace.textContent?.length ?? 1);
    nextRange.collapse(true);
    const selection = document.getSelection();
    if (selection) {
      selection.removeAllRanges();
      selection.addRange(nextRange);
    }

    if (isSubject) {
      savedSubjectRangeRef.current = nextRange.cloneRange();
      emitSubjectFromDom();
    } else {
      savedBodyRangeRef.current = nextRange.cloneRange();
      emitBodyFromDom();
    }
  };

  const execBodyCommand = useCallback(
    (command: string, commandValue?: string) => {
      const bodyEl = activeField === 'footer' ? footerEditorRef.current : bodyEditorRef.current;
      if (!bodyEl || activeField === 'subject') return;
      const range = restoreRangeIn(bodyEl, activeField === 'footer' ? savedFooterRangeRef.current : savedBodyRangeRef.current);
      if (command === 'formatBlock' && (commandValue === 'p' || commandValue === 'h1' || commandValue === 'h2' || commandValue === 'h3')) {
        formatMailBlockType(bodyEl, range, commandValue);
      } else if (command === 'bold' || command === 'italic' || command === 'underline') {
        const on = formatState[command];
        formatMailSelection(bodyEl, range, command === 'bold' ? { fontWeight: on ? 'normal' : 'bold' }
          : command === 'italic' ? { fontStyle: on ? 'normal' : 'italic' } : { textDecoration: on ? 'none' : 'underline' });
      } else if (command === 'removeFormat') {
        formatMailSelection(bodyEl, range, {
          fontWeight: 'normal', fontStyle: 'normal', textDecoration: 'none',
          fontSize: typography.block === 'h1' ? '28px' : typography.block === 'h2' ? '23px' : typography.block === 'h3' ? '15px' : activeField === 'footer' ? '12px' : '14px',
          fontFamily: DEFAULT_MAIL_TYPOGRAPHY.fontFamily
        });
      } else if (typeof document.execCommand === "function") {
        document.execCommand(command, false, commandValue);
      }
      captureSelection();
      emitContentFromDom(bodyEl);
      refreshFormatState();
    },
    [activeField, captureSelection, emitContentFromDom, refreshFormatState, formatState, typography.block],
  );

  const changeTypography = (setting: keyof MailTypography, value: string) => {
    if (activeField === 'subject') return;
    if (setting === 'block') {
      if (['p', 'h1', 'h2', 'h3'].includes(value)) execBodyCommand('formatBlock', value);
      return;
    }
    const editor = activeField === 'footer' ? footerEditorRef.current : bodyEditorRef.current;
    if (!editor) return;
    const property = { fontSize: 'font-size', fontFamily: 'font-family', lineHeight: 'line-height', marginTop: 'margin-top', marginBottom: 'margin-bottom' }[setting];
    const normalized = normalizeMailStyle(property, value);
    if (!normalized) return;
    const range = restoreRangeIn(editor, activeField === 'footer' ? savedFooterRangeRef.current : savedBodyRangeRef.current);
    if (setting === 'fontSize' || setting === 'fontFamily') formatMailSelection(editor, range, { [setting]: normalized });
    else formatMailBlocks(editor, range, setting, normalized);
    captureSelection(); emitContentFromDom(editor); refreshFormatState();
  };

  const handleContentKeyDown = (event: ReactKeyboardEvent<HTMLDivElement>) => {
    if ((event.ctrlKey || event.metaKey) && !event.altKey && ['b', 'i', 'u'].includes(event.key.toLowerCase())) {
      event.preventDefault();
      execBodyCommand(event.key.toLowerCase() === 'b' ? 'bold' : event.key.toLowerCase() === 'i' ? 'italic' : 'underline');
    }
  };

  const handleOpenLink = () => {
    if (activeField === 'subject') return;
    const editor = activeField === 'footer' ? footerEditorRef.current : bodyEditorRef.current;
    if (!editor) return;
    const range = restoreRangeIn(editor, activeField === 'footer' ? savedFooterRangeRef.current : savedBodyRangeRef.current).cloneRange();
    const node = range.startContainer;
    const element = node.nodeType === Node.ELEMENT_NODE ? node as Element : node.parentElement;
    let anchor = element?.closest('a') ?? null;
    if (anchor && !anchor.contains(range.endContainer)) anchor = null;
    if (!anchor && range.startContainer === range.endContainer && range.endOffset - range.startOffset === 1) {
      const child = range.startContainer.childNodes[range.startOffset];
      if (child instanceof HTMLAnchorElement) anchor = child;
    }
    const selectedNode = range.startContainer === range.endContainer && range.endOffset - range.startOffset === 1
      ? range.startContainer.childNodes[range.startOffset] : null;
    const image = anchor?.querySelector('img') ?? (selectedNode instanceof HTMLImageElement ? selectedNode : null);
    linkTargetRef.current = { editor, range, anchor, image };
    const canDetail = activeField === 'body' && allowedVariables.has(NOTICE_DETAIL_HREF);
    setLinkDraft({
      text: image ? image.alt || 'Imagen del mensaje' : anchor?.textContent || range.toString() || (canDetail ? 'Ver detalle en SATAxis' : 'Abrir enlace'),
      href: anchor?.getAttribute('href') || (canDetail ? NOTICE_DETAIL_HREF : '')
    });
  };

  const handleApplyLink = (draft: MailLinkDraft) => {
    const target = linkTargetRef.current;
    if (!target) return;
    const range = restoreRangeIn(target.editor, target.range);
    const anchor = target.anchor && target.editor.contains(target.anchor) ? target.anchor : document.createElement('a');
    anchor.setAttribute('href', draft.href);
    anchor.rel = 'noopener noreferrer';
    if (target.image) {
      target.image.alt = draft.text;
      if (anchor !== target.anchor) { range.deleteContents(); anchor.appendChild(target.image); range.insertNode(anchor); }
    } else {
      if (anchor.textContent !== draft.text) anchor.textContent = draft.text;
      if (anchor !== target.anchor) { range.deleteContents(); range.insertNode(anchor); }
    }
    range.setStartAfter(anchor); range.collapse(true);
    const selection = document.getSelection(); selection?.removeAllRanges(); selection?.addRange(range);
    captureSelection(); emitContentFromDom(target.editor); refreshFormatState(); setLinkDraft(null);
  };

  const handleRemoveLink = () => {
    const target = linkTargetRef.current;
    if (target?.anchor && target.editor.contains(target.anchor)) {
      target.anchor.replaceWith(...Array.from(target.anchor.childNodes));
      emitContentFromDom(target.editor);
    }
    setLinkDraft(null);
  };

  async function insertImage(file: File, field: 'body' | 'footer', saved: Range | null) {
    setImageBusy(true); setImageError('');
    try {
      const image = await readMailImage(file);
      if (!mountedRef.current) return;
      const editor = field === 'footer' ? footerEditorRef.current : bodyEditorRef.current;
      if (!editor) return;
      if (editor.querySelectorAll('img').length >= 4) throw new Error('Se admiten hasta cuatro imágenes por cuerpo o pie.');
      if (editorElementToTemplateHtml(editor).length + image.source.length > MAX_MAIL_CONTENT_LENGTH)
        throw new Error('El cuerpo o pie supera el tamaño máximo permitido.');
      const range = restoreRangeIn(editor, saved);
      const element = document.createElement('img');
      element.src = image.source; element.alt = image.alt; element.width = Math.min(image.width, field === 'footer' ? 320 : 560);
      range.deleteContents(); range.insertNode(element); range.setStartAfter(element); range.collapse(true);
      const selection = document.getSelection(); selection?.removeAllRanges(); selection?.addRange(range);
      captureSelection(); emitContentFromDom(editor);
    } catch (error) { if (mountedRef.current) setImageError(error instanceof Error ? error.message : 'No se pudo insertar la imagen.'); }
    finally { if (mountedRef.current) setImageBusy(false); }
  }

  const openImagePicker = () => {
    if (activeField === 'subject') return;
    imageTargetRef.current = { field: activeField, range: (activeField === 'footer' ? savedFooterRangeRef.current : savedBodyRangeRef.current)?.cloneRange() ?? null };
    imageInputRef.current?.click();
  };

  const handlePlainPaste = (
    event: ClipboardEvent<HTMLDivElement>,
    field: 'subject' | 'body' | 'footer',
  ) => {
    event.preventDefault();
    const isSubject = field === 'subject';
    const file = event.clipboardData.files?.[0];
    if (!isSubject && file) {
      void insertImage(file, field, (field === 'footer' ? savedFooterRangeRef.current : savedBodyRangeRef.current)?.cloneRange() ?? null);
      return;
    }
    const rawText = event.clipboardData.getData("text/plain");
    const sanitizedText = isSubject ? rawText.replace(/[\r\n]+/g, " ") : rawText;
    if (typeof document.execCommand === "function") {
      document.execCommand("insertText", false, sanitizedText);
    } else {
      const selection = document.getSelection();
      if (selection && selection.rangeCount > 0) {
        const range = selection.getRangeAt(0);
        range.deleteContents();
        range.insertNode(document.createTextNode(sanitizedText));
        range.collapse(false);
      }
    }
    if (isSubject) {
      emitSubjectFromDom();
    } else if (field === "footer") {
      emitFooterFromDom();
    } else {
      emitBodyFromDom();
    }
  };

  const handleSubjectKeyDown = (event: ReactKeyboardEvent<HTMLDivElement>) => {
    if (event.key === "Enter") {
      event.preventDefault();
      bodyEditorRef.current?.focus();
    }
  };

  const keepSelection = (event: ReactMouseEvent) => {
    event.preventDefault();
  };

  const subjectIsEmpty = subject.trim().length === 0;
  const bodyIsEmpty = body.trim().length === 0;

  return (
    <ActionModalLayout
      open
      onClose={close}
      title={template.title}
      subtitle={template.description}
      headerActions={(
        <button
          type="button"
          onClick={() => void preview.toggle()}
          disabled={preview.busy}
          className={cn(
            'inline-flex size-6 shrink-0 items-center justify-center rounded-md border-0 bg-transparent p-0 text-secondary-color transition-colors hover:bg-[var(--background-muted)] hover:text-primary-color disabled:cursor-not-allowed disabled:opacity-40',
            preview.visible && 'bg-zinc-100 text-zinc-900',
          )}
          title={preview.visible ? 'Volver al editor' : 'Vista previa'}
          aria-label={preview.visible ? 'Volver al editor' : 'Vista previa'}
          aria-pressed={preview.visible}
        >
          {preview.visible
            ? <EyeOff className="size-3.5" strokeWidth={1.75} />
            : <Eye className="size-3.5" strokeWidth={1.75} />}
        </button>
      )}
      modalWidth="standard"
      modalHeight="auto"
      footer={(
        <>
          <Button type="button" variant="ghost" size="md" onClick={close}>
            Cancelar
          </Button>
          <Button type="button" variant="primary" size="md" disabled={imageBusy} onClick={accept}>
            Aceptar
          </Button>
        </>
      )}
    >
      <div className="relative">
        <MailTemplatePreviewResult
          preview={preview.preview}
          error={preview.error}
          busy={preview.busy}
          visible={preview.visible}
          className="absolute inset-0 z-10"
        />
        <div
          aria-hidden={preview.visible || undefined}
          className={cn(
            'rounded-2xl border border-zinc-200/80 bg-white shadow-[0_1px_2px_rgba(0,0,0,0.03)] overflow-visible',
            preview.visible && 'invisible pointer-events-none select-none',
          )}
        >
          {/* Fila Asunto */}
          <div className="px-5 py-3.5 flex items-center gap-2.5 border-b border-zinc-200/70">
            <span
              onClick={() => subjectEditorRef.current?.focus()}
              className="text-[14px] font-normal text-zinc-400 shrink-0 select-none cursor-text"
            >
              Asunto:
            </span>
            <div className="relative flex-1 min-w-0">
              {subjectIsEmpty && (
                <span
                  aria-hidden="true"
                  className="pointer-events-none select-none absolute inset-0 flex items-center text-[14px] font-normal text-zinc-300"
                >
                  Escribe el asunto del correo...
                </span>
              )}
              <div
                ref={attachSubjectEditor}
                role="textbox"
                aria-label="Asunto del correo"
                aria-multiline="false"
                contentEditable
                suppressContentEditableWarning
                spellCheck={false}
                onFocus={() => setActiveField("subject")}
                onInput={emitSubjectFromDom}
                onKeyDown={handleSubjectKeyDown}
                onPaste={(event) => handlePlainPaste(event, "subject")}
                className="w-full min-h-[24px] text-[14px] leading-6 font-semibold text-zinc-900 outline-none whitespace-nowrap overflow-x-auto [scrollbar-width:none]"
              />
            </div>
          </div>

          {/* Barra WYSIWYG */}
          <div className="px-4 py-2 bg-white border-b border-zinc-200/70 flex items-center flex-wrap gap-1 select-none">
            <MailTemplateTypographyToolbar value={typography} disabled={activeField === 'subject'} captureSelection={captureSelection}
              keepSelection={keepSelection} buttonClassName={TOOLBAR_BTN_CLASS}
              restoreSelection={() => {
                const editor = activeField === 'footer' ? footerEditorRef.current : bodyEditorRef.current;
                if (editor && activeField !== 'subject') restoreRangeIn(editor, activeField === 'footer' ? savedFooterRangeRef.current : savedBodyRangeRef.current);
              }} onChange={changeTypography} />

            <div className="h-4 w-px bg-zinc-200/80 mx-2" />

            <button
              type="button"
              onMouseDown={keepSelection}
              onClick={() => execBodyCommand("bold")}
              className={cn(
                TOOLBAR_BTN_CLASS,
                formatState.bold && "bg-zinc-100 text-zinc-900",
              )}
              title="Negrita"
              aria-label="Negrita"
              aria-pressed={formatState.bold}
            >
              <Bold className="h-4 w-4" strokeWidth={1.85} />
            </button>
            <button
              type="button"
              onMouseDown={keepSelection}
              onClick={() => execBodyCommand("italic")}
              className={cn(
                TOOLBAR_BTN_CLASS,
                formatState.italic && "bg-zinc-100 text-zinc-900",
              )}
              title="Cursiva"
              aria-label="Cursiva"
              aria-pressed={formatState.italic}
            >
              <Italic className="h-4 w-4" strokeWidth={1.85} />
            </button>
            <button
              type="button"
              onMouseDown={keepSelection}
              onClick={() => execBodyCommand("underline")}
              className={cn(
                TOOLBAR_BTN_CLASS,
                formatState.underline && "bg-zinc-100 text-zinc-900",
              )}
              title="Subrayado"
              aria-label="Subrayado"
              aria-pressed={formatState.underline}
            >
              <Underline className="h-4 w-4" strokeWidth={1.85} />
            </button>

            <div className="h-4 w-px bg-zinc-200/80 mx-2" />

            <button
              type="button"
              onMouseDown={keepSelection}
              onClick={() => execBodyCommand("justifyLeft")}
              className={cn(
                TOOLBAR_BTN_CLASS,
                formatState.alignLeft && "bg-zinc-100 text-zinc-900",
              )}
              title="Alinear a la izquierda"
              aria-label="Alinear a la izquierda"
              aria-pressed={formatState.alignLeft}
            >
              <AlignLeft className="h-4 w-4" strokeWidth={1.75} />
            </button>
            <button
              type="button"
              onMouseDown={keepSelection}
              onClick={() => execBodyCommand("justifyCenter")}
              className={cn(
                TOOLBAR_BTN_CLASS,
                formatState.alignCenter && "bg-zinc-100 text-zinc-900",
              )}
              title="Centrar"
              aria-label="Centrar"
              aria-pressed={formatState.alignCenter}
            >
              <AlignCenter className="h-4 w-4" strokeWidth={1.75} />
            </button>
            <button
              type="button"
              onMouseDown={keepSelection}
              onClick={() => execBodyCommand("justifyRight")}
              className={cn(
                TOOLBAR_BTN_CLASS,
                formatState.alignRight && "bg-zinc-100 text-zinc-900",
              )}
              title="Alinear a la derecha"
              aria-label="Alinear a la derecha"
              aria-pressed={formatState.alignRight}
            >
              <AlignRight className="h-4 w-4" strokeWidth={1.75} />
            </button>
            <button
              type="button"
              onMouseDown={keepSelection}
              onClick={() => execBodyCommand("justifyFull")}
              className={cn(
                TOOLBAR_BTN_CLASS,
                formatState.alignJustify && "bg-zinc-100 text-zinc-900",
              )}
              title="Justificar"
              aria-label="Justificar"
              aria-pressed={formatState.alignJustify}
            >
              <AlignJustify className="h-4 w-4" strokeWidth={1.75} />
            </button>

            <div className="h-4 w-px bg-zinc-200/80 mx-2" />

            <button type="button" onMouseDown={keepSelection} onClick={handleOpenLink} disabled={activeField === 'subject'}
              className={cn(TOOLBAR_BTN_CLASS, formatState.link && 'text-primary-color')} title="Insertar enlace" aria-label="Insertar enlace">
              <Link className="h-4 w-4" strokeWidth={1.75} />
            </button>
            <button type="button" onMouseDown={keepSelection} onClick={openImagePicker} disabled={activeField === 'subject' || imageBusy}
              className={TOOLBAR_BTN_CLASS} title="Insertar imagen PNG o JPG, hasta 1 MB" aria-label="Insertar imagen">
              <ImagePlus className="h-4 w-4" strokeWidth={1.75} />
            </button>
            <input ref={imageInputRef} type="file" accept="image/png,image/jpeg" aria-label="Archivo de imagen" className="hidden"
              onChange={event => {
                const file = event.target.files?.[0]; const target = imageTargetRef.current; event.target.value = '';
                if (file && target) void insertImage(file, target.field, target.range);
              }} />
            <div className="h-4 w-px bg-zinc-200/80 mx-2" />

            <button
              type="button"
              onMouseDown={keepSelection}
              onClick={() => execBodyCommand("insertUnorderedList")}
              className={cn(
                TOOLBAR_BTN_CLASS,
                formatState.unorderedList && "bg-zinc-100 text-zinc-900",
              )}
              title="Lista con viñetas"
              aria-label="Lista con viñetas"
              aria-pressed={formatState.unorderedList}
            >
              <List className="h-4 w-4" strokeWidth={1.75} />
            </button>

            <div className="h-4 w-px bg-zinc-200/80 mx-2" />

            {([
              ['insertOrderedList', 'Lista numerada', ListOrdered],
              ['insertHorizontalRule', 'Insertar separador', Minus],
              ['removeFormat', 'Quitar formato de texto', RemoveFormatting],
            ] as const).map(([command, label, Icon]) => <button key={command} type="button" onMouseDown={keepSelection}
              onClick={() => execBodyCommand(command)} disabled={activeField === 'subject'} className={TOOLBAR_BTN_CLASS} title={label} aria-label={label}>
              <Icon className="h-4 w-4" strokeWidth={1.75} />
            </button>)}
            <MailTemplateVariablePicker
              variables={template.variables}
              usedVariables={usedVariables}
              onInsert={insertVariable}
              onOpen={() => { }}
              disabled={activeField === "footer"}
              keepSelection={keepSelection}
              buttonClassName={TOOLBAR_BTN_CLASS}
            />
          </div>

          {imageError && <p role="alert" className="px-5 py-2 text-sm text-danger-color">{imageError}</p>}
          {/* Cuerpo WYSIWYG */}
          <div className="relative min-h-[220px] bg-white">
            {bodyIsEmpty && (
              <div
                aria-hidden="true"
                className="pointer-events-none select-none absolute inset-x-0 top-0 px-5 py-4 text-[14px] leading-[1.7] text-zinc-300"
              >
                Escribe el contenido del correo...
              </div>
            )}
            <div
              ref={attachBodyEditor}
              role="textbox"
              aria-label="Contenido del correo"
              aria-multiline="true"
              contentEditable
              suppressContentEditableWarning
              spellCheck={false}
              onFocus={() => {
                setActiveField("body");
                refreshFormatState();
              }}
              onInput={emitBodyFromDom}
              onKeyDown={handleContentKeyDown}
              onKeyUp={captureSelection}
              onMouseUp={captureSelection}
              onPaste={(event) => handlePlainPaste(event, "body")}
              className="mail-template-content w-full min-h-[220px] max-h-[min(360px,45vh)] overflow-y-auto sataxis-custom-scrollbar px-5 py-4 text-zinc-700 outline-none break-words [&_img]:max-w-full [&_img]:h-auto [&_em]:italic [&_i]:italic [&_u]:underline [&_ul]:list-disc [&_ul]:pl-5 [&_ol]:list-decimal [&_ol]:pl-5 [&_a]:text-info [&_a]:underline"
            />
          </div>

          {/* Pie institucional */}
          <div className="px-5 py-3 bg-white border-t border-zinc-200/70 rounded-b-2xl">
            <div className="flex items-center justify-between gap-2 mb-1">
              <label
                htmlFor="mail-template-footer"
                className="text-xs font-normal text-zinc-400 select-none"
              >
                Pie institucional
              </label>
            </div>
            <div ref={attachFooterEditor} id="mail-template-footer" role="textbox" aria-label="Pie institucional" aria-multiline="true"
              contentEditable suppressContentEditableWarning spellCheck={false}
              onFocus={() => { setActiveField('footer'); refreshFormatState(); }} onInput={emitFooterFromDom} onKeyDown={handleContentKeyDown}
              onKeyUp={captureSelection} onMouseUp={captureSelection} onPaste={event => handlePlainPaste(event, 'footer')}
              className="mail-template-content mail-template-content--footer min-h-10 max-h-40 overflow-y-auto sataxis-custom-scrollbar outline-none text-secondary-color [&_img]:max-w-full [&_img]:h-auto [&_a]:underline" />
          </div>
        </div>
      </div>
      {linkDraft && <MailTemplateLinkDialog initial={linkDraft}
        imageLink={Boolean(linkTargetRef.current?.image)}
        allowNoticeDetail={linkTargetRef.current?.editor === bodyEditorRef.current && allowedVariables.has(NOTICE_DETAIL_HREF)}
        existing={Boolean(linkTargetRef.current?.anchor)} onApply={handleApplyLink} onRemove={handleRemoveLink} onClose={() => setLinkDraft(null)} />}
    </ActionModalLayout>
  );
}
