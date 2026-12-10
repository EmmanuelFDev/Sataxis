import type { EntityId } from '@/shared/entityId';
import { trackQueryCancellation } from './queryCancellation';
import { modelSubmissionKey, ModelSubmissionRecovered, type ModelSubmissionReceipt } from './modelSubmission';

type RuntimeConfig = {
  apiBaseUrl?: string;
  apiUseBrowserHost?: boolean;
  apiScheme?: string;
  apiPort?: number;
  appBasePath?: string;
  version?: string;
  uiVersion?: string;
  buildId?: string;
  channel?: 'development' | 'qa' | 'release';
  qaSequence?: number | null;
  rcTag?: string | null;
  environment?: string;
};

export const AUTH_TOKEN_STORAGE_KEY = 'sataxis_token';
const BUILD_TIME_API_BASE_URL = import.meta.env.VITE_API_BASE_URL ?? '';
const DEFAULT_SAME_ORIGIN_API_BASE = '/SATAxisApi';
let runtimeConfigPromise: Promise<RuntimeConfig> | null = null;
let resolvedApiBaseUrl: string | null = null;

function normalizeBaseUrl(value?: string) {
  const clean = (value ?? '').trim();
  if (!clean) return '';
  return clean.endsWith('/') ? clean.slice(0, -1) : clean;
}

function resolveApiBaseUrl(configured?: string, useBrowserHost = false, scheme = 'http', port?: number) {
  if (useBrowserHost && Number.isInteger(port) && Number(port) >= 1 && Number(port) <= 65535) {
    const browserUrl = new URL(window.location.href);
    browserUrl.protocol = `${scheme.replace(/:$/, '')}:`;
    browserUrl.port = String(port);
    browserUrl.pathname = '/';
    browserUrl.search = '';
    browserUrl.hash = '';
    return normalizeBaseUrl(browserUrl.origin);
  }

  const normalized = normalizeBaseUrl(configured);
  if (!normalized) return DEFAULT_SAME_ORIGIN_API_BASE;

  // Una URL relativa siempre sigue el host, IP, DNS y protocolo con los que
  // el usuario abrió SATAxis. Es el modo recomendado para IIS.
  if (normalized.startsWith('/')) return normalized;

  try {
    const url = new URL(normalized, window.location.origin);
    const configuredHost = url.hostname.toLowerCase();
    const browserHost = window.location.hostname.toLowerCase();
    const configuredIsLoopback = configuredHost === 'localhost' || configuredHost === '127.0.0.1' || configuredHost === '::1';
    const browserIsRemote = browserHost !== 'localhost' && browserHost !== '127.0.0.1' && browserHost !== '::1';

    // Evita el defecto clásico: un frontend abierto por IP intentando llamar
    // al localhost del equipo cliente. Conserva únicamente la ruta de la API.
    if (configuredIsLoopback && browserIsRemote) {
      return normalizeBaseUrl(url.pathname) || DEFAULT_SAME_ORIGIN_API_BASE;
    }

    return normalizeBaseUrl(url.toString());
  } catch {
    return DEFAULT_SAME_ORIGIN_API_BASE;
  }
}

function getRuntimeConfigUrl() {
  if (import.meta.env.DEV) {
    return new URL('/sataxis-runtime-config.json', window.location.origin).toString();
  }
  const baseUri = document.querySelector('base')?.href || document.baseURI || window.location.href;
  return new URL('sataxis-runtime-config.json', baseUri).toString();
}

async function loadRuntimeConfig(): Promise<RuntimeConfig> {
  if (!runtimeConfigPromise) {
    runtimeConfigPromise = fetch(getRuntimeConfigUrl(), { cache: 'no-store' })
      .then(async response => response.ok ? (await response.json()) as RuntimeConfig : {})
      .catch(() => ({}));
  }
  return runtimeConfigPromise;
}

export async function getProductVersion(): Promise<string | null> {
  const config = await loadRuntimeConfig();
  if (config.channel !== undefined && !parseProductBuild(config)) return null;
  const value = config.version;
  return typeof value === 'string' && /^\d+\.\d+\.\d+$/.test(value) ? value : null;
}

export type ProductBuildInfo =
  | { buildId: string; channel: 'development' | 'release' }
  | { buildId: string; channel: 'qa'; qaSequence: number; rcTag?: string };

