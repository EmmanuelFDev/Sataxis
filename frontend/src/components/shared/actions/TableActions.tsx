import React from "react";
import {
  PencilIcon,
  UserPlusIcon,
  TrashIcon,
  EyeIcon,
  ArrowPathIcon,
  PowerIcon,
} from "@heroicons/react/24/outline";
import { DropdownListItem } from "@/components/ui/DropdownListLayout";

export interface TableActionButtonProps {
  label?: string;
  onClick?: (e: React.MouseEvent) => void;
  className?: string;
  disabled?: boolean;
}

/**
 * Reusable Agnostic Edit Button Action for Dropdown Tables.
 */
export function EditButton({
  label = "Editar",
  onClick,
  className,
  disabled,
}: TableActionButtonProps) {
  return (
    <DropdownListItem
      icon={<PencilIcon className="w-4 h-4 text-inherit" />}
      label={label}
      onClick={onClick}
      isDisabled={disabled}
      className={className}
    />
  );
}

/**
 * Reusable Agnostic Assign Button Action for Dropdown Tables.
 */
export function AssignButton({
  label = "Asignar",
  onClick,
  className,
  disabled,
}: TableActionButtonProps) {
  return (
    <DropdownListItem
      icon={<UserPlusIcon className="w-4 h-4 text-emerald-600" />}
      label={label}
      onClick={onClick}
      isDisabled={disabled}
      className={className}
    />
  );
}

/**
 * Reusable Agnostic Delete Button Action for Dropdown Tables.
 */
export function DeleteButton({
  label = "Eliminar",
  onClick,
  className,
  disabled,
  isDanger = false,
}: TableActionButtonProps & { isDanger?: boolean }) {
  return (
    <DropdownListItem
      icon={<TrashIcon className="w-4 h-4 text-inherit" />}
      label={label}
      isDanger={isDanger}
      onClick={onClick}
      isDisabled={disabled}
      className={className}
    />
  );
}

/**
 * Reusable Agnostic View Detail Button Action for Dropdown Tables.
 */
export function ViewDetailButton({
  label = "Ver",
  onClick,
  className,
  disabled,
}: TableActionButtonProps) {
  return (
    <DropdownListItem
      icon={<EyeIcon className="w-4 h-4 text-inherit" />}
      label={label}
      onClick={onClick}
      isDisabled={disabled}
      className={className}
    />
  );
}

/**
 * Reusable Agnostic Refresh / Sync Button Action for Dropdown Tables.
 */
export function RefreshActionButton({
  label = "Actualizar",
  onClick,
  className,
  disabled,
}: TableActionButtonProps) {
  return (
    <DropdownListItem
      icon={<ArrowPathIcon className="w-4 h-4 text-blue-600" />}
      label={label}
      onClick={onClick}
      isDisabled={disabled}
      className={className}
    />
  );
}

export function StatusToggleButton({
  label,
  onClick,
  className,
  disabled,
}: TableActionButtonProps & { label: "Activar" | "Desactivar" }) {
  return (
    <DropdownListItem
      icon={<PowerIcon className="w-4 h-4 text-inherit" />}
      label={label}
      onClick={onClick}
      isDisabled={disabled}
      className={className}
    />
  );
}
