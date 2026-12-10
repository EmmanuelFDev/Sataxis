import { useCallback, useState } from "react";

export function useTabs<Value extends string>(initialTab: Value) {
  const [activeTab, setActiveTab] = useState<Value>(initialTab);

  const selectTab = useCallback((tab: Value) => {
    setActiveTab(tab);
  }, []);

  return {
    activeTab,
    selectTab,
  };
}