function parseProductBuild(config: RuntimeConfig): ProductBuildInfo | null {
  const { buildId, channel, qaSequence, rcTag, version } = config;
  if (typeof buildId !== 'string' || !/^[a-f0-9]{32}$/.test(buildId)) return null;
  if (channel === 'qa') {
    if (typeof qaSequence !== 'number' || !Number.isInteger(qaSequence) || qaSequence < 1 || qaSequence > 2147483647) return null;
    if (rcTag != null) {
      if (typeof version !== 'string' || !/^\d+\.\d+\.\d+$/.test(version) || rcTag !== `v${version}-rc.${qaSequence}`) return null;
      return { buildId, channel, qaSequence, rcTag };
    }
    return { buildId, channel, qaSequence };
  }
  return channel === 'development' || channel === 'release' ? { buildId, channel } : null;
}

export async function getProductBuildInfo(): Promise<ProductBuildInfo | null> {
  return parseProductBuild(await loadRuntimeConfig());
}

export async function getProductVersionDetails() {
  const config = await loadRuntimeConfig();
  const webVersion = typeof config.uiVersion === 'string' && /^\d+\.\d+\.\d+\.\d+$/.test(config.uiVersion)
    ? config.uiVersion : null;
  const sourceCandidate = config.channel === 'release' && typeof config.version === 'string'
    && /^\d+\.\d+\.\d+$/.test(config.version) && typeof config.rcTag === 'string'
    && config.rcTag.startsWith(`v${config.version}-rc.`) && /^v\d+\.\d+\.\d+-rc\.[1-9]\d*$/.test(config.rcTag)
    ? config.rcTag : null;
  return { webVersion, sourceCandidate };
}

export async function getApiBaseUrl() {
  if (resolvedApiBaseUrl !== null) return resolvedApiBaseUrl;
  const runtime = await loadRuntimeConfig();
  const configuredBaseUrl = import.meta.env.DEV && BUILD_TIME_API_BASE_URL
    ? BUILD_TIME_API_BASE_URL
    : runtime.apiBaseUrl || BUILD_TIME_API_BASE_URL;
  resolvedApiBaseUrl = resolveApiBaseUrl(
    configuredBaseUrl,
    import.meta.env.DEV ? false : runtime.apiUseBrowserHost === true,
    runtime.apiScheme || 'http',
    runtime.apiPort
  );
  return resolvedApiBaseUrl;
}

export function clearRuntimeConfigCache() {
  runtimeConfigPromise = null;
  resolvedApiBaseUrl = null;
}

type LoginResponseWire = {
  accessToken: string;
  expiresAt: string;
  sysUser: CurrentSysUserWire;
};

type CurrentSysUserWire = {
  sysUserPublicId: EntityId;
  username: string;
  email: string;
  displayName: string;
  roles: string[];
  canReadWorkerMetrics: boolean;
  resourcePermissionKeys?: string[];
  directoryAuthorizationSessionId?: string | null;
  authSource?: string;
  groups?: string[];
};

export type LoginResponse = {
  accessToken: string;
  expiresAt: string;
  sysUser: CurrentSysUser;
};

export type CurrentSysUser = {
  id: EntityId;
  username: string;
  email: string;
  displayName: string;
  roles: string[];
  canReadWorkerMetrics: boolean;
  resourcePermissionKeys?: string[];
  directoryAuthorizationSessionId?: string | null;
  authSource?: string;
  groups?: string[];
};

function mapCurrentSysUser(user: CurrentSysUserWire): CurrentSysUser {
  return {
    id: user.sysUserPublicId,
    username: user.username,
    email: user.email,
    displayName: user.displayName,
    roles: user.roles,
    canReadWorkerMetrics: user.canReadWorkerMetrics,
    resourcePermissionKeys: user.resourcePermissionKeys,
    directoryAuthorizationSessionId: user.directoryAuthorizationSessionId,
    authSource: user.authSource,
    groups: user.groups,
  };
}

export type PagedResult<T> = {
  items: T[];
  total: number;
  page: number;
  pageSize: number;
};

export type ListOptions = {
  sortBy?: string;
  sortDir?: 'asc' | 'desc';
  filters?: Record<string, string | number | boolean | null | undefined> & { id?: EntityId };
};

export type DeleteExecutionResult = {
  deleted?: boolean;
  Deleted?: boolean;
  id?: EntityId;
  Id?: EntityId;
  taskId?: EntityId;
  TaskId?: EntityId;
  workerDispatch?: WorkerDispatchExecutionDecision;
  WorkerDispatch?: WorkerDispatchExecutionDecision;
};

