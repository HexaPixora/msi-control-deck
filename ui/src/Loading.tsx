import { Gauge } from "lucide-react";
import { Card } from "@/components/ui";
import { cn } from "@/lib/utils";

function Bone({ className }: { className?: string }) {
  return <div className={cn("skeleton", className)} />;
}

/** Shown over the panel until the first answer from the agent, then fades out. Never held open on a timer. */
export function Splash({ done }: { done: boolean }) {
  return (
    <div className="splash" data-done={done} aria-hidden={done} role="status" aria-label="Starting Control Deck">
      <div className="splash-mark">
        <Gauge className="size-5" />
      </div>
      <div className="text-sm font-semibold">Control Deck</div>
    </div>
  );
}

/** Same outline as the temperature and memory cards, so nothing jumps when the numbers arrive. */
export function StatusSkeleton({ sensors, memory }: { sensors: boolean; memory: boolean }) {
  return (
    <div className="space-y-2" aria-hidden>
      {sensors && (
        <>
          <div className="grid grid-cols-3 gap-2">
            {[0, 1, 2].map((i) => (
              <Card key={i} className="space-y-2 px-3 py-2.5">
                <Bone className="h-3 w-10" />
                <Bone className="h-5 w-14" />
              </Card>
            ))}
          </div>
          <div className="flex gap-2">
            <Bone className="h-6 w-40" />
            <Bone className="h-6 w-16" />
            <Bone className="h-6 w-24" />
          </div>
        </>
      )}
      {memory && (
        <Card className="space-y-2.5 px-3 py-3">
          <div className="flex justify-between">
            <Bone className="h-3 w-14" />
            <Bone className="h-3 w-28" />
          </div>
          <Bone className="h-1.5 w-full" />
          <div className="flex justify-between">
            <Bone className="h-2.5 w-32" />
            <Bone className="h-2.5 w-16" />
          </div>
        </Card>
      )}
    </div>
  );
}

export function ListSkeleton({ rows = 6 }: { rows?: number }) {
  return (
    <>
      {Array.from({ length: rows }, (_, i) => (
        <li key={i} className="flex items-center gap-3 border-b px-3 py-2.5 last:border-b-0" aria-hidden>
          <Bone className="size-7 shrink-0" />
          <div className="min-w-0 flex-1 space-y-1.5">
            <Bone className="h-3" />
            <Bone className="h-2.5 w-2/3" />
          </div>
          <Bone className="h-3 w-12 shrink-0" />
        </li>
      ))}
    </>
  );
}
