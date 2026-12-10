import { normalizeMailTemplateHref } from './mailTemplateLinks';
import { mailInlineHtml, mailStyleAttribute } from './mailTemplateStyles';

export interface TemplateVariableMeta {
  token: string;
  label: string;
  description: string;
}

export const TEMPLATE_VARIABLES: Record<string, TemplateVariableMeta> = {
  "{message}": {
    token: "{message}",
    label: "Mensaje",
    description: "Mensaje descriptivo del aviso",
  },
  "{jobType}": {
    token: "{jobType}",
    label: "Tipo de Proceso",
    description: "Tipo de trabajo o proceso del Worker",
  },
  "{queueName}": {
    token: "{queueName}",
    label: "Nombre de Cola",
    description: "Nombre de la cola de procesamiento",
  },
  "{correlationId}": {
    token: "{correlationId}",
    label: "ID de Correlación",
    description: "Identificador de correlación técnica",
  },
  "{reportCode}": {
    token: "{reportCode}",
    label: "Código de Reporte",
    description: "Código del reporte generado",
  },
  "{campaignName}": {
    token: "{campaignName}",
    label: "Nombre de Campaña",
    description: "Nombre de la campaña de certificación",
  },
  "{result}": {
    token: "{result}",
    label: "Resultado",
    description: "Resultado de la ejecución",
  },
  "{now}": {
    token: "{now}",
    label: "Fecha y Hora",
    description: "Fecha y hora del evento",
  },
};

const businessCommonVariables = ["{message}", "{subject}", "{reference}", "{operation}", "{resource}", "{requester}", "{recipientName}", "{occurredAt}", "{now}", "{result}", "{detailUrl}", "{receiptReason}", "{operationReason}"];
const additionalVariables: [string, string, string][] = [
  ["subject", "Asunto", "Título del hecho"], ["reference", "Referencia", "Número de solicitud o ejecución"],
  ["operation", "Operación", "Operación solicitada"], ["resource", "Recurso", "Recurso afectado"],
  ["requester", "Solicitante", "Usuario y Persona solicitante"], ["recipientName", "Destinatario", "Nombre del destinatario"],
  ["occurredAt", "Fecha del hecho", "Fecha, hora y zona del hecho"], ["detailUrl", "Enlace a SATAxis", "Destino del aviso; en el cuerpo permite elegir el texto del enlace"],
  ["receiptReason", "Motivo de recepción", "Responsabilidad que origina el aviso"], ["operationReason", "Motivo de la solicitud", "Justificación de negocio"],
  ["level", "Nivel del aviso", "Nivel al que corresponde este pedido o cierre; conserva su número original"], ["decisionMode", "Modo de decisión", "Uno o Todos"],
  ["currentLevel", "Nivel actual", "Nivel habilitado al ocurrir el aviso; indica si el flujo ya terminó"],
  ["approvedBy", "Aprobadores del nivel", "Usuarios y Personas con decisiones válidas al cerrar el nivel"],
  ["changes", "Cambios", "Campos y valores de la solicitud, congelados al ocurrir el aviso"],
  ["evaluatedCount", "Ítems evaluados", "Cantidad evaluada en la ejecución"],
  ["compliantCount", "Ítems conformes", "Cantidad de ítems conformes de la evaluación"],
  ["notEvaluableCount", "Ítems no evaluables", "Cantidad que no pudo evaluarse"],
  ["fileAvailability", "Disponibilidad del archivo", "Indica si existe un archivo completado para consultar o descargar"],
  ["decisionReason", "Motivo de decisión", "Motivo del rechazo o la cancelación"],
  ["personName", "Identidad", "Persona afectada"], ["applicationName", "Aplicación", "Aplicación de destino"],
  ["connectorName", "Conector", "Conector de destino"], ["requirementReason", "Requisito de Cuenta", "Cuenta faltante, ambigua o vinculación pendiente"],
  ["runNumber", "Número de ejecución", "Referencia de la ejecución"], ["evaluationSummary", "Resumen de evaluación", "Cantidades y resultados de la evaluación"],
  ["reportName", "Reporte", "Nombre del Reporte"], ["format", "Formato", "Formato del archivo"], ["exportPurpose", "Finalidad de exportación", "Reporte, programación o PDF de Certificación"],
];
for (const [key, label, description] of additionalVariables) {
  TEMPLATE_VARIABLES[`{${key}}`] = { token: `{${key}}`, label, description };
}