export type WorkerDispatchExecutionDecision = {
  mode?: string;
  Mode?: string;
  status?: string;
  Status?: string;
  blockReason?: string;
  BlockReason?: string;
};

export function getToken() {
  return localStorage.getItem(AUTH_TOKEN_STORAGE_KEY);
}

export function setToken(token: string) {
  localStorage.setItem(AUTH_TOKEN_STORAGE_KEY, token);
}

export function clearToken() {
  localStorage.removeItem(AUTH_TOKEN_STORAGE_KEY);
}

export type ApiProblemDetails = {
  type?: string;
  title?: string;
  status?: number;
  instance?: string;
  detail?: string;
  errorCode?: string;
  correlationId?: string;
  conflictCause?: string;
  blockingOperation?: { id: string; kind: 'model' | 'access'; phase: string } | null;
  errors?: Record<string, string[]>;
  error?: string;
  message?: string;
  code?: string;
  entity?: string;
  field?: string;
  effectiveAt?: string;
  validFrom?: string;
  validTo?: string | null;
  bounds?: string;
  count?: number;
  ids?: string[];
};

export class ApiError extends Error {
  status: number;
  payload: ApiProblemDetails | null;

  constructor(status: number, message: string, payload: ApiProblemDetails | null = null) {
    super(message);
    this.name = 'ApiError';
    this.status = status;
    this.payload = payload;
  }
}

type UnauthorizedListener = () => void;
const unauthorizedListeners = new Set<UnauthorizedListener>();

export function onUnauthorized(listener: UnauthorizedListener) {
  unauthorizedListeners.add(listener);
  return () => {
    unauthorizedListeners.delete(listener);
  };
}

export function notifyUnauthorized(rejectedToken: string | null = getToken()) {
  if (getToken() !== rejectedToken) return;
  clearToken();
  unauthorizedListeners.forEach((listener) => listener());
  if (typeof window !== 'undefined') {
    window.dispatchEvent(new CustomEvent('auth:unauthorized'));
  }
}

function getHttpStatusFallback(status: number): string {
  switch (status) {
    case 400:
      return 'Solicitud inválida (HTTP 400). Revise los datos enviados e intente nuevamente.';
    case 401:
      return 'Autenticación requerida (HTTP 401). La sesión no es válida o venció; vuelva a iniciar sesión.';
    case 403:
      return 'Acceso denegado (HTTP 403). La sesión es válida, pero el usuario no posee el permiso requerido para realizar esta acción.';
    case 404:
      return 'Recurso no encontrado (HTTP 404). El elemento solicitado no existe o ya no está disponible.';
    case 405:
      return 'Operación no permitida (HTTP 405). La acción solicitada no está habilitada para este recurso.';
    case 408:
      return 'La solicitud agotó el tiempo de espera (HTTP 408). Intente nuevamente.';
    case 409:
      return 'Conflicto de estado (HTTP 409). Los datos cambiaron o la operación no es válida en el estado actual.';
    case 412:
      return 'No se cumplió una condición requerida (HTTP 412). Actualice los datos e intente nuevamente.';
    case 422:
      return 'La solicitud no pudo procesarse (HTTP 422). Revise los datos y las reglas informadas.';
    case 429:
      return 'Se realizaron demasiadas solicitudes (HTTP 429). Espere un momento e intente nuevamente.';
    case 500:
      return 'La API encontró un error interno (HTTP 500). Intente nuevamente y, si persiste, consulte la correlación técnica.';
    case 502:
      return 'La API recibió una respuesta inválida de un servicio dependiente (HTTP 502). Intente nuevamente.';
    case 503:
      return 'El servicio no está disponible temporalmente (HTTP 503). Intente nuevamente más tarde.';
    case 504:
      return 'Un servicio dependiente agotó el tiempo de respuesta (HTTP 504). Intente nuevamente.';
    default:
      return `La operación no pudo completarse (HTTP ${status}).`;
  }
}

const genericProblemTitles = new Set([
  'about:blank',
  'bad request',
  'unauthorized',
  'forbidden',
  'not found',
  'method not allowed',
  'conflict',
  'unprocessable entity',
  'internal server error',
  'bad gateway',
  'service unavailable',
  'gateway timeout',
]);

function normalizeProblemMessage(value: unknown): string {
  return typeof value === 'string' ? value.trim() : '';
}

function isGenericProblemTitle(title: string): boolean {
  return genericProblemTitles.has(title.toLowerCase()) || /^error http \d{3}$/i.test(title);
}

