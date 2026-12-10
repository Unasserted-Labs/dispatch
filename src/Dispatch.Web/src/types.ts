export interface Entity {
  id: string;
  version: number;
}
export interface Contact extends Entity {
  name: string;
  email: string;
  language: string;
  region: string;
  tags: string[];
  genres: string[];
  summary: string;
  relationshipNotes: string;
  sources: string[];
  contactBasis: string;
  basisNote: string;
  suppressed: boolean;
}
export interface ContactGroup extends Entity {
  name: string;
  region: string;
  language: string;
  tags: string[];
  genres: string[];
  contactIds: string[];
}
export interface Campaign extends Entity {
  name: string;
  instructions: string;
  groupId: string;
  subjectTemplate: string;
  bodyTemplate: string;
  audience: string[];
  state: string;
}
export interface Conversation extends Entity {
  contactId: string;
  campaignId: string | null;
  parentThreadId: string | null;
  subject: string;
  updatedAt: string;
}
export interface Letter extends Entity {
  threadId: string;
  direction: string;
  subject: string;
  body: string;
  from: string;
  to: string;
  messageId: string;
  inReplyTo: string | null;
  at: string;
  automatic: boolean;
  simulated: boolean;
}
export interface Draft extends Entity {
  threadId: string;
  contactId: string;
  campaignId: string | null;
  to: string;
  subject: string;
  body: string;
  origin: string;
  state: string;
  contextVersion: number;
  approvedHash: string | null;
  approvedBy: string | null;
  approvedAt: string | null;
  notBefore: string | null;
}
export interface Delivery extends Entity {
  draftId: string;
  draftVersion: number;
  approvedHash: string;
  state: string;
  dueAt: string;
  completedAt: string | null;
  detail: string;
}
export interface InboxItem extends Entity {
  externalId: string;
  messageId: string;
  from: string;
  to: string;
  subject: string;
  body: string;
  inReplyTo: string | null;
  references: string[];
  automatic: boolean;
  simulated: boolean;
  at: string;
  reason: string;
}
export interface ReplyJob extends Entity {
  threadId: string;
  contextVersion: number;
  state: string;
  detail: string;
}
export interface Workspace {
  schemaVersion: number;
  id: string;
  name: string;
  instructions: string;
  revision: number;
  contacts: Contact[];
  groups: ContactGroup[];
  campaigns: Campaign[];
  threads: Conversation[];
  messages: Letter[];
  drafts: Draft[];
  deliveries: Delivery[];
  quarantine: InboxItem[];
  replyJobs: ReplyJob[];
  audit: { at: string; actor: string; action: string; entityId: string }[];
}
export interface WorkspaceHeader {
  id: string;
  name: string;
  revision: number;
}
export interface Grant {
  id: string;
  name: string;
  workspaceId: string;
  canWrite: boolean;
  revoked: boolean;
}
export interface Settings {
  app: {
    aiProvider: "Demo" | "ChatGPT" | "OpenAI";
    model: string;
    mailboxWorkspace: string;
  };
  mail: {
    mode: string;
    from: string;
    receiveEnabled: boolean;
    smtpConfigured: boolean;
    imapConfigured: boolean;
    detail: string;
  };
  chatGpt: {
    connected: boolean;
    email: string | null;
    planEnabled: boolean;
    detail: string;
  };
  aiPaused: string;
  mailStatus: string;
  grants: Grant[];
  apiKeyConfigured: boolean;
}
export type Page =
  | "Inbox"
  | "Approvals"
  | "Contacts"
  | "Groups"
  | "Campaigns"
  | "Outbox"
  | "Settings";
export type DialogState =
  | { kind: "contact"; contact?: Contact }
  | { kind: "group"; group?: ContactGroup }
  | { kind: "campaign" }
  | {
      kind: "draft";
      draft?: Draft;
      contactId?: string;
      thread?: Conversation;
      branch?: boolean;
    }
  | { kind: "release"; drafts: Draft[]; campaign?: Campaign }
  | { kind: "workspace" }
  | { kind: "simulate"; thread?: Conversation }
  | { kind: "grant" };
export type OpenDialog = (dialog: DialogState) => void;

export const eligible = (c: Contact) =>
  !c.suppressed &&
  ["Invited", "OptedIn", "ExistingRelationship"].includes(c.contactBasis);
export const matches = (c: Contact, g: ContactGroup) =>
  (!g.contactIds.length || g.contactIds.includes(c.id)) &&
  (!g.region || g.region.toLowerCase() === c.region.toLowerCase()) &&
  (!g.language || g.language.toLowerCase() === c.language.toLowerCase()) &&
  g.tags.every((t) =>
    c.tags.some((x) => x.toLowerCase() === t.toLowerCase()),
  ) &&
  g.genres.every((t) =>
    c.genres.some((x) => x.toLowerCase() === t.toLowerCase()),
  );
export const splitList = (value: string) => [
  ...new Set(
    value
      .split(",")
      .map((x) => x.trim())
      .filter(Boolean),
  ),
];
export const formatDate = (value: string | null | undefined) =>
  value
    ? new Date(value).toLocaleString(undefined, {
        month: "short",
        day: "numeric",
        hour: "numeric",
        minute: "2-digit",
      })
    : "—";
export const terminal = (state: string) =>
  ["Sent", "Captured", "Sending", "Unknown"].includes(state);
export const labelState = (state: string) =>
  state === "Captured"
    ? "Captured locally"
    : state === "Sent"
      ? "Submitted to SMTP"
      : state;
export const dateInput = (value?: string | null) => {
  if (!value) return "";
  const d = new Date(value);
  return new Date(d.getTime() - d.getTimezoneOffset() * 60000)
    .toISOString()
    .slice(0, 16);
};