export const templateDefinitions = [
  {
    id: "default",
    label: "General",
    title: "Plantilla general",
    description: "Se utiliza cuando no existe una plantilla específica.",
    subjectKey: "MailTemplateDefaultSubject",
    bodyKey: "MailTemplateDefaultBody",
    variables: ["{message}"],
  },
  {
    id: "notification",
    label: "Operaciones",
    title: "Avisos de operaciones",
    description: "Notificaciones sobre trabajos procesados por el Worker.",
    subjectKey: "MailTemplateNotificationSubject",
    bodyKey: "MailTemplateNotificationBody",
    variables: ["{message}", "{jobType}", "{queueName}", "{correlationId}"],
  },
  {
    id: "report",
    label: "Reportes",
    title: "Finalización de exportación de Reportes",
    description: "Reportes manuales, programados y PDF de ficha de Certificación. Excluye listados.",
    subjectKey: "MailTemplateReportSubject",
    bodyKey: "MailTemplateReportBody",
    variables: [...businessCommonVariables, "{reportCode}", "{reportName}", "{runNumber}", "{format}", "{exportPurpose}", "{fileAvailability}"],
  },
  {
    id: "campaign",
    label: "Certificaciones",
    title: "Campañas de certificación",
    description: "Resultado de cada evaluación; no incluye remediación ni verificación humana.",
    subjectKey: "MailTemplateCampaignSubject",
    bodyKey: "MailTemplateCampaignBody",
    variables: [...businessCommonVariables, "{campaignName}", "{runNumber}", "{evaluationSummary}", "{evaluatedCount}", "{compliantCount}", "{notEvaluableCount}"],
  },
  {
    id: "error",
    label: "Alertas",
    title: "Alertas operativas",
    description: "Eventos operativos que requieren atención.",
    subjectKey: "MailTemplateErrorSubject",
    bodyKey: "MailTemplateErrorBody",
    variables: ["{message}", "{jobType}", "{queueName}", "{correlationId}"],
  },
  { id: "ApprovalRequested", label: "Pedido de aprobación", title: "Pedido de aprobación", description: "Asunto y contenido del aviso de pedido de aprobación.", subjectKey: "MailTemplateApprovalRequestedSubject", bodyKey: "MailTemplateApprovalRequestedBody", variables: [...businessCommonVariables, "{level}", "{currentLevel}", "{decisionMode}", "{changes}"] },
  { id: "ApprovalLevelCompleted", label: "Nivel de aprobación completado", title: "Nivel de aprobación completado", description: "Asunto y contenido del aviso de nivel de aprobación completado.", subjectKey: "MailTemplateApprovalLevelCompletedSubject", bodyKey: "MailTemplateApprovalLevelCompletedBody", variables: [...businessCommonVariables, "{level}", "{currentLevel}", "{decisionMode}", "{approvedBy}", "{changes}"] },
  { id: "RequestApproved", label: "Solicitud aprobada", title: "Solicitud aprobada", description: "Asunto y contenido del aviso de solicitud aprobada.", subjectKey: "MailTemplateRequestApprovedSubject", bodyKey: "MailTemplateRequestApprovedBody", variables: [...businessCommonVariables, "{changes}"] },
  { id: "RequestRejected", label: "Solicitud rechazada", title: "Solicitud rechazada", description: "Asunto y contenido del aviso de solicitud rechazada.", subjectKey: "MailTemplateRequestRejectedSubject", bodyKey: "MailTemplateRequestRejectedBody", variables: [...businessCommonVariables, "{decisionReason}", "{changes}"] },
  { id: "RequestCancelled", label: "Solicitud cancelada", title: "Solicitud cancelada", description: "Asunto y contenido del aviso de solicitud cancelada.", subjectKey: "MailTemplateRequestCancelledSubject", bodyKey: "MailTemplateRequestCancelledBody", variables: [...businessCommonVariables, "{decisionReason}", "{changes}"] },
  { id: "OperationReasonRequested", label: "Motivo pendiente", title: "Motivo pendiente", description: "Asunto y contenido del aviso de motivo pendiente.", subjectKey: "MailTemplateOperationReasonRequestedSubject", bodyKey: "MailTemplateOperationReasonRequestedBody", variables: [...businessCommonVariables, "{changes}"] },
  { id: "LogicalAccountResolutionRequested", label: "Resolución de Cuenta receptora", title: "Resolución de Cuenta receptora", description: "Asunto y contenido del aviso de resolución de cuenta receptora.", subjectKey: "MailTemplateLogicalAccountResolutionRequestedSubject", bodyKey: "MailTemplateLogicalAccountResolutionRequestedBody", variables: [...businessCommonVariables, "{personName}", "{applicationName}", "{connectorName}", "{requirementReason}"] },
] as const;