function extractPrimaryMessage(payload: ApiProblemDetails | null, base: string): string {
  if (!payload) return base;

  // 1. Validaciones estructuradas del backend (ProblemDetails `errors`)
  if (payload.errors && typeof payload.errors === 'object') {
    for (const errorList of Object.values(payload.errors)) {
      if (Array.isArray(errorList) && errorList.length > 0 && typeof errorList[0] === 'string') {
        return errorList[0];
      }
    }
  }

  // 2. Mensaje funcional o detalle. Los títulos RFC genéricos no deben
  // ocultar un mensaje útil enviado por el backend.
  const detail = normalizeProblemMessage(payload.detail);
  const message = normalizeProblemMessage(payload.message);
  const error = normalizeProblemMessage(payload.error);
  const title = normalizeProblemMessage(payload.title);
  if (detail) return detail;
  if (message) return message;
  if (error) return error;
  if (title && !isGenericProblemTitle(title)) return title;

  return base;
}

function buildErrorMessage(status: number, payload: ApiProblemDetails | null) {
  const base = getHttpStatusFallback(status);
  if (!payload) return base;

  const primary = extractPrimaryMessage(payload, base);
  const message = primary === base || primary.includes(`HTTP ${status}`)
    ? primary
    : `${primary} (HTTP ${status})`;
  const errorCode = normalizeProblemMessage(payload.errorCode);
  const correlationId = normalizeProblemMessage(payload.correlationId);
  const code = errorCode ? `Código: ${errorCode}` : '';
  const tracking = correlationId ? `Correlación técnica: ${correlationId}` : '';

  return [message, code, tracking].filter(Boolean).join(' | ');
}

export function getApiErrorDisplayMessage(error: unknown): string {
  if (error instanceof ApiError) {
    return buildErrorMessage(error.status, error.payload);
  }
  if (error instanceof Error) return error.message;
  if (typeof error === 'string') return error;
  return 'Error al procesar la solicitud';
}

export type ApiRequestOptions = RequestInit & { timeoutMs?: number; query?: boolean };

export async function request<T>(path: string, options: ApiRequestOptions = {}): Promise<T> {
  const { timeoutMs: requestedTimeoutMs, query, ...fetchOptions } = options;
  if (options.signal?.aborted) throw new DOMException('Consulta cancelada.', 'AbortError');
  const token = getToken();
  const apiBaseUrl = await getApiBaseUrl();
  if (options.signal?.aborted) throw new DOMException('Consulta cancelada.', 'AbortError');
  const controller = new AbortController();
  const timeoutMs = requestedTimeoutMs ?? Number(import.meta.env.VITE_API_TIMEOUT_MS ?? 75000);
  const timeout = window.setTimeout(() => controller.abort('timeout'), timeoutMs);
  const externalSignal = options.signal;
  const combinedSignal = externalSignal
    ? AbortSignal.any([externalSignal, controller.signal])
    : controller.signal;
  const isQuery = query ?? (options.method ?? 'GET').toUpperCase() === 'GET';
  const submissionKey = isQuery ? undefined : modelSubmissionKey(path, fetchOptions);
  const cancellation = isQuery ? trackQueryCancellation(apiBaseUrl, token, combinedSignal, timeoutMs) : undefined;
  try {
    let response: Response;
    try {
      response = await fetch(`${apiBaseUrl}${path}`, {
        ...fetchOptions,
        signal: combinedSignal,
        headers: {
          ...(!(typeof FormData !== 'undefined' && options.body instanceof FormData) ? { 'Content-Type': 'application/json' } : {}),
          ...(token ? { Authorization: `Bearer ${token}` } : {}),
          ...(submissionKey ? Object.fromEntries(new Headers(options.headers).entries()) : options.headers ?? {}),
          ...(submissionKey ? { 'idempotency-key': submissionKey } : {}),
          ...cancellation?.headers,
        }
      });
    } catch (error) {
      if (externalSignal?.aborted) throw new DOMException('Consulta cancelada.', 'AbortError');
      if (controller.signal.aborted)
        throw new ApiError(408, `La API SATAxis no respondió dentro de ${Math.round(timeoutMs / 1000)} segundos (${apiBaseUrl}).`, { code: 'query_timeout' });
      throw new ApiError(0, `No se pudo conectar con la API en ${apiBaseUrl}. Verifique el servicio SATAxisApi, el proxy IIS y que el navegador pueda acceder a esa dirección.`);
    }

    if (!response.ok) {
      if (isQuery && response.status === 499) throw new DOMException('Consulta cancelada.', 'AbortError');
      let payload: Record<string, unknown> | null = null;
      try { payload = await response.json() as Record<string, unknown>; } catch { payload = null; }

      if (response.status === 401) {
        notifyUnauthorized(token);
      }
      if (response.status === 403 && getToken() === token && !path.endsWith('/auth/me')) {
        window.dispatchEvent(new Event('auth:permissions-denied'));
      }

      throw new ApiError(response.status, buildErrorMessage(response.status, payload), payload);
    }

    const responseText = await response.text();
    if (submissionKey && response.headers.get('Idempotency-Replayed') === 'true') {
      throw new ModelSubmissionRecovered(JSON.parse(responseText) as ModelSubmissionReceipt);
    }
    if (!responseText.trim()) return undefined as T;
    try {
      return JSON.parse(responseText) as T;
    } catch {
      throw new ApiError(response.status, 'La API SATAxis devolvió una respuesta JSON inválida.');
    }
  } catch (error) {
    if (externalSignal?.aborted) throw new DOMException('Consulta cancelada.', 'AbortError');
    if (error instanceof ModelSubmissionRecovered) throw error;
    if (submissionKey && token === getToken() && (!(error instanceof ApiError) || error.status === 0
      || error.status === 408 || error.status >= 500 || error.status < 300)) {
      const receipt = await request<ModelSubmissionReceipt>(`/api/modelchangesubmissions/${submissionKey}`,
        { signal: externalSignal, timeoutMs: 10000, cache: 'no-store' }).catch(() => null);
      if (receipt && token === getToken()) throw new ModelSubmissionRecovered(receipt);
    }
    if (controller.signal.aborted)
      throw new ApiError(408, `La API SATAxis no respondió dentro de ${Math.round(timeoutMs / 1000)} segundos (${apiBaseUrl}).`, { code: 'query_timeout' });
    throw error;
  } finally {
    cancellation?.dispose();
    window.clearTimeout(timeout);
  }
}

