import React, {
  createContext,
  useContext,
  useEffect,
  useState,
} from "react";
import type {
  ApprovalRequestOptions,
  ApprovalSubmissionPayload,
} from "./ApprovalCard.types";
import { FloatingApprovalCard } from "./FloatingApprovalCard";

interface ActiveApprovalItem extends ApprovalRequestOptions {
  id: string;
  rejectFn?: (reason?: any) => void;
}

type ApprovalListener = (items: ActiveApprovalItem[]) => void;

let activeApprovals: ActiveApprovalItem[] = [];
const listeners = new Set<ApprovalListener>();

function notify() {
  listeners.forEach((l) => l([...activeApprovals]));
}

/**
 * Global singleton to open / dismiss approval cards imperatively anywhere in the app
 * (similar to toast(...) from sonner).
 * Guarantees a single active approval card at any given time.
 */
export const approval = {
  /**
   * Request a human-in-the-loop approval card.
   * Returns a promise that resolves with the user's answers upon submission, or rejects if dismissed.
   */
  request: (
    options: Omit<ApprovalRequestOptions, "id"> & { id?: string }
  ): Promise<ApprovalSubmissionPayload> => {
    // Dismiss any previously open approvals so only 1 exists at a time
    if (activeApprovals.length > 0) {
      activeApprovals.forEach((prev) => {
        prev.rejectFn?.(new Error("Superseded by new approval request"));
        prev.onDismiss?.();
      });
      activeApprovals = [];
    }

    return new Promise((resolve, reject) => {
      const id = options.id || `approval_${Date.now()}`;

      const item: ActiveApprovalItem = {
        ...options,
        id,
        rejectFn: reject,
        onSubmit: async (payload) => {
          try {
            await options.onSubmit?.(payload);
            resolve(payload);
          } catch (err) {
            reject(err);
          } finally {
            approval.dismiss(id);
          }
        },
        onDismiss: () => {
          options.onDismiss?.();
          reject(new Error("Approval dismissed by user"));
          approval.dismiss(id);
        },
      };

      activeApprovals = [item];
      notify();
    });
  },

  /** Dismiss an active approval card by ID (or dismiss all if no ID passed) */
  dismiss: (id?: string) => {
    if (id) {
      activeApprovals = activeApprovals.filter((a) => a.id !== id);
    } else {
      activeApprovals = [];
    }
    notify();
  },
};

export interface ApprovalContextType {
  requestApproval: (
    options: Omit<ApprovalRequestOptions, "id"> & { id?: string }
  ) => Promise<ApprovalSubmissionPayload>;
  dismissApproval: (id?: string) => void;
  activeCount: number;
}

const ApprovalContext = createContext<ApprovalContextType>({
  requestApproval: approval.request,
  dismissApproval: approval.dismiss,
  activeCount: 0,
});

export function useApproval() {
  return useContext(ApprovalContext);
}

/**
 * ApprovalHost: Render this once near the root of the app (e.g. in App.tsx next to <Toaster />).
 * It listens to all approval.request(...) calls and displays floating cards in the corner.
 */
export function ApprovalHost({
  defaultPosition = "bottom-right",
}: {
  defaultPosition?: "top-left" | "top-right" | "bottom-left" | "bottom-right";
}) {
  const [items, setItems] = useState<ActiveApprovalItem[]>(activeApprovals);

  useEffect(() => {
    const handleUpdate = (updated: ActiveApprovalItem[]) => setItems(updated);
    listeners.add(handleUpdate);
    return () => {
      listeners.delete(handleUpdate);
    };
  }, []);

  if (items.length === 0) return null;

  return (
    <>
      {items.map((item) => (
        <FloatingApprovalCard
          key={item.id}
          position={item.position || defaultPosition}
          title={item.title}
          description={item.description}
          questions={item.questions}
          successMessage={item.successMessage}
          onAnswersSubmit={item.onSubmit}
          onDismiss={item.onDismiss}
        />
      ))}
    </>
  );
}

export function ApprovalProvider({
  children,
  defaultPosition = "bottom-right",
}: {
  children: React.ReactNode;
  defaultPosition?: "top-left" | "top-right" | "bottom-left" | "bottom-right";
}) {
  const [items, setItems] = useState<ActiveApprovalItem[]>(activeApprovals);

  useEffect(() => {
    const handleUpdate = (updated: ActiveApprovalItem[]) => setItems(updated);
    listeners.add(handleUpdate);
    return () => {
      listeners.delete(handleUpdate);
    };
  }, []);

  const value: ApprovalContextType = {
    requestApproval: approval.request,
    dismissApproval: approval.dismiss,
    activeCount: items.length,
  };

  return (
    <ApprovalContext.Provider value={value}>
      {children}
      <ApprovalHost defaultPosition={defaultPosition} />
    </ApprovalContext.Provider>
  );
}
