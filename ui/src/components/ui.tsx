import * as React from "react";
import { ChevronDown } from "lucide-react";
import { cn } from "@/lib/utils";

// Small set of shadcn/ui-style primitives (new-york look, same tokens and
// class conventions) written by hand so the app has no Radix dependency yet.
// Keyboard focus is drawn by one rule in index.css, so nothing here adds its own ring.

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
        "inline-flex items-center gap-1 rounded-md border px-2 py-0.5 text-xs font-medium whitespace-nowrap",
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
}: React.ComponentProps<"button"> & { variant?: "ghost" | "outline" | "primary" }) {
  return (
    <button
      className={cn(
        "inline-flex h-8 items-center justify-center gap-1.5 rounded-md px-2.5 text-xs font-medium transition-colors",
        "disabled:pointer-events-none disabled:opacity-50",
        variant === "ghost" && "hover:bg-accent hover:text-accent-foreground",
        variant === "primary" && "bg-brand text-brand-foreground hover:bg-brand/90",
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
        "border-input placeholder:text-muted-foreground dark:bg-input/30 h-8 w-full rounded-md border bg-transparent px-2.5 text-xs shadow-xs",
        "focus-visible:border-brand",
        className,
      )}
      {...props}
    />
  );
}

export function Progress({ value, tone = "default", label }: { value: number; tone?: "default" | "warn" | "destructive" | "ok"; label?: string }) {
  const clamped = Math.max(0, Math.min(100, value));
  return (
    <div
      role="progressbar"
      aria-label={label}
      aria-valuenow={Math.round(clamped)}
      aria-valuemin={0}
      aria-valuemax={100}
      className="bg-secondary h-1.5 w-full overflow-hidden rounded-full"
    >
      <div
        className={cn(
          "h-full rounded-full transition-all",
          tone === "default" && "bg-primary",
          tone === "ok" && "bg-ok",
          tone === "warn" && "bg-warn",
          tone === "destructive" && "bg-destructive",
        )}
        style={{ width: `${clamped}%` }}
      />
    </div>
  );
}

/** Moves focus along a row of buttons with the arrow keys, Home and End. Returns the next index, or null. */
function arrowIndex(event: React.KeyboardEvent, current: number, count: number): number | null {
  if (event.key === "ArrowRight" || event.key === "ArrowDown") return (current + 1) % count;
  if (event.key === "ArrowLeft" || event.key === "ArrowUp") return (current - 1 + count) % count;
  if (event.key === "Home") return 0;
  if (event.key === "End") return count - 1;
  return null;
}