type DownloadedFile = {
  blob: Blob;
  fileName: string;
  contentType: string;
};

async function downloadFile(path: string, options: { signal?: AbortSignal } = {}): Promise<DownloadedFile> {
  if (options.signal?.aborted) throw new DOMException('Descarga cancelada.', 'AbortError');
  const token = getToken();
  const apiBaseUrl = await getApiBaseUrl();
  if (options.signal?.aborted) throw new DOMException('Descarga cancelada.', 'AbortError');
  const controller = new AbortController();
  const timeoutMs = Number(import.meta.env.VITE_API_TIMEOUT_MS ?? 75000);
  const timeout = window.setTimeout(() => controller.abort('timeout'), timeoutMs);
  const signal = options.signal ? AbortSignal.any([options.signal, controller.signal]) : controller.signal;
  const cancellation = trackQueryCancellation(apiBaseUrl, token, signal, timeoutMs);
  try {
    let response: Response;
    try {
      response = await fetch(`${apiBaseUrl}${path}`, {
        signal,
        headers: { ...(token ? { Authorization: `Bearer ${token}` } : {}), ...cancellation.headers },
      });
    } catch (error) {
      if (options.signal?.aborted) throw new DOMException('Descarga cancelada.', 'AbortError');
      if (controller.signal.aborted)
        throw new ApiError(408, `La descarga no respondió dentro de ${Math.round(timeoutMs / 1000)} segundos (${apiBaseUrl}).`, { code: 'query_timeout' });
      throw new ApiError(0, `No se pudo conectar con la API SATAxis en ${apiBaseUrl}.`);
    }
    if (!response.ok) {
      let payload: Record<string, unknown> | null = null;
      try { payload = await response.json() as Record<string, unknown>; } catch { payload = null; }
      if (response.status === 401) notifyUnauthorized(token);
      throw new ApiError(response.status, buildErrorMessage(response.status, payload), payload);
    }
    const disposition = response.headers.get('Content-Disposition') ?? '';
    const encodedName = disposition.match(/filename\*=UTF-8''([^;]+)/i)?.[1];
    const regularName = disposition.match(/filename="?([^";]+)"?/i)?.[1];
    let fileName = regularName || 'evidencia';
    if (encodedName) {
      try { fileName = decodeURIComponent(encodedName); } catch { fileName = encodedName; }
    }
    return {
      blob: await response.blob(),
      fileName,
      contentType: response.headers.get('Content-Type') ?? 'application/octet-stream',
    };
  } catch (error) {
    if (options.signal?.aborted) throw new DOMException('Descarga cancelada.', 'AbortError');
    if (controller.signal.aborted)
      throw new ApiError(408, `La descarga no respondió dentro de ${Math.round(timeoutMs / 1000)} segundos (${apiBaseUrl}).`, { code: 'query_timeout' });
    throw error;
  } finally {
    cancellation.dispose();
    window.clearTimeout(timeout);
  }
}

