import { useMemo, useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { getAccessModel } from "../api/accessModelRepository";
import {
  buildAccessModel,
  calculateAccessModelKpis,
  filterAccessModel,
} from "../domain/accessModelService";
import type { AccessModelData } from "../domain/types/accessModelTypes";

const EMPTY_ACCESS_MODEL: AccessModelData = {
  technicalPlatforms: [],
  applications: [],
  roles: [],
  permissions: [],
  rolePermissions: [],
};

export function useAccessModelPage() {
  const [search, setSearch] = useState("");
  const { data, isLoading, refetch } = useQuery({
    queryKey: ["access-model"],
    queryFn: getAccessModel,
  });
  const currentData = data ?? EMPTY_ACCESS_MODEL;
  const model = useMemo(() => buildAccessModel(currentData), [currentData]);
  const rows = useMemo(() => filterAccessModel(model, search), [model, search]);
  const kpis = useMemo(
    () => calculateAccessModelKpis(currentData, rows),
    [currentData, rows],
  );

  return {
    isLoading,
    kpis,
    refresh: () => void refetch(),
    rows,
    search,
    setSearch,
  };
}