export function Tabs<T extends string>({
  value,
  onChange,
  items,
  label,
}: {
  value: T;
  onChange: (value: T) => void;
  items: { value: T; label: string; count?: number }[];
  label?: string;
}) {
  const refs = React.useRef<(HTMLButtonElement | null)[]>([]);
  return (
    <div role="tablist" aria-label={label} className="bg-muted text-muted-foreground inline-flex h-8 w-full items-center rounded-lg p-[3px]">
      {items.map((item, i) => (
        <button
          key={item.value}
          ref={(el) => {
            refs.current[i] = el;
          }}
          role="tab"
          aria-selected={value === item.value}
          tabIndex={value === item.value ? 0 : -1}
          onClick={() => onChange(item.value)}
          onKeyDown={(e) => {
            const next = arrowIndex(e, i, items.length);
            if (next === null) return;
            e.preventDefault();
            onChange(items[next].value);
            refs.current[next]?.focus();
          }}
          className={cn(
            "inline-flex h-full flex-1 items-center justify-center gap-1.5 rounded-md px-2 text-xs font-medium transition-colors",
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

export interface NavItem<T extends string> {
  value: T;
  label: string;
  icon: React.ReactNode;
  count?: number;
  /** A short note in place of the count, such as "Update". */
  note?: string;
}

/** One page in the sidebar. */
export function NavButton<T extends string>({ item, active, onClick }: { item: NavItem<T>; active: boolean; onClick: (value: T) => void }) {
  return (
    <button
      aria-current={active ? "page" : undefined}
      onClick={() => onClick(item.value)}
      className={cn(
        "flex h-9 w-full items-center gap-3 rounded-lg px-3 text-left transition-colors [&>svg]:size-4 [&>svg]:shrink-0",
        active ? "bg-brand/12 [&>svg]:text-brand font-semibold" : "text-muted-foreground hover:bg-accent/60 hover:text-foreground",
      )}
    >
      {item.icon}
      <span className="flex-1">{item.label}</span>
      {item.note ? (
        <span className="bg-brand/15 text-brand rounded-md px-1.5 text-[11px] font-medium">{item.note}</span>
      ) : (
        item.count !== undefined && <span className="text-muted-foreground text-xs font-normal tabular-nums">{item.count}</span>
      )}
    </button>
  );
}

export function Switch({ checked, onChange, label, disabled }: { checked: boolean; onChange: (value: boolean) => void; label: string; disabled?: boolean }) {
  return (
    <button
      role="switch"
      aria-checked={checked}
      aria-label={label}
      disabled={disabled}
      onClick={() => onChange(!checked)}
      className={cn(
        "relative inline-flex h-5 w-9 shrink-0 items-center rounded-full transition-colors disabled:opacity-50",
        checked ? "bg-brand" : "bg-input",
      )}
    >
      <span className={cn("bg-background block size-4 rounded-full shadow transition-transform", checked ? "translate-x-4" : "translate-x-0.5")} />
    </button>
  );
}

/** One choice out of a few, as a row of equal buttons. */
export function Segmented<T extends string>({
  value,
  onChange,
  options,
  label,
  disabled,
}: {
  value: T | null;
  onChange: (value: T) => void;
  options: { value: T; label: string; hint?: string }[];
  label: string;
  disabled?: boolean;
}) {
  return (
    <div role="radiogroup" aria-label={label} className="bg-muted flex w-full items-center gap-0.5 rounded-lg p-[3px] font-medium">
      {options.map((option) => (
        <button
          key={option.value}
          role="radio"
          aria-checked={value === option.value}
          disabled={disabled}
          title={option.hint}
          onClick={() => value !== option.value && onChange(option.value)}
          className={cn(
            "h-7 min-w-0 flex-1 rounded-md px-1.5 whitespace-nowrap transition-colors disabled:opacity-60",
            value === option.value ? "bg-background text-foreground dark:bg-input/60 shadow-sm" : "text-muted-foreground hover:text-foreground",
          )}
        >
          {option.label}
        </button>
      ))}
    </div>
  );
}

export function SectionTitle({ children, action }: { children: React.ReactNode; action?: React.ReactNode }) {
  return (
    <div className="mb-1.5 flex items-center justify-between px-1">
      <h2 className="text-muted-foreground text-xs font-medium tracking-wide uppercase">{children}</h2>
      {action}
    </div>
  );
}

/** The small rounded square every section shows its icon in. */
export function IconTile({ children, className }: { children: React.ReactNode; className?: string }) {
  return (
    <span aria-hidden className={cn("bg-muted text-foreground flex size-6 shrink-0 items-center justify-center rounded-md [&>svg]:size-[13px]", className)}>
      {children}
    </span>
  );
}

/**
 * One block of controls: an icon, a title, an optional note on the right, then the content.
 * Pass flush when the content brings its own rows and padding.
 */
export function Section({
  icon,
  title,
  aside,
  flush,
  className,
  children,
}: {
  icon: React.ReactNode;
  title: React.ReactNode;
  aside?: React.ReactNode;
  flush?: boolean;
  className?: string;
  children?: React.ReactNode;
}) {
  const id = React.useId();
  return (
    <section aria-labelledby={id} className={cn("bg-card text-card-foreground shrink-0 rounded-xl border shadow-sm", !flush && "px-4 pt-2.5 pb-3", flush && "overflow-hidden", className)}>
      <div className={cn("flex items-center gap-2", flush ? "px-4 pt-2.5 pb-2" : "mb-2.5")}>
        <IconTile>{icon}</IconTile>
        <h2 id={id} className="min-w-0 flex-1 truncate text-[13px] font-semibold">
          {title}
        </h2>
        {aside && <div className="text-muted-foreground shrink-0 text-xs">{aside}</div>}
      </div>
      {children}
    </section>
  );
}

/** A section that folds away. Its header says what is inside, so it can stay closed. */
export function Collapsible({
  id: sectionId,
  icon,
  title,
  summary,
  open,
  onToggle,
  children,
}: {
  /** For a link or scrollIntoView to find the section. */
  id?: string;
  icon: React.ReactNode;
  title: string;
  summary: React.ReactNode;
  open: boolean;
  onToggle: () => void;
  children: React.ReactNode;
}) {
  const id = React.useId();
  return (
    <section id={sectionId} className="bg-card text-card-foreground shrink-0 scroll-mt-1 overflow-hidden rounded-xl border shadow-sm">
      <button aria-expanded={open} aria-controls={id} onClick={onToggle} className="focus-inset hover:bg-accent/40 flex w-full items-center gap-2.5 px-4 py-2.5 text-left transition-colors">
        <IconTile>{icon}</IconTile>
        <span className="min-w-0 flex-1">
          <span className="block text-[13px] font-semibold">{title}</span>
          <span className="text-muted-foreground block truncate text-xs">{summary}</span>
        </span>
        <ChevronDown className={cn("text-muted-foreground size-3.5 shrink-0 transition-transform", open && "rotate-180")} aria-hidden />
      </button>
      {open && (
        <div id={id} className="enter border-t">
          {children}
        </div>
      )}
    </section>
  );
}