export const VARIABLE_TOKEN_ATTR = "data-template-var";
function canonicalVariableToken(token: string): string {
  return Object.keys(TEMPLATE_VARIABLES).find(key => key.toLowerCase() === token.toLowerCase()) ?? token;
}
function normalizeLegacyTokens(raw: string): string {
  return raw.replace(/\{\{([a-zA-Z][a-zA-Z0-9]*)\}\}|\{([a-zA-Z][a-zA-Z0-9]*)\}/g,
    (_match, doubleKey: string | undefined, singleKey: string | undefined) => canonicalVariableToken(`{${doubleKey ?? singleKey}}`));
}
const VARIABLE_PATTERN = /(\{[a-zA-Z0-9_-]+\})/g;
const SINGLE_VARIABLE_PATTERN = /^\{[a-zA-Z0-9_-]+\}$/;
const STRIPPED_TAGS = new Set(["SCRIPT", "STYLE", "IFRAME", "OBJECT", "EMBED", "NOSCRIPT"]);

export function getVariableLabel(token: string): string {
  const known = TEMPLATE_VARIABLES[token];
  if (known) return known.label;
  const inner = token.replace(/^\{|\}$/g, "");
  return inner
    .replace(/([a-z0-9])([A-Z])/g, "$1 $2")
    .replace(/[_-]+/g, " ")
    .replace(/\b\w/g, (ch) => ch.toUpperCase());
}

export function getVariableDescription(token: string): string {
  return TEMPLATE_VARIABLES[token]?.description ?? "Variable dinámica";
}

function escapeHtml(text: string): string {
  return text
    .replace(/&/g, "&amp;")
    .replace(/</g, "&lt;")
    .replace(/>/g, "&gt;");
}

