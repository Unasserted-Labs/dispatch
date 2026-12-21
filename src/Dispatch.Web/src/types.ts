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
  evidenceHold: boolean;
  routeHold?: boolean;
  suppressed: boolean;
  addressStatus: "Unverified" | "Verified" | "Invalid";
  submissionPreference: "Unknown" | "OpenToPitches" | "OptInOnly" | "NoPitches";
  outreachAuthorization: "Unreviewed" | "Approved" | "Declined";
  reviewEvidence: EvidenceReference[];
  reviewNote: string;
  submissionRestrictions: string;
  reviewedAt: string | null;
  reviewedBy: string | null;
  suppressionReason: string;
  policyVersion: number;
}
export interface EvidenceReference {
  url: string;
  note: string;
}
export interface ContactReviewProposal extends Entity {
  contactId: string;
  contactVersion: number;
  email: string;
  addressStatus: Contact["addressStatus"];
  submissionPreference: Contact["submissionPreference"];
  evidence: EvidenceReference[];
  summary: string;
  submissionRestrictions: string;
  status: "Pending" | "Accepted" | "Rejected" | "Superseded";
  proposedBy: string;
  proposedAt: string;
  reviewedBy: string | null;
  reviewedAt: string | null;
}
export interface ContactFilterCriteria {
  query: string;
  tagsAll: string[];
  tagsAny: string[];
  tagsNone: string[];
  genres: string[];
  regions: string[];
  languages: string[];
  addressStatuses: string[];
  submissionPreferences: string[];
  outreachAuthorizations: string[];
  contactIds: string[];
  suppressed: boolean | null;
}
export interface SavedFilter extends Entity, ContactFilterCriteria {
  name: string;
}
export interface CampaignFolder extends Entity {
  name: string;
  parentId?: string | null;
}
export interface CampaignStatus {
  id: string;
  name: string;
  state: string;
  recipients: number;
  drafts: Record<string, number>;
  inboundReplies: number;
  deliveries: Delivery[];
  contactIds: string[];
  members: {
    contactId: string;
    name: string;
    email: string;
    draftIds: string[];
    blockers: string[];
    nextSteps: string[];
    warnings?: string[];
  }[];
  blockers: { code: string; count: number; message: string }[];
  transport?: { mode: string; sender: string; liveSendingEnabled: boolean };
  nextSteps: string[];
  canEditMembership: boolean;
}
export interface Product extends Entity {
  name: string;
  storeUrl: string;
  languages: string[];
  facts: string;
  assets: string[];
  approved: boolean;
}
export interface CreatorChannel extends Entity {
  contactId: string;
  platform: string;
  url: string;
  language: string;
}
export interface ContentSample extends Entity {
  channelId: string;
  url: string;
  title: string;
  views: number;
  publishedAt: string;
}
export interface Coverage extends Entity {
  campaignId: string;
  contactId: string;
  title: string;
  url: string;
  views: number;
  verified: boolean;
}
export interface Attribution extends Entity {
  campaignId: string;
  day: string;
  wishlists: number;
}
export interface Campaign extends Entity {
  selectionGrantId?: string | null;
  productId?: string | null;
  name: string;
  instructions: string;
  contactIds: string[];
  folderId?: string | null;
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
  intent: string;
  needsDecision: boolean;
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
  reservationId?: string | null;
  productId?: string | null;
  productVersion?: number | null;
  contentId?: string | null;
  locale: string;
  summary: string;
  threadId: string;
  contactId: string;
  campaignId: string | null;
  to: string;
  subject: string;
  body: string;
  origin: string;
  state: string;
  contextVersion: number;
  needsReapproval?: boolean;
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
  direction: "Inbound" | "Outbound";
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
  suggestedName?: string | null;
  suggestedInstructions?: string | null;
  suggestedBy?: string | null;
  selectionHistory: {
    campaignId: string;
    contactId: string;
    choice: string;
    actor: string;
    reason: string;
    evidence: string[];
    at: string;
  }[];
  contactRoutes: {
    version: number;
    contactId: string;
    destination: string;
    kind: string;
    source: string;
    status: string;
    notes: string;
  }[];
  mailPolicies: import("./Release").Policy[];
  id: string;
  name: string;
  instructions: string;
  revision: number;
  contacts: Contact[];
  contactReviewProposals: ContactReviewProposal[];
  savedFilters: SavedFilter[];
  folders: CampaignFolder[];
  products: Product[];
  creatorChannels: CreatorChannel[];
  contentSamples: ContentSample[];
  coverage: Coverage[];
  attributionImports: Attribution[];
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
  revision: string;
  passwordConfigured: boolean;
  localMail: boolean;
  localKey: boolean;
  mailbox: {
    from: string;
    displayName: string;
    username: string;
    smtpHost: string;
    smtpPort: number;
    imapHost: string;
    imapPort: number;
    sentFolder: string;
    implicitTls: boolean;
    appendSent: boolean;
    pollSeconds: number;
    historyCount: number;
    replayLimit: number;
    receiveEnabled: boolean;
    liveSending: boolean;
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
  | "Overview"
  | "Activity"
  | "Inbox"
  | "Approvals"
  | "Products"
  | "Analytics"
  | "Contacts"
  | "Campaigns"
  | "Outbox"
  | "Settings";
export type DialogState =
  | { kind: "contact"; contact?: Contact }
  | { kind: "campaign"; contactIds?: string[]; draftIds?: string[] }
  | { kind: "reviewContacts"; contactIds: string[] }
  | {
      kind: "addToCampaign";
      contactIds: string[];
      draftIds?: string[];
      campaignId?: string;
    }
  | {
      kind: "saveFilter";
      filter?: SavedFilter;
      criteria?: ContactFilterCriteria;
    }
  | {
      kind: "draft";
      draft?: Draft;
      contactId?: string;
      campaignId?: string;
      thread?: Conversation;
      newConversation?: boolean;
      branch?: boolean;
    }
  | { kind: "release"; drafts: Draft[]; campaign?: Campaign }
  | { kind: "workspace" }
  | { kind: "simulate"; thread?: Conversation }
  | { kind: "grant" };
export type OpenDialog = (dialog: DialogState) => void;

export const eligible = (c: Contact) =>
  !!c.email &&
  !c.evidenceHold &&
  !c.routeHold &&
  !c.suppressed &&
  c.addressStatus !== "Invalid" &&
  c.outreachAuthorization === "Approved" &&
  c.submissionPreference !== "NoPitches" &&
  (c.submissionPreference !== "OptInOnly" || c.contactBasis === "OptedIn");
export const contactReviewLabel = (c: Contact) =>
  c.routeHold
    ? "Email route on hold"
    : c.suppressed
      ? "Suppressed"
      : c.addressStatus === "Invalid"
        ? "Invalid address"
        : c.submissionPreference === "NoPitches"
          ? "No pitches"
          : c.outreachAuthorization === "Declined"
            ? "Not authorized"
            : eligible(c)
              ? "Authorized"
              : "Needs review";
export const emptyFilter = (): ContactFilterCriteria => ({
  query: "",
  tagsAll: [],
  tagsAny: [],
  tagsNone: [],
  genres: [],
  regions: [],
  languages: [],
  addressStatuses: [],
  submissionPreferences: [],
  outreachAuthorizations: [],
  contactIds: [],
  suppressed: null,
});
export function contactFilterCriteria(
  input?: Partial<ContactFilterCriteria>,
): ContactFilterCriteria {
  const defaults = emptyFilter();
  return Object.fromEntries(
    Object.entries(defaults).map(([key, value]) => [
      key,
      input?.[key as keyof ContactFilterCriteria] ?? value,
    ]),
  ) as unknown as ContactFilterCriteria;
}
export const filterMatches = (c: Contact, f: ContactFilterCriteria) => {
  const same = (a: string, b: string) => a.toLowerCase() === b.toLowerCase();
  const has = (items: string[], value: string) =>
    items.some((item) => same(item, value));
  return (
    (!f.query ||
      [
        c.name,
        c.email,
        c.region,
        c.language,
        c.summary,
        c.relationshipNotes,
        ...c.tags,
        ...c.genres,
      ]
        .join(" ")
        .toLowerCase()
        .includes(f.query.toLowerCase())) &&
    f.tagsAll.every((t) => has(c.tags, t)) &&
    (!f.tagsAny.length || f.tagsAny.some((t) => has(c.tags, t))) &&
    !f.tagsNone.some((t) => has(c.tags, t)) &&
    f.genres.every((t) => has(c.genres, t)) &&
    (!f.regions.length || has(f.regions, c.region)) &&
    (!f.languages.length || has(f.languages, c.language)) &&
    (!f.addressStatuses.length ||
      f.addressStatuses.includes(c.addressStatus)) &&
    (!f.submissionPreferences.length ||
      f.submissionPreferences.includes(c.submissionPreference)) &&
    (!f.outreachAuthorizations.length ||
      f.outreachAuthorizations.includes(c.outreachAuthorization)) &&
    (f.suppressed === null || f.suppressed === c.suppressed) &&
    (!f.contactIds?.length || f.contactIds.includes(c.id))
  );
};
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
