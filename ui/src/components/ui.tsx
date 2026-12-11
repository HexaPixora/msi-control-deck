import * as React from "react";
import { cn } from "@/lib/utils";

// Small set of shadcn/ui-style primitives (new-york look, same tokens and
// class conventions) written by hand so the panel has no Radix dependency yet.

export function Card({ className, ...props }: React.ComponentProps<"div">) {
  return <div className={cn("bg-card text-card-foreground rounded-xl border shadow-sm", className)} {...props} />;
}

type BadgeVariant = "default" | "secondary" | "outline" | "ok" | "warn" | "destructive";

const badgeStyles: Record<BadgeVariant, string> = {
  default: "bg-primary text-primary-foreground border-transparent",
  secondary: "bg-secondary text-secondary-foreground border-transparent",
  outline: "text-foreground",
  ok: "border-ok/30 bg-ok/10 text-ok",
  warn: "border-warn/30 bg-warn/10 text-warn",
  destructive: "border-destructive/30 bg-destructive/10 text-destructive",
};

export function Badge({
  className,
  variant = "secondary",
  ...props
}: React.ComponentProps<"span"> & { variant?: BadgeVariant }) {
  return (
    <span
      className={cn(
        "inline-flex items-center gap-1 rounded-md border px-2 py-0.5 text-[11px] font-medium whitespace-nowrap",
        badgeStyles[variant],
        className,
      )}
      {...props}
    />
  );
}

export function Button({
  className,
  variant = "ghost",
  ...props
}: React.ComponentProps<"button"> & { variant?: "ghost" | "outline" }) {
  return (
    <button
      className={cn(
        "inline-flex h-8 items-center justify-center gap-1.5 rounded-md px-2.5 text-xs font-medium transition-colors",
        "focus-visible:ring-ring/50 outline-none focus-visible:ring-[3px] disabled:pointer-events-none disabled:opacity-50",
        variant === "ghost" && "hover:bg-accent hover:text-accent-foreground",
        variant === "outline" && "bg-background hover:bg-accent border shadow-xs",
        className,
      )}
      {...props}
    />
  );
}

export function Input({ className, ...props }: React.ComponentProps<"input">) {
  return (
    <input
      className={cn(
        "border-input placeholder:text-muted-foreground dark:bg-input/30 h-8 w-full rounded-md border bg-transparent px-2.5 text-xs shadow-xs outline-none",
        "focus-visible:border-ring focus-visible:ring-ring/50 focus-visible:ring-[3px]",
        className,
      )}
      {...props}
    />
  );
}

export function Progress({ value, tone = "default" }: { value: number; tone?: "default" | "warn" | "destructive" }) {
  const clamped = Math.max(0, Math.min(100, value));
  return (
    <div
      role="progressbar"
      aria-valuenow={Math.round(clamped)}
      aria-valuemin={0}
      aria-valuemax={100}
      className="bg-secondary h-1.5 w-full overflow-hidden rounded-full"
    >
      <div
        className={cn(
          "h-full rounded-full transition-all",
          tone === "default" && "bg-primary",
          tone === "warn" && "bg-warn",
          tone === "destructive" && "bg-destructive",
        )}
        style={{ width: `${clamped}%` }}
      />
    </div>
  );
}

export function Tabs<T extends string>({
  value,
  onChange,
  items,
}: {
  value: T;
  onChange: (value: T) => void;
  items: { value: T; label: string; count?: number }[];
}) {
  return (
    <div role="tablist" className="bg-muted text-muted-foreground inline-flex h-8 w-full items-center rounded-lg p-[3px]">
      {items.map((item) => (
        <button
          key={item.value}
          role="tab"
          aria-selected={value === item.value}
          onClick={() => onChange(item.value)}
          className={cn(
            "inline-flex h-full flex-1 items-center justify-center gap-1.5 rounded-md px-2 text-xs font-medium transition-colors",
            "focus-visible:ring-ring/50 outline-none focus-visible:ring-[3px]",
            value === item.value ? "bg-background text-foreground dark:bg-input/40 shadow-sm" : "hover:text-foreground",
          )}
        >
          {item.label}
          {item.count !== undefined && <span className="text-muted-foreground tabular-nums">{item.count}</span>}
        </button>
      ))}
    </div>
  );
}
