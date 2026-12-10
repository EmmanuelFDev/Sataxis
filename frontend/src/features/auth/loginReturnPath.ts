export interface LoginRouteState { returnTo?: string }

export function loginReturnPath(state: LoginRouteState | null | undefined): string {
  const path = state?.returnTo;
  if (typeof path !== 'string' || !path.startsWith('/') || path.startsWith('//')) return '/';
  const origin = 'https://sataxis.invalid';
  try {
    const target = new URL(path, origin);
    if (target.origin !== origin || target.pathname === '/login') return '/';
    return target.pathname + target.search + target.hash;
  } catch { return '/'; }
}
