import { useEffect, useState } from "react";
import { request } from "@/lib/bridge";
import { cn } from "@/lib/utils";

const iconCache = new Map<string, Promise<string | null>>();

/** A program's own icon, or a letter tile while it loads or when it has none. */
export function AppIcon({ path, name, className }: { path: string | null; name: string; className?: string }) {
  const [src, setSrc] = useState<string | null>(null);

  useEffect(() => {
    if (!path) return;
    let alive = true;
    if (!iconCache.has(path)) {
      iconCache.set(path, request<string | null>("icon", path).catch(() => null));
    }
    void iconCache.get(path)!.then((value) => alive && setSrc(value));
    return () => {
      alive = false;
    };
  }, [path]);

  return <IconOrLetter src={src} name={name} className={className} />;
}

export function IconOrLetter({ src, name, className }: { src: string | null; name: string; className?: string }) {
  return src ? (
    <img src={src} alt="" className={cn("size-7 shrink-0 rounded-md", className)} />
  ) : (
    <div className={cn("bg-secondary text-muted-foreground flex size-7 shrink-0 items-center justify-center rounded-md text-xs font-semibold", className)}>
      {name.charAt(0).toUpperCase()}
    </div>
  );
}
