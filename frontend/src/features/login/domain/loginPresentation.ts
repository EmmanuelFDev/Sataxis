export const PRODUCT_COPYRIGHT = "Copyright NovaSyS 2026";
export const SATAXIS_APP_ICON = 'sataxis-login-sidebar-mark.png';
export const SATAXIS_BRAND_MARK = SATAXIS_APP_ICON;

export function resolvePublicAsset(name: string) {
  const baseHref = document.querySelector("base")?.getAttribute("href");
  if (baseHref) {
    return `${baseHref.endsWith("/") ? baseHref : `${baseHref}/`}${name}`;
  }

  const viteBase = import.meta.env.BASE_URL;
  if (viteBase && viteBase !== "./" && viteBase !== "/") {
    return `${viteBase.endsWith("/") ? viteBase : `${viteBase}/`}${name}`;
  }

  const firstSegment = window.location.pathname.split("/").filter(Boolean)[0];
  const appBase = firstSegment?.toLowerCase() === "sataxis"
    ? `/${firstSegment}/`
    : "/";
  return `${appBase}${name}`;
}
