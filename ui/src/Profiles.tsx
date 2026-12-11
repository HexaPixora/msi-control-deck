import { Trash2 } from "lucide-react";
import { useState } from "react";
import { Button, Card, Input, SectionTitle, Segmented } from "@/components/ui";
import { builtInProfiles, coolingOptions, cpuOptions, describe, modeOptions, type Cooling, type CpuLimit, type ModeArg, type Profile } from "@/lib/profiles";

const maxCustom = 6;

/** Lists the profiles and lets the user add or remove their own. Built-in ones cannot be removed. */
export function ProfilesEditor({ profiles, onChange }: { profiles: Profile[]; onChange: (profiles: Profile[]) => void }) {
  const [name, setName] = useState("");
  const [mode, setMode] = useState<ModeArg>("balanced");
  const [cooling, setCooling] = useState<Cooling>("auto");
  const [cpu, setCpu] = useState<CpuLimit>("99");

  const trimmed = name.trim();
  const taken = [...builtInProfiles, ...profiles].some((p) => p.name.toLowerCase() === trimmed.toLowerCase());
  const problem = profiles.length >= maxCustom ? `You can keep up to ${maxCustom} of your own profiles.` : taken ? "A profile with that name already exists." : null;

  const add = () => {
    onChange([...profiles, { id: `custom-${Date.now().toString(36)}`, name: trimmed, mode, cooling, cpu }]);
    setName("");
  };

  return (
    <section>
      <SectionTitle>Profiles</SectionTitle>
      <Card>
        {[...builtInProfiles, ...profiles].map((profile) => {
          const own = profiles.includes(profile);
          return (
            <div key={profile.id} className="flex items-center gap-3 border-b px-3 py-2">
              <div className="min-w-0 flex-1">
                <div className="truncate font-medium">{profile.name}</div>
                <div className="text-muted-foreground mt-0.5 text-[11px]">{describe(profile)}</div>
              </div>
              {own ? (
                <Button aria-label={`Remove ${profile.name}`} title="Remove" className="hover:text-destructive size-7 px-0" onClick={() => onChange(profiles.filter((p) => p !== profile))}>
                  <Trash2 className="size-3.5" />
                </Button>
              ) : (
                <span className="text-muted-foreground text-[11px]">Built in</span>
              )}
            </div>
          );
        })}
        <div className="space-y-2 px-3 py-2.5">
          <div className="font-medium">New profile</div>
          <Input aria-label="Profile name" placeholder="Name, for example Gaming" maxLength={18} value={name} onChange={(e) => setName(e.target.value)} />
          <Segmented label="New profile: performance" value={mode} onChange={setMode} options={modeOptions} />
          <Segmented label="New profile: cooling" value={cooling} onChange={setCooling} options={coolingOptions} />
          <Segmented label="New profile: CPU" value={cpu} onChange={setCpu} options={cpuOptions} />
          <div className="flex items-center gap-2">
            <Button variant="outline" className="h-7 px-2.5" disabled={!trimmed || problem !== null} onClick={add}>
              Add profile
            </Button>
            {trimmed && problem && <span className="text-warn text-[11px]">{problem}</span>}
          </div>
        </div>
      </Card>
    </section>
  );
}
