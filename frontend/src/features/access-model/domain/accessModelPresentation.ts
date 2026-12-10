import { t } from "../../../utils/display";

export function accessModelEntityLabel(id: string, code: string, name: string) {
  if (name && code) return name;
  return name || code || id;
}

export function accessModelStateLabel(value: string) {
  return t(value);
}