function escapeAttr(text: string): string {
  return escapeHtml(text).replace(/"/g, "&quot;");
}

function sanitizeHref(raw: string | null): string | null {
  return raw ? normalizeMailTemplateHref(raw) : null;
}

function imageHtml(element: HTMLElement): string {
  const source = element.getAttribute('src') ?? '';
  if (!/^data:image\/(png|jpeg);base64,[a-zA-Z0-9+/]+=*$/.test(source) || source.length > 1_398_150) return '';
  const requested = Number(element.getAttribute('width'));
  const width = Number.isInteger(requested) && requested > 0 && requested <= 560 ? requested : 320;
  return `<img src="${source}" alt="${escapeAttr(element.getAttribute('alt') ?? 'Imagen del mensaje')}" width="${width}" />`;
}

export function footerHtmlToEditorHtml(raw: string): string {
  return templateHtmlToEditorHtml(/^\s*<(p|div|span|img|strong|b|em|i|u|a|br|h[1-3]|ul|ol|li|hr|blockquote)\b/i.test(raw)
    ? raw : `<p>${escapeHtml(raw).replace(/\r?\n/g, '<br />')}</p>`, new Set());
}

export function createVariableTokenHtml(
  token: string,
  allowedVariables?: ReadonlySet<string>,
): string {
  token = canonicalVariableToken(token);
  const label = getVariableLabel(token);
  const isKnown = !allowedVariables || allowedVariables.has(token);
  const colorClass = isKnown ? "text-blue-600" : "text-amber-600";
  return `<span contenteditable="false" ${VARIABLE_TOKEN_ATTR}="${escapeAttr(token)}" class="inline font-medium ${colorClass} select-none cursor-default">${escapeHtml(label)}</span>`;
}

export function createVariableTokenElement(
  doc: Document,
  token: string,
  allowedVariables?: ReadonlySet<string>,
): HTMLSpanElement {
  token = canonicalVariableToken(token);
  const span = doc.createElement("span");
  const isKnown = !allowedVariables || allowedVariables.has(token);
  span.setAttribute("contenteditable", "false");
  span.setAttribute(VARIABLE_TOKEN_ATTR, token);
  span.className = `inline font-medium ${isKnown ? "text-blue-600" : "text-amber-600"} select-none cursor-default`;
  span.textContent = getVariableLabel(token);
  return span;
}

function renderTextWithVariableTokens(
  text: string,
  allowedVariables?: ReadonlySet<string>,
): string {
  const parts = text.split(VARIABLE_PATTERN);
  return parts
    .map((part) => {
      if (SINGLE_VARIABLE_PATTERN.test(part)) {
        return createVariableTokenHtml(part, allowedVariables);
      }
      return escapeHtml(part);
    })
    .join("");
}

function sanitizeNodeForEditor(
  node: Node,
  allowedVariables: ReadonlySet<string>,
): string {
  if (node.nodeType === Node.TEXT_NODE) {
    return renderTextWithVariableTokens(node.textContent ?? "", allowedVariables);
  }
  if (node.nodeType !== Node.ELEMENT_NODE) {
    return "";
  }

  const el = node as HTMLElement;
  const tag = el.tagName.toUpperCase();

  if (STRIPPED_TAGS.has(tag)) {
    return "";
  }

  const existingToken = el.getAttribute(VARIABLE_TOKEN_ATTR);
  if (existingToken) {
    return createVariableTokenHtml(existingToken, allowedVariables);
  }

  if (tag === "BR") {
    return "<br>";
  }
  if (tag === "HR") return "<hr />";
  if (tag === "IMG") return imageHtml(el);

  const childrenHtml = Array.from(el.childNodes)
    .map((child) => sanitizeNodeForEditor(child, allowedVariables))
    .join("");

  if (tag === "P" || tag === "DIV" || tag === "H1" || tag === "H2" || tag === "H3") {
    const alignAttr = mailStyleAttribute(el);
    const block = tag === "DIV" ? "p" : tag.toLowerCase();
    return `<${block}${alignAttr}>${childrenHtml || "<br>"}</${block}>`;
  }

  if (tag === "STRONG" || tag === "B") {
    return `<strong${mailStyleAttribute(el)}>${childrenHtml}</strong>`;
  }

  if (tag === "EM" || tag === "I") {
    return `<em${mailStyleAttribute(el)}>${childrenHtml}</em>`;
  }

  if (tag === "U") {
    return `<u${mailStyleAttribute(el)}>${childrenHtml}</u>`;
  }

  if (tag === "UL") {
    return `<ul${mailStyleAttribute(el)}>${childrenHtml}</ul>`;
  }

  if (tag === "OL") {
    return `<ol${mailStyleAttribute(el)}>${childrenHtml}</ol>`;
  }

  if (tag === "LI") {
    return `<li${mailStyleAttribute(el)}>${childrenHtml}</li>`;
  }

  if (tag === "A") {
    const href = sanitizeHref(el.getAttribute("href"));
    if (!href) return childrenHtml;
    return `<a${mailStyleAttribute(el)} href="${escapeAttr(href)}" rel="noopener noreferrer">${childrenHtml}</a>`;
  }

  if (tag === "SPAN") {
    return mailInlineHtml(el, childrenHtml);
  }

  return childrenHtml;
}

export function templateHtmlToEditorHtml(
  raw: string,
  allowedVariables: ReadonlySet<string>,
): string {
  raw = normalizeLegacyTokens(raw);
  if (!raw || !raw.trim()) return "";
  const hasHtmlTags = /<[a-z][\s\S]*>/i.test(raw);
  const source = hasHtmlTags
    ? raw
    : raw
      .split(/\r?\n/)
      .map((line) => `<p>${escapeHtml(line)}</p>`)
      .join("");

  const parser = new DOMParser();
  const doc = parser.parseFromString(source, "text/html");
  return Array.from(doc.body.childNodes)
    .map((child) => sanitizeNodeForEditor(child, allowedVariables))
    .join("");
}

export function templateSubjectToEditorHtml(
  raw: string,
  allowedVariables: ReadonlySet<string>,
): string {
  raw = normalizeLegacyTokens(raw);
  if (!raw) return "";
  return renderTextWithVariableTokens(raw.replace(/[\r\n]+/g, " "), allowedVariables);
}

function serializeEditorNodeToHtml(node: Node): string {
  if (node.nodeType === Node.TEXT_NODE) {
    const cleaned = (node.textContent ?? "")
      .replace(/\u200B/g, "")
      .replace(/\u00A0/g, " ");
    return escapeHtml(cleaned);
  }
  if (node.nodeType !== Node.ELEMENT_NODE) {
    return "";
  }

  const el = node as HTMLElement;
  const tag = el.tagName.toUpperCase();

  if (STRIPPED_TAGS.has(tag)) {
    return "";
  }

  const token = el.getAttribute(VARIABLE_TOKEN_ATTR);
  if (token) {
    return token;
  }

  if (tag === "BR") {
    return "<br/>";
  }
  if (tag === "HR") return "<hr />";
  if (tag === "IMG") return imageHtml(el);

  let inner = Array.from(el.childNodes)
    .map((child) => serializeEditorNodeToHtml(child))
    .join("");

  if (tag === "P" || tag === "DIV" || tag === "H1" || tag === "H2" || tag === "H3") {
    // Strip trailing synthetic <br/> that browsers insert at end of non-empty blocks
    const withoutSyntheticBr = inner.replace(/(<br\/>)+$/, "");
    const content = withoutSyntheticBr.length > 0 ? withoutSyntheticBr : inner;
    if (!content) return "";
    const alignAttr = mailStyleAttribute(el);
    const block = tag === "DIV" ? "p" : tag.toLowerCase();
    return `<${block}${alignAttr}>${content}</${block}>`;
  }

  if (tag === "STRONG" || tag === "B") {
    return inner ? `<strong${mailStyleAttribute(el)}>${inner}</strong>` : "";
  }

  if (tag === "EM" || tag === "I") {
    return inner ? `<em${mailStyleAttribute(el)}>${inner}</em>` : "";
  }

  if (tag === "U") {
    return inner ? `<u${mailStyleAttribute(el)}>${inner}</u>` : "";
  }

  if (tag === "UL") {
    return inner ? `<ul${mailStyleAttribute(el)}>${inner}</ul>` : "";
  }

  if (tag === "OL") {
    return inner ? `<ol${mailStyleAttribute(el)}>${inner}</ol>` : "";
  }

  if (tag === "LI") {
    const cleanedLi = inner.replace(/(<br\/>)+$/, "");
    return `<li${mailStyleAttribute(el)}>${cleanedLi}</li>`;
  }

  if (tag === "A") {
    const href = sanitizeHref(el.getAttribute("href"));
    if (!href) return inner;
    return inner ? `<a${mailStyleAttribute(el)} href="${escapeAttr(href)}">${inner}</a>` : "";
  }

  if (tag === "SPAN") {
    if (!inner) return "";
    return mailInlineHtml(el, inner);
  }

  return inner;
}

export function editorElementToTemplateHtml(root: HTMLElement): string {
  const html = Array.from(root.childNodes)
    .map((child) => serializeEditorNodeToHtml(child))
    .join("");
  if (html === "<br/>" || html === "<p><br/></p>") {
    return "";
  }
  return html;
}

function serializeEditorNodeToSubject(node: Node): string {
  if (node.nodeType === Node.TEXT_NODE) {
    return (node.textContent ?? "")
      .replace(/\u200B/g, "")
      .replace(/\u00A0/g, " ")
      .replace(/[\r\n]+/g, " ");
  }
  if (node.nodeType !== Node.ELEMENT_NODE) {
    return "";
  }
  const el = node as HTMLElement;
  const token = el.getAttribute(VARIABLE_TOKEN_ATTR);
  if (token) return token;
  if (el.tagName.toUpperCase() === "BR") return "";
  return Array.from(el.childNodes)
    .map((child) => serializeEditorNodeToSubject(child))
    .join("");
}

export function editorElementToTemplateSubject(root: HTMLElement): string {
  return Array.from(root.childNodes)
    .map((child) => serializeEditorNodeToSubject(child))
    .join("");
}

/**
 * Detecta variables escritas manualmente con llaves (p. ej. {jobType}) en el texto
 * y las reemplaza en sitio por tokens atómicos traducidos en español Title Case.
 */
export function upgradeTypedVariablesInElement(
  root: HTMLElement,
  allowedVariables: ReadonlySet<string>,
): boolean {
  const doc = root.ownerDocument;
  const walker = doc.createTreeWalker(root, NodeFilter.SHOW_TEXT);
  const targets: Text[] = [];

  let current = walker.nextNode();
  while (current) {
    const parent = current.parentElement;
    if (
      parent &&
      !parent.closest(`[${VARIABLE_TOKEN_ATTR}]`) &&
      current.textContent &&
      /\{[a-zA-Z0-9_-]+\}/.test(current.textContent)
    ) {
      targets.push(current as Text);
    }
    current = walker.nextNode();
  }

  if (targets.length === 0) return false;

  const selection = doc.getSelection();
  let lastInsertedAnchor: Node | null = null;

  for (const textNode of targets) {
    const text = textNode.textContent ?? "";
    const parts = text.split(VARIABLE_PATTERN);
    const fragment = doc.createDocumentFragment();
    for (const part of parts) {
      if (!part) continue;
      if (SINGLE_VARIABLE_PATTERN.test(part)) {
        const tokenEl = createVariableTokenElement(doc, part, allowedVariables);
        fragment.appendChild(tokenEl);
        const spacer = doc.createTextNode("\u200B");
        fragment.appendChild(spacer);
        lastInsertedAnchor = spacer;
      } else {
        fragment.appendChild(doc.createTextNode(part));
      }
    }
    textNode.parentNode?.replaceChild(fragment, textNode);
  }

  if (lastInsertedAnchor && selection) {
    const range = doc.createRange();
    range.setStart(lastInsertedAnchor, lastInsertedAnchor.textContent?.length ?? 0);
    range.collapse(true);
    selection.removeAllRanges();
    selection.addRange(range);
  }

  return true;
}
