import { CircleAlert, CircleCheck, X } from "lucide-react";
import { createContext, useCallback, useContext, useEffect, useRef, useState } from "react";
import { cn } from "@/lib/utils";

// A short message above the section bar after each change, so the user sees it took.
// Problems stay longer than confirmations and can be dismissed by hand.

export type Tone = "ok" | "warn";

interface Message {
  id: number;
  text: string;
  tone: Tone;
}

const NotifyContext = createContext<(text: string, tone?: Tone) => void>(() => {});

export function useNotify() {
  return useContext(NotifyContext);
}

export function NotifyProvider({ children }: { children: React.ReactNode }) {
  const [message, setMessage] = useState<Message | null>(null);
  const counter = useRef(0);

  const notify = useCallback((text: string, tone: Tone = "ok") => setMessage({ id: ++counter.current, text, tone }), []);

  useEffect(() => {
    if (!message) return;
    const timer = setTimeout(() => setMessage(null), message.tone === "ok" ? 2800 : 7000);
    return () => clearTimeout(timer);
  }, [message]);

  return (
    <NotifyContext.Provider value={notify}>
      {children}
      <div role="status" aria-live="polite" className="pointer-events-none absolute inset-x-3 bottom-[62px] z-40">
        {message && (
          <div
            key={message.id}
            className="toast-in bg-foreground text-background pointer-events-auto flex items-start gap-2 rounded-lg py-2 pr-1.5 pl-2.5 text-xs font-medium shadow-lg"
          >
            {message.tone === "ok" ? (
              <CircleCheck className="mt-px size-4 shrink-0 text-green-500 dark:text-green-700" aria-hidden />
            ) : (
              <CircleAlert className="mt-px size-4 shrink-0 text-amber-500 dark:text-amber-700" aria-hidden />
            )}
            <span className={cn("min-w-0 flex-1 py-px")}>{message.text}</span>
            <button aria-label="Dismiss" onClick={() => setMessage(null)} className="hover:bg-background/15 flex size-5 shrink-0 items-center justify-center rounded">
              <X className="size-3" aria-hidden />
            </button>
          </div>
        )}
      </div>
    </NotifyContext.Provider>
  );
}
