import { createContext, useContext } from "react";
import type { Page, Settings, Workspace, WorkspaceHeader } from "./types";
export interface AppContextValue {
  workspace: Workspace;
  settings: Settings;
  workspaces: WorkspaceHeader[];
  busy: boolean;
  run: <T>(task: () => Promise<T>, success?: string) => Promise<T | undefined>;
  mutate: <T>(
    operation: string,
    input?: unknown,
    success?: string,
  ) => Promise<T | undefined>;
  refresh: () => Promise<void>;
  selectWorkspace: (id: string) => void;
  selectedCampaignId: string;
  selectCampaign: (id: string) => void;
  selectedFolderId: string | null;
  selectFolder: (id: string | null) => void;
  navigate: (page: Page) => void;
}
export const AppContext = createContext<AppContextValue | null>(null);
export function useApp() {
  const value = useContext(AppContext);
  if (!value) throw new Error("App context is unavailable.");
  return value;
}
