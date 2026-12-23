import { OSIcon } from "./icons/os";

function isHarmony(name: string) {
  return /^(?:openharmony|harmony\s*os|ohos)$/i.test(name?.trim());
}

export function osVersionLabel(name: string, version: string) {
  if (!isHarmony(name)) return version;
  return version.match(/(?:^|\s)(\d+(?:\.\d+){2,3})(?=\s|\(|$)/)?.[1] ?? version;
}

export function osLabel(name: string, version?: string) {
  const label = isHarmony(name) ? "HarmonyOS" : name || "Unknown";
  return version ? `${label} ${osVersionLabel(name, version)}` : label;
}

type Props = {
  name: string;
};

export function OS(props: Props) {
  return (
    <span className="flex items-center space-x-2" title={props.name}>
      <OSIcon name={props.name} className="h-5 w-5" />
      <span>{osLabel(props.name)}</span>
    </span>
  );
}
