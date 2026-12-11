import { Gauge } from "lucide-react";
import { Card } from "@/components/ui";
import { cn } from "@/lib/utils";

function Bone({ className }: { className?: string }) {
  return <div className={cn("skeleton", className)} />;
}

/** Shown over the window until the first answer from the agent, then fades out. Never held open on a timer. */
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

/** The outline of a page, so it does not sit empty until the numbers arrive. */
export function StatusSkeleton() {
  return (
    <div className="flex flex-col gap-3" aria-hidden>
      <div className="grid grid-cols-[minmax(0,1fr)_328px] xl:grid-cols-[minmax(0,1fr)_360px] gap-3">
        <Card className="space-y-4 p-4">
          <div className="grid grid-cols-4 gap-4">
            {[0, 1, 2, 3].map((i) => (
              <Bone key={i} className="h-10" />
            ))}
          </div>
          <Bone className="h-[230px]" />
        </Card>
        <Card className="space-y-5 p-4">
          {[0, 1, 2, 3].map((i) => (
            <div key={i} className="space-y-2">
              <Bone className="h-3 w-24" />
              <Bone className="h-8" />
            </div>
          ))}
        </Card>
      </div>
      <div className="grid grid-cols-3 gap-3">
        {[0, 1, 2].map((i) => (
          <Card key={i} className="space-y-3 p-4">
            <Bone className="h-3 w-20" />
            <Bone className="h-5 w-32" />
            <Bone className="h-1.5" />
          </Card>
        ))}
      </div>
    </div>
  );
}

export function ListSkeleton({ rows = 6 }: { rows?: number }) {
  return (
    <>
      {Array.from({ length: rows }, (_, i) => (
        <li key={i} className="flex items-center gap-3 border-b px-4 py-2.5 last:border-b-0" aria-hidden>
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