function buildListPath(resource: string, page: number, pageSize: number, search?: string, options?: ListOptions) {
  const params = new URLSearchParams({ page: String(page), pageSize: String(pageSize) });
  if (search?.trim()) params.set('search', search.trim());
  if (options?.sortBy) params.set('sortBy', options.sortBy);
  if (options?.sortDir) params.set('sortDir', options.sortDir);
  Object.entries(options?.filters ?? {}).forEach(([key, value]) => {
    if (!key || value === undefined || value === null || String(value).trim() === '') return;
    const serialized = String(value).trim();
    params.set(`filter.${key}`, serialized);
  });
  return `/api/${resource}?${params.toString()}`;
}

function normalizePagedResult<T>(payload: unknown, page: number, pageSize: number): PagedResult<T> {
  const record = (payload && typeof payload === 'object') ? payload as Record<string, unknown> : {};
  const itemsSource = Array.isArray(record.items) ? record.items
    : Array.isArray(record.data) ? record.data
      : Array.isArray(record.rows) ? record.rows
        : Array.isArray(record.records) ? record.records
          : Array.isArray(payload) ? payload
            : [];
  const totalRaw = record.total ?? record.count ?? record.totalCount ?? itemsSource.length;
  const total = Number(totalRaw);
  const currentPage = Number(record.page ?? page);
  const currentPageSize = Number(record.pageSize ?? pageSize);
  return {
    items: itemsSource as T[],
    total: Number.isFinite(total) ? total : itemsSource.length,
    page: Number.isFinite(currentPage) ? currentPage : page,
    pageSize: Number.isFinite(currentPageSize) ? currentPageSize : pageSize
  };
}

export const api = {
  login: async (email: string, password: string): Promise<LoginResponse> => {
    const response = await request<LoginResponseWire>('/api/auth/login', {
      method: 'POST',
      body: JSON.stringify({ email, password })
    });
    return { ...response, sysUser: mapCurrentSysUser(response.sysUser) };
  },
  me: async (signal?: AbortSignal): Promise<CurrentSysUser> => mapCurrentSysUser(await request<CurrentSysUserWire>('/api/auth/me', { signal })),
  dashboard: (signal?: AbortSignal) => request<Record<string, unknown>>('/api/dashboard/initial', { signal }),
  raw: <T = unknown>(path: string, options: ApiRequestOptions = {}) => request<T>(path, options),
  download: (path: string, options?: { signal?: AbortSignal }) => downloadFile(path, options),
  list: async <T>(resource: string, page = 1, pageSize = 50, search?: string, options?: ListOptions, signal?: AbortSignal) => {
    const payload = await request<unknown>(buildListPath(resource, page, pageSize, search, options), { signal });
    return normalizePagedResult<T>(payload, page, pageSize);
  },
  get: <T>(resource: string, id: EntityId, signal?: AbortSignal) => request<T>(`/api/${resource}/${id}`, { signal }),
  create: <T>(resource: string, payload: unknown) => request<T>(`/api/${resource}`, { method: 'POST', body: JSON.stringify(payload) }),
  update: async <T>(resource: string, id: EntityId, payload: unknown) => {
    try {
      return await request<T>(`/api/${resource}/${id}`, { method: 'PUT', body: JSON.stringify(payload) });
    } catch (error) {
      const message = error instanceof Error ? error.message : String(error ?? '');
      if (message.includes('405')) return await request<T>(`/api/${resource}/${id}/update`, { method: 'POST', body: JSON.stringify(payload) });
      throw error;
    }
  },
  remove: async <T = void>(resource: string, id: EntityId) => {
    try {
      return await request<T>(`/api/${resource}/${id}`, { method: 'DELETE' });
    } catch (error) {
      const message = error instanceof Error ? error.message : String(error ?? '');
      if (message.includes('405')) {
        return await request<T>(`/api/${resource}/${id}/delete`, { method: 'POST' });
      }
      throw error;
    }
  },
  post: <T>(path: string, payload?: unknown, options: ApiRequestOptions = {}) => request<T>(path, { ...options, method: 'POST', body: payload ? JSON.stringify(payload) : undefined })
};
