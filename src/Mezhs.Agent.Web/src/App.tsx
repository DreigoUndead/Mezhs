import { useEffect, useMemo, useRef, useState, type FormEvent } from "react";
import { Check, Pencil, Plus, Settings, Trash2, X } from "lucide-react";
import { RequestHistory } from "./RequestHistory";
import {
  apiJson,
  readChatRenameValue,
  apiJsonOrEmpty,
  DraftChatComposer,
  ChatProviderRegistry,
  ChatTranscript,
  ConnectionModelPicker,
  modelActivityLabel,
  useApiAvailability,
  useConversationDraftStore,
  useConversationPending,
  type ChatSurfaceMessage,
  type Connection,
  type ConnectionModel,
} from "@mezhs/web-lib";

type AgentPolicy = {
  id: string;
  name: string;
  connectionId: string;
  defaultModel?: string | null;
  modelInstructions: string;
  snapshot: string;
};

type AgentChat = {
  chatId: string;
  policyId: string;
  originSource: string;
  originReference?: string;
  paused: boolean;
  title?: string;
  connectionId?: string;
  createdAt: string;
  updatedAt: string;
  categoryId?: string | null;
  executionStatus?: string | null;
  executionStatusId?: string | null;
  admissionWaitReason?: "Capacity" | "Spacing" | null;
  admissionMaxParallel?: number | null;
};

type AgentCategory = {
  categoryId: string;
  name: string;
  color: string;
};

type AgentChatMessage = {
  messageId: string;
  chatId: string;
  connectionId: string;
  model?: string | null;
  role: ChatSurfaceMessage["role"];
  origin: string;
  content: string;
  displayContent: string;
  document?: ChatSurfaceMessage["document"];
  data?: unknown;
  commands: ProtocolCommand[];
  completionClaimed: boolean;
  fileIds: string[];
  parentMessageId?: string;
  replayOfMessageId?: string;
  replyMessageId?: string;
  status: ChatSurfaceMessage["status"];
  error?: string;
  activity?: string;
  activityDetail?: string;
  analysis?: string;
  activityAt?: string;
  activityHistory?: ChatSurfaceMessage["activityHistory"];
  createdAt: string;
  startedAt?: string;
  completedAt?: string;
};

type Execution = {
  executionId: string;
  parentExecutionId?: string;
  correlationId: string;
  kind: string;
  commandName?: string;
  triggerMessageId?: string;
  commandIndex?: number;
  chatId?: string;
  policyId: string;
  connectionId: string;
  model?: string | null;
  source: string;
  sourceReference?: string;
  status: string;
  isTerminal: boolean;
  request: string;
  result?: string;
  error?: string;
  exitCode?: number;
  policySnapshot: string;
  createdAt: string;
  startedAt?: string;
  completedAt?: string;
  restartedFromId?: string;
  restartedAsId?: string;
};

type AgentMessageRuntime = {
  messageId: string;
  status: ChatSurfaceMessage["status"];
  activity?: string;
  activityDetail?: string;
  activityAt?: string;
};

type AgentExecutionRuntime = {
  executionId: string;
  kind: string;
  status: string;
  isTerminal: boolean;
  completedAt?: string;
  restartedAsId?: string;
};

type AgentChatRuntime = {
  messageCount: number;
  latestMessageId?: string;
  latestMessageStatus?: ChatSurfaceMessage["status"];
  activeMessage?: AgentMessageRuntime;
  executions: AgentExecutionRuntime[];
  retry?: AgentModelRetry | null;
};

type AgentModelRetry = { executionId: string; messageId: string; pending: boolean; error?: string | null };

type ProtocolCommand = {
  name: string;
  body?: string | null;
  commandIndex?: number | null;
};

type ProtocolView = {
  commands: ProtocolCommand[];
  completionClaimed: boolean;
};

type ProtocolCommandState = ProtocolCommand & {
  execution?: Execution;
};

type CommandResultPayload = {
  command: string;
  executionId?: string;
  succeeded?: boolean;
  exitCode?: number;
  output?: string;
  error?: string;
};

type CommandEvidence = CommandResultPayload & {
  execution?: Execution;
};

const executionEnvelope = /^\[MEŽS AGENT EXECUTION ([^\]]+)]/;
const runtimePollIntervalMs = 1200;
const chatListPollIntervalMs = 5000;

function formatTime(value?: string) {
  if (!value) return "";
  return new Intl.DateTimeFormat(undefined, {
    month: "short",
    day: "numeric",
    hour: "2-digit",
    minute: "2-digit",
  }).format(new Date(value));
}

function elapsedLabel(execution?: Execution) {
  if (!execution?.startedAt || execution.completedAt) return null;
  const seconds = Math.max(0, Math.floor((Date.now() - new Date(execution.startedAt).getTime()) / 1000));
  if (seconds < 60) return `${seconds}s`;
  const minutes = Math.floor(seconds / 60);
  const remainder = seconds % 60;
  return `${minutes}m ${remainder}s`;
}

function shortId(value: string) {
  return value.length <= 14 ? value : `${value.slice(0, 8)}…${value.slice(-5)}`;
}

function displayTitle(chat: AgentChat) {
  return chat.title?.trim() || `Agent ${shortId(chat.chatId)}`;
}

function matchesAgentChat(chat: AgentChat, query: string, category?: AgentCategory, policyName?: string) {
  const normalized = query.trim().toLocaleLowerCase();
  return !normalized || [
    chat.title, chat.policyId, policyName, chat.connectionId,
    chat.originSource, chat.originReference, category?.name,
  ].some((value) => value?.toLocaleLowerCase().includes(normalized));
}

function activityLabel(date: string) {
  const parsed = new Date(date);
  return Number.isNaN(parsed.getTime()) ? "Unknown activity" :
    parsed.toLocaleDateString(undefined, { year: "numeric", month: "short", day: "numeric" });
}

function agentStatus(chat: AgentChat) {
  const state = chat.executionStatus ?? "Unknown";
  return chat.paused && !["Queued", "Running", "Waiting", "CancelRequested"].includes(state)
    ? "Paused" : state;
}

const agentReadStorageKey = "mezhs.agent.read-executions.v1";

function loadReadExecutions(): Record<string, string> {
  try {
    const parsed: unknown = JSON.parse(window.localStorage.getItem(agentReadStorageKey) ?? "{}");
    if (!parsed || typeof parsed !== "object" || Array.isArray(parsed)) return {};
    return Object.fromEntries(Object.entries(parsed).filter(([, id]) => typeof id === "string")) as Record<string, string>;
  } catch {
    // Browser storage may be disabled or contain an old/corrupt value.
    return {};
  }
}

function isUnreadCompletion(chat: AgentChat, readExecutions: Record<string, string>) {
  return agentStatus(chat) === "Completed" && !!chat.executionStatusId &&
    readExecutions[chat.chatId] !== chat.executionStatusId;
}

function AgentStatus({ chat, readExecutions, focusable = false }: {
  chat: AgentChat;
  readExecutions: Record<string, string>;
  focusable?: boolean;
}) {
  const state = agentStatus(chat);
  const unread = isUnreadCompletion(chat, readExecutions);
  const label = (state === "CancelRequested" ? "Stopping" : state) + (unread ? " — unread" : "");
  return (
    <span className={`agent-status agent-status-${state.toLowerCase()}${unread ? " agent-status-unread" : ""}`}
      role="img" aria-label={`Agent status: ${label}`} title={`Agent status: ${label}`}
      tabIndex={focusable ? 0 : undefined}>
      <span className="agent-status-dot" aria-hidden="true" />
      <span className="agent-status-label" aria-hidden="true">{label}</span>
    </span>
  );
}

function statusTone(execution: Execution) {
  if (execution.status === "Completed") return "good";
  if (execution.status === "Failed" || execution.status === "TimedOut" || execution.status === "Dead") return "bad";
  if (execution.status === "Cancelled" || execution.status === "Interrupted" || execution.status === "Killed") return "muted";
  return execution.isTerminal ? "muted" : "active";
}

function originLabel(origin: string) {
  const normalized = origin.trim().toLocaleLowerCase();
  if (!normalized || normalized === "human" || normalized === "manual") return "You";
  if (normalized === "command-result") return "Command result";
  if (normalized === "agent-runtime") return "MEŽS Agent";
  return origin
    .split(/[-_\s]+/)
    .filter(Boolean)
    .map((part) => part[0].toLocaleUpperCase() + part.slice(1))
    .join(" ");
}

function originAvatar(origin: string) {
  const label = originLabel(origin);
  if (label === "You") return "YOU";
  if (label === "MEŽS Agent") return "M";
  if (label === "Command result") return "CMD";
  return label.slice(0, 3).toLocaleUpperCase();
}

function executionFromEnvelope(content: string, executions: Execution[]) {
  const match = content.match(executionEnvelope);
  return match ? executions.find((execution) => execution.executionId === match[1]) : undefined;
}

function toSharedMessage(message: AgentChatMessage, executions: Execution[]): ChatSurfaceMessage {
  let content = message.content;
  if (message.role === "assistant") {
    content = message.document ? message.content : message.displayContent;
  } else if (message.origin === "command-result") {
    content = "";
  } else if (message.origin !== "agent-runtime") {
    content = executionFromEnvelope(message.content, executions)?.request ?? content;
  }

  return {
    messageId: message.messageId,
    connectionId: message.connectionId,
    model: message.model,
    parentMessageId: message.parentMessageId,
    role: message.role,
    origin: message.origin,
    content,
    document: message.document,
    data: message.data,
    status: message.status,
    createdAt: message.createdAt,
    error: message.error,
    activity: message.activity,
    activityDetail: message.activityDetail,
    analysis: message.analysis,
    activityAt: message.activityAt,
    activityHistory: message.activityHistory,
  };
}

function extractJsonArray(content: string): unknown[] | null {
  const marker = "Command results JSON:";
  const markerIndex = content.indexOf(marker);
  if (markerIndex < 0) return null;
  const start = content.indexOf("[", markerIndex + marker.length);
  if (start < 0) return null;

  let depth = 0;
  let inString = false;
  let escaped = false;
  for (let index = start; index < content.length; index++) {
    const character = content[index];
    if (inString) {
      if (escaped) {
        escaped = false;
      } else if (character === "\\") {
        escaped = true;
      } else if (character === '"') {
        inString = false;
      }
      continue;
    }

    if (character === '"') {
      inString = true;
    } else if (character === "[") {
      depth++;
    } else if (character === "]") {
      depth--;
      if (depth === 0) {
        try {
          const parsed = JSON.parse(content.slice(start, index + 1));
          return Array.isArray(parsed) ? parsed : null;
        } catch {
          return null;
        }
      }
    }
  }
  return null;
}

function parseCommandResults(content: string): CommandResultPayload[] {
  const parsed = extractJsonArray(content);
  if (!parsed) return [];

  return parsed.flatMap((value) => {
    if (!value || typeof value !== "object" || Array.isArray(value)) return [];
    const item = value as Record<string, unknown>;
    const command = typeof item.command === "string" ? item.command : "COMMAND";
    return [{
      command,
      executionId: typeof item.executionId === "string" ? item.executionId : undefined,
      succeeded: typeof item.succeeded === "boolean" ? item.succeeded : undefined,
      exitCode: typeof item.exitCode === "number" ? item.exitCode : undefined,
      output: typeof item.output === "string" ? item.output : undefined,
      error: typeof item.error === "string" ? item.error : undefined,
    }];
  });
}

function commandEvidenceForMessage(message: AgentChatMessage, executions: Execution[]): CommandEvidence[] {
  if (message.origin !== "command-result") return [];
  const parsed = parseCommandResults(message.content);
  if (parsed.length === 0) {
    return [{ command: "RESULT", output: message.content }];
  }
  return parsed.map((result) => ({
    ...result,
    execution: result.executionId
      ? executions.find((execution) => execution.executionId === result.executionId)
      : undefined,
  }));
}

function protocolExecutionMap(
  messages: AgentChatMessage[],
  executions: Execution[],
): Map<string, ProtocolCommandState[]> {
  const result = new Map<string, ProtocolCommandState[]>();
  for (const message of messages.filter((candidate) => candidate.role === "assistant")) {
    const states = message.commands.map((command) => ({
      ...command,
      execution: executions.find((candidate) =>
        candidate.triggerMessageId === message.messageId &&
        command.commandIndex != null &&
        candidate.commandIndex === command.commandIndex &&
        candidate.commandName?.toLocaleUpperCase() === command.name.toLocaleUpperCase()),
    }));
    result.set(message.messageId, states);
  }
  return result;
}

function compactPreview(value?: string | null, fallback = "No output") {
  if (!value) return fallback;
  const line = value
    .replace(/\r\n/g, "\n")
    .replace(/\r/g, "\n")
    .split("\n")
    .map((part) => part.trim())
    .find(Boolean);
  if (!line) return fallback;
  return line.length > 150 ? `${line.slice(0, 147)}…` : line;
}

function evidenceStatus(evidence: CommandEvidence) {
  if (evidence.execution) return evidence.execution.status;
  if (evidence.succeeded === false) return "Failed";
  if (evidence.succeeded === true) return "Completed";
  return "Result";
}

function evidenceExitCode(evidence: CommandEvidence) {
  return evidence.execution?.exitCode ?? evidence.exitCode;
}

function evidenceOutput(evidence: CommandEvidence) {
  return evidence.execution?.result ?? evidence.output;
}

function evidenceError(evidence: CommandEvidence) {
  return evidence.execution?.error ?? evidence.error;
}

function evidenceRequest(evidence: CommandEvidence) {
  return evidence.execution?.request;
}

function isStartPolicyPrompt(message: AgentChatMessage) {
  return message.role === "user" &&
    executionEnvelope.test(message.content) &&
    message.content.includes("Agent command protocol:");
}

function policyOrder(id: string) {
  switch (id.toLocaleLowerCase()) {
    case "generic": return 0;
    case "development": return 1;
    case "low": return 0;
    case "mid": return 1;
    case "high": return 2;
    default: return 3;
  }
}

function findActiveUserMessage(messages: AgentChatMessage[]) {
  for (let index = messages.length - 1; index >= 0; index--) {
    const message = messages[index];
    if (message.role === "user" && (message.status === "Queued" || message.status === "Running"))
      return message;
  }
  return undefined;
}

function policyPromptPreview(content: string) {
  const marker = "Policy instructions:";
  const markerIndex = content.indexOf(marker);
  if (markerIndex >= 0) {
    const instruction = content
      .slice(markerIndex + marker.length)
      .replace(/\r\n/g, "\n")
      .split("\n")
      .map((line) => line.trim())
      .find(Boolean);
    if (instruction) return compactPreview(instruction);
  }
  return compactPreview(content, "Initial policy and agent protocol");
}

export default function App() {
  const apiAvailability = useApiAvailability("");
  const apiReady = apiAvailability === "online";
  const [policies, setPolicies] = useState<AgentPolicy[]>([]);
  const [connections, setConnections] = useState<Connection[]>([]);
  const [connectionId, setConnectionId] = useState("");
  const [models, setModels] = useState<ConnectionModel[]>([]);
  const [modelsLoading, setModelsLoading] = useState(false);
  const [modelId, setModelId] = useState("");
  const [modelSpecified, setModelSpecified] = useState(false);
  const [chats, setChats] = useState<AgentChat[]>([]);
  const [readExecutions, setReadExecutions] = useState<Record<string, string>>(loadReadExecutions);
  const [categories, setCategories] = useState<AgentCategory[]>([]);
  const [categoryFilter, setCategoryFilter] = useState("all");
  const [newChatCategoryId, setNewChatCategoryId] = useState("");
  const [newCategoryName, setNewCategoryName] = useState("");
  const [editingCategory, setEditingCategory] = useState<"new" | AgentCategory | null>(null);
  const [savingCategory, setSavingCategory] = useState(false);
  const [search, setSearch] = useState("");
  const [showConversationManager, setShowConversationManager] = useState(false);
  const [managerSearch, setManagerSearch] = useState("");
  const [selectedChatIds, setSelectedChatIds] = useState<Set<string>>(new Set());
  const [deletingChats, setDeletingChats] = useState(false);
  const [chatMenuId, setChatMenuId] = useState<string | null>(null);
  const [chatRenameDraft, setChatRenameDraft] = useState("");
  const [selectedChatId, setSelectedChatId] = useState<string | null>(null);
  const [historyLoadedChatId, setHistoryLoadedChatId] = useState<string | null>(null);
  const [messages, setMessages] = useState<AgentChatMessage[]>([]);
  const [executions, setExecutions] = useState<Execution[]>([]);
  const [creating, setCreating] = useState(false);
  const [policyId, setPolicyId] = useState("");
  const [policyDetailsOpen, setPolicyDetailsOpen] = useState(true);
  const [newChatSequence, setNewChatSequence] = useState(0);
  const [togglingPause, setTogglingPause] = useState(false);
  const [stoppingExecutionId, setStoppingExecutionId] = useState<string | null>(null);
  const [shellActionExecutionId, setShellActionExecutionId] = useState<string | null>(null);
  const [modelRetryState, setModelRetryState] = useState<{ chatId: string; retry: AgentModelRetry } | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const providerRegistry = useRef(new ChatProviderRegistry());
  const messagesRef = useRef<AgentChatMessage[]>([]);
  const executionsRef = useRef<Execution[]>([]);
  const selectedLoadChatRef = useRef<string | null>(null);
  const selectionEpoch = useRef(0);
  const selectedChatIdRef = useRef<string | null>(null);
  const deletedChatIdsRef = useRef(new Set<string>());
  const chatRefreshEpoch = useRef(0);
  const openChatMenuRef = useRef<HTMLDivElement | null>(null);

  const selectedChat = chats.find((chat) => chat.chatId === selectedChatId) ?? null;
  const modelRetry = modelRetryState?.chatId === selectedChatId ? modelRetryState.retry : null;
  const draftKey = selectedChatId && !creating ? `chat:${selectedChatId}` : `new:${newChatSequence}`;
  const draftStore = useConversationDraftStore();
  const { pending: sending, start: startSend, transfer: transferSend, finish: finishSend } = useConversationPending(draftKey);
  const selectedPolicy = policies.find((policy) =>
    policy.id === (selectedChat?.policyId ?? policyId));
  const selectedConnection = connections.find((connection) => connection.id === connectionId);
  const orderedPolicies = useMemo(
    () => [...policies].sort((left, right) =>
      policyOrder(left.id) - policyOrder(right.id) || left.id.localeCompare(right.id)),
    [policies],
  );
  const policyNames = useMemo(
    () => new Map(policies.map((policy) => [policy.id, policy.name])),
    [policies],
  );
  const categoryById = useMemo(
    () => new Map(categories.map((category) => [category.categoryId, category])),
    [categories],
  );
  const selectedGroup = categoryById.get(categoryFilter);
  const filteredChats = useMemo(() => chats
    .filter((chat) => {
      if (categoryFilter === "uncategorized" && chat.categoryId) return false;
      if (categoryFilter !== "all" && categoryFilter !== "uncategorized" &&
        chat.categoryId !== categoryFilter) return false;
      return matchesAgentChat(chat, search, categoryById.get(chat.categoryId ?? ""),
        policyNames.get(chat.policyId));
    })
    .sort((left, right) => Date.parse(right.updatedAt) - Date.parse(left.updatedAt)),
    [chats, categoryFilter, search, categoryById, policyNames],
  );
  const managedChats = useMemo(() => filteredChats.filter((chat) =>
    matchesAgentChat(chat, managerSearch, categoryById.get(chat.categoryId ?? ""),
      policyNames.get(chat.policyId))),
    [filteredChats, managerSearch, categoryById, policyNames],
  );
  const allManagedSelected = managedChats.length > 0 &&
    managedChats.every((chat) => selectedChatIds.has(chat.chatId));
  const activeExecution = executions.find((execution) =>
    execution.kind === "Agent" && !execution.isTerminal);
  const activeShellExecution = executions.find((execution) =>
    execution.kind === "Shell" && !execution.isTerminal);
  const activeMessage = findActiveUserMessage(messages);
  const admissionWaitLabel = selectedChat?.executionStatus === "Waiting"
    ? selectedChat.admissionWaitReason === "Capacity"
      ? selectedChat.admissionMaxParallel && selectedChat.admissionMaxParallel > 0
        ? `Waiting for integration slot (${selectedChat.admissionMaxParallel}/${selectedChat.admissionMaxParallel})…`
        : "Waiting for integration slot…"
      : selectedChat.admissionWaitReason === "Spacing"
        ? "Waiting for integration start interval…"
        : "Waiting for integration admission…"
    : null;
  const agentBusyLabel = activeShellExecution
    ? activeShellExecution.status === "KillRequested"
      ? "Stopping shell command…"
      : `Executing SH command${elapsedLabel(activeShellExecution) ? ` · ${elapsedLabel(activeShellExecution)}` : ""}`
    : modelRetry?.pending ? "Looking up the submitted model reply…"
    : admissionWaitLabel ?? (activeMessage?.activity
      ? modelActivityLabel(activeMessage.activity, activeMessage.activityDetail)
      : activeMessage?.origin === "command-result"
        ? "Continuing after command result…"
        : activeMessage
          ? "Preparing model request…"
          : activeExecution
            ? "Handling model reply or preparing next step…"
            : undefined);
  const sharedMessages = useMemo(
    () => messages.map((message) => toSharedMessage(message, executions)),
    [messages, executions],
  );
  const messageById = useMemo(
    () => new Map(messages.map((message) => [message.messageId, message])),
    [messages],
  );
  const protocolByMessageId = useMemo(() => new Map<string, ProtocolView>(
    messages
      .filter((message) => message.role === "assistant")
      .map((message) => [message.messageId, {
        commands: message.commands,
        completionClaimed: message.completionClaimed,
      }]),
  ), [messages]);
  const protocolCommandsByMessageId = useMemo(
    () => protocolExecutionMap(messages, executions),
    [messages, executions],
  );
  const commandEvidenceByMessageId = useMemo(() => new Map(
    messages
      .filter((message) => message.origin === "command-result")
      .map((message) => [message.messageId, commandEvidenceForMessage(message, executions)]),
  ), [messages, executions]);
  const shellExecutions = useMemo(
    () => executions.filter((execution) => execution.kind === "Shell"),
    [executions],
  );

  useEffect(() => {
    let cancelled = false;
    void Promise.all([
      apiJson<AgentPolicy[]>("", "/v1/policies"),
      apiJson<Connection[]>("", "/v1/connections"),
      apiJson<AgentChat[]>("", "/v1/agent-chats"),
      apiJson<AgentCategory[]>("", "/v1/categories"),
    ])
      .then(([policyValues, connectionValues, chatValues, categoryValues]) => {
        if (cancelled) return;
        providerRegistry.current.configure("", connectionValues);
        setPolicies(policyValues);
        setConnections(connectionValues);
        setChats(chatValues);
        setCategories(categoryValues);
        const preferredPolicy = policyValues.find((policy) => policy.id.toLocaleLowerCase() === "generic") ??
          policyValues[0];
        const preferredConnectionId = preferredPolicy?.connectionId ??
          connectionValues[0]?.id ??
          "";
        const preferredConnection = connectionValues.find((connection) => connection.id === preferredConnectionId);
        setPolicyId(preferredPolicy?.id ?? "");
        setConnectionId(preferredConnectionId);
        setModelId(preferredPolicy?.defaultModel ?? preferredConnection?.defaultModel ?? "");
        setModelSpecified(preferredPolicy?.defaultModel != null);
        setNotice(null);
        if (chatValues.length > 0) {
          selectedChatIdRef.current = chatValues[0].chatId;
          setSelectedChatId(chatValues[0].chatId);
        }
      })
      .catch((error) => {
        if (!cancelled)
          setNotice(error instanceof Error ? error.message : "Could not load MEŽS Agent.");
      });
    return () => { cancelled = true; };
  }, []);

  useEffect(() => () => providerRegistry.current.dispose(), []);

  useEffect(() => {
    try {
      window.localStorage.setItem(agentReadStorageKey, JSON.stringify(readExecutions));
    } catch {
      // Ephemeral state still works when browser storage is unavailable.
    }
  }, [readExecutions]);

  useEffect(() => {
    if (creating || !selectedChatId) return;
    const chat = chats.find((item) => item.chatId === selectedChatId);
    if (chat?.executionStatus !== "Completed" || !chat.executionStatusId) return;
    const id = chat.executionStatusId;
    setReadExecutions((current) =>
      current[selectedChatId] === id ? current : { ...current, [selectedChatId]: id });
  }, [chats, selectedChatId, creating]);

  useEffect(() => {
    if (!chatMenuId) return;
    const dismiss = (event: MouseEvent) => {
      const target = event.target;
      if (!(target instanceof Node) || openChatMenuRef.current?.contains(target)) return;
      // Another chat's toggle opens that menu, rather than immediately closing it.
      if (target instanceof Element && target.closest(".agent-chat-menu-toggle")) return;
      setChatMenuId(null);
    };
    document.addEventListener("click", dismiss);
    return () => document.removeEventListener("click", dismiss);
  }, [chatMenuId]);

useEffect(() => {
  if (!selectedChatId || creating) {
      selectedLoadChatRef.current = null;
      messagesRef.current = [];
      executionsRef.current = [];
      setMessages([]);
      setExecutions([]);
      return;
    }

    const chatId = selectedChatId;
    const controller = new AbortController();
    selectedLoadChatRef.current = chatId;
    void loadSelected(chatId, true, true, controller.signal)
      .finally(() => {
        if (!controller.signal.aborted) setHistoryLoadedChatId(chatId);
        if (selectedLoadChatRef.current === chatId)
          selectedLoadChatRef.current = null;
      });
    return () => {
      controller.abort();
      if (selectedLoadChatRef.current === chatId)
        selectedLoadChatRef.current = null;
    };
  }, [selectedChatId, creating]);

  useEffect(() => {
    let cancelled = false;
    setModels([]);
    if (!selectedConnection) {
      setModelsLoading(false);
      return () => { cancelled = true; };
    }

    setModelsLoading(true);
    void providerRegistry.current.get(selectedConnection.id).getModels()
      .then((available) => {
        if (!cancelled)
          setModels(available);
      })
      .catch((error) => {
        if (!cancelled)
          setNotice(error instanceof Error ? error.message : "Could not load models.");
      })
      .finally(() => {
        if (!cancelled)
          setModelsLoading(false);
      });
    return () => { cancelled = true; };
  }, [selectedConnection]);

  useEffect(() => {
    let cancelled = false;
    let timer: number | undefined;
    const controller = new AbortController();
    let lastChatRefreshAt = Date.now();

    const poll = async () => {
      if (cancelled)
        return;

      try {
        if (apiReady) {
          if (selectedChatId && !creating && selectedLoadChatRef.current !== selectedChatId)
            await refreshRuntime(selectedChatId, controller.signal);

          if (Date.now() - lastChatRefreshAt >= chatListPollIntervalMs) {
            await refreshChats(controller.signal);
            lastChatRefreshAt = Date.now();
          }
        }
      } catch (error) {
        if (!controller.signal.aborted)
          console.error("Agent runtime refresh failed.", error);
      }

      if (cancelled)
        return;
      timer = window.setTimeout(() => void poll(), runtimePollIntervalMs);
    };

    timer = window.setTimeout(() => void poll(), runtimePollIntervalMs);
    return () => {
      cancelled = true;
      controller.abort();
      if (timer !== undefined)
        window.clearTimeout(timer);
    };
  }, [apiReady, selectedChatId, creating]);

  async function refreshChats(signal?: AbortSignal) {
    const epoch = ++chatRefreshEpoch.current;
    try {
      const values = await apiJson<AgentChat[]>("", "/v1/agent-chats", { signal });
      if (signal?.aborted || epoch !== chatRefreshEpoch.current) return;
      const visible = values.filter((chat) => !deletedChatIdsRef.current.has(chat.chatId));
      // Running execution clocks still use the periodic list tick for elapsed labels.
      const refreshElapsed = executionsRef.current.some((execution) => !execution.isTerminal && !!execution.startedAt);
      setChats((current) => !refreshElapsed && JSON.stringify(current) === JSON.stringify(visible) ? current : visible);
      const currentId = selectedChatIdRef.current;
      if (currentId && !visible.some((chat) => chat.chatId === currentId)) {
        deletedChatIdsRef.current.add(currentId);
        ++selectionEpoch.current;
        selectedChatIdRef.current = visible[0]?.chatId ?? null;
        setSelectedChatId(selectedChatIdRef.current);
        setCreating(visible.length === 0);
        messagesRef.current = [];
        executionsRef.current = [];
        setMessages([]);
        setExecutions([]);
      }
    } catch (error) {
      if (signal?.aborted)
        return;
      // Keep the last durable view during transient refresh failures.
    }
  }

  async function loadMessages(chatId: string, syncModel = false, signal?: AbortSignal) {
    const values = await apiJson<AgentChatMessage[]>(
      "",
      `/v1/agent-chats/${encodeURIComponent(chatId)}/messages`,
      { signal },
    );
    if (signal?.aborted || deletedChatIdsRef.current.has(chatId) ||
        selectedChatIdRef.current !== chatId)
      return;
    if (syncModel) {
      const lastUser = [...values].reverse().find((message) => message.role === "user");
      if (lastUser) {
        setConnectionId(lastUser.connectionId);
        setModelId(lastUser.model ?? "");
        setModelSpecified(true);
      }
    }
    messagesRef.current = values;
    setMessages(values);
  }

  async function loadExecutions(chatId: string, signal?: AbortSignal) {
    const values = await apiJson<Execution[]>(
      "",
      `/v1/agent-chats/${encodeURIComponent(chatId)}/executions`,
      { signal },
    );
    if (signal?.aborted || deletedChatIdsRef.current.has(chatId) ||
        selectedChatIdRef.current !== chatId)
      return;
    executionsRef.current = values;
    setExecutions(values);
  }

  async function loadSelected(
    chatId: string,
    reportErrors = true,
    syncModel = false,
    signal?: AbortSignal,
  ) {
    const results = await Promise.allSettled([
      loadMessages(chatId, syncModel, signal),
      loadExecutions(chatId, signal),
    ]);
    if (!reportErrors || signal?.aborted)
      return;

    const failure = results.find((result) => result.status === "rejected");
    if (failure?.status === "rejected")
      setNotice(failure.reason instanceof Error ? failure.reason.message : "Could not fully refresh this agent.");
  }

  async function refreshRuntime(chatId: string, signal?: AbortSignal) {
    const runtime = await apiJson<AgentChatRuntime>(
      "",
      `/v1/agent-chats/${encodeURIComponent(chatId)}/runtime`,
      { signal },
    );
    if (signal?.aborted || deletedChatIdsRef.current.has(chatId) ||
        selectedChatIdRef.current !== chatId)
      return;

    setModelRetryState((current) => {
      const retry = runtime.retry;
      if (!retry) return null;
      if (current?.chatId === chatId && current.retry.executionId === retry.executionId &&
          current.retry.messageId === retry.messageId && current.retry.pending === retry.pending &&
          current.retry.error === retry.error)
        return current;
      return { chatId, retry };
    });

    const currentMessages = messagesRef.current;
    const latestMessage = currentMessages[currentMessages.length - 1];
    const currentActive = findActiveUserMessage(currentMessages);
    const messageStructureChanged =
      runtime.messageCount !== currentMessages.length ||
      (runtime.latestMessageId ?? null) !== (latestMessage?.messageId ?? null) ||
      (runtime.latestMessageStatus ?? null) !== (latestMessage?.status ?? null) ||
      (runtime.activeMessage?.messageId ?? null) !== (currentActive?.messageId ?? null);

    if (messageStructureChanged) {
      await loadMessages(chatId, false, signal);
    } else if (runtime.activeMessage && currentActive) {
      const activity = runtime.activeMessage;
      const activityChanged =
        currentActive.status !== activity.status ||
        (currentActive.activity ?? null) !== (activity.activity ?? null) ||
        (currentActive.activityDetail ?? null) !== (activity.activityDetail ?? null);
      if (activityChanged) {
        const index = currentMessages.findIndex((message) => message.messageId === activity.messageId);
        if (index >= 0) {
          const next = [...currentMessages];
          next[index] = {
            ...currentActive,
            status: activity.status,
            activity: activity.activity,
            activityDetail: activity.activityDetail,
            activityAt: activity.activityAt,
          };
          messagesRef.current = next;
          setMessages(next);
        }
      }
    }

    const currentExecutions = executionsRef.current;
    const byId = new Map(currentExecutions.map((execution) => [execution.executionId, execution]));
    const executionStateChanged =
      runtime.executions.length !== currentExecutions.length ||
      runtime.executions.some((state) => {
        const current = byId.get(state.executionId);
        return !current ||
          current.kind !== state.kind ||
          current.status !== state.status ||
          current.isTerminal !== state.isTerminal ||
          (current.completedAt ?? null) !== (state.completedAt ?? null) ||
          (current.restartedAsId ?? null) !== (state.restartedAsId ?? null);
      });

    if (executionStateChanged) {
      await loadExecutions(chatId, signal);
      if (!messageStructureChanged && !runtime.retry &&
          currentMessages.some((message) => message.status === "Failed" && message.origin === "command-result"))
        await loadMessages(chatId, false, signal);
    }
  }

  function defaultModelFor(targetConnectionId: string) {
    return connections.find((connection) => connection.id === targetConnectionId)?.defaultModel ?? "";
  }

  function selectTargetConnection(targetConnectionId: string) {
    if (!selectedChat && targetConnectionId !== connectionId) ++selectionEpoch.current;
    setConnectionId(targetConnectionId);
    if (selectedChat) {
      const previous = [...messages].reverse().find((message) =>
        message.role === "user" && message.connectionId === targetConnectionId);
      setModelId(previous ? (previous.model ?? "") : defaultModelFor(targetConnectionId));
      setModelSpecified(previous != null);
      return;
    }

    const policyDefault = selectedPolicy?.connectionId === targetConnectionId
      ? selectedPolicy.defaultModel
      : null;
    setModelId(policyDefault ?? defaultModelFor(targetConnectionId));
    setModelSpecified(policyDefault != null);
  }

  function selectPolicy(nextPolicyId: string) {
    if (!selectedChat && nextPolicyId !== policyId) ++selectionEpoch.current;
    const policy = policies.find((candidate) => candidate.id === nextPolicyId);
    setPolicyId(nextPolicyId);
    if (policy) {
      setConnectionId(policy.connectionId);
      setModelId(policy.defaultModel ?? defaultModelFor(policy.connectionId));
      setModelSpecified(policy.defaultModel != null);
    } else {
      setConnectionId("");
      setModelId("");
      setModelSpecified(false);
    }
  }

  function selectModel(value: string) {
    if (!selectedChat && value !== modelId) ++selectionEpoch.current;
    setModelId(value);
    setModelSpecified(true);
  }

  function beginNewChat() {
    ++selectionEpoch.current;
    setHistoryLoadedChatId(null);
    setCreating(true);
    selectedChatIdRef.current = null;
    setSelectedChatId(null);
    setChatMenuId(null);
    setNewChatSequence((current) => current + 1);
    messagesRef.current = [];
    executionsRef.current = [];
    setMessages([]);
    setExecutions([]);
    setNotice(null);
    setPolicyDetailsOpen(true);
    const preferred = policies.find((policy) => policy.id.toLocaleLowerCase() === "generic") ??
      policies[0];
    if (preferred)
      selectPolicy(preferred.id);
  }

  async function submit() {
    const input = draftStore.getDraft(draftKey);
    const effectivePolicyId = selectedChat?.policyId ?? policyId;
    if (!input.trim() || !effectivePolicyId || !connectionId || sending || activeExecution || selectedChat?.paused)
      return;
    const submittedKey = draftKey;
    const requestedCategoryId = selectedChat ? "" : newChatCategoryId;
    const epoch = selectionEpoch.current;
    let pendingKey = submittedKey;
    if (!startSend(pendingKey)) return;
    draftStore.clearDraft(submittedKey, input);
    let accepted = false;
    setNotice(null);
    try {
      const execution = await apiJson<Execution>("", "/v1/executions", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({
          policyId: effectivePolicyId,
          input,
          connectionId,
          ...(selectedChat ? { chatId: selectedChat.chatId } : {}),
          ...(modelSpecified ? { model: modelId } : {}),
        }),
      });
      accepted = true;
      if (selectedChat) {
        if (selectionEpoch.current !== epoch) return;
        const next = [execution, ...executionsRef.current];
        executionsRef.current = next;
        setExecutions(next);
        return;
      }

      const attachedChatId = await waitForAttachedChat(execution.executionId);
      draftStore.moveDraft(submittedKey, `chat:${attachedChatId}`, "");
      transferSend(pendingKey, `chat:${attachedChatId}`);
      pendingKey = `chat:${attachedChatId}`;
      await refreshChats();
      if (selectionEpoch.current !== epoch) return;
      setCreating(false);
      selectedChatIdRef.current = attachedChatId;
      setSelectedChatId(attachedChatId);
      if (requestedCategoryId) {
        try {
          await setChatCategory(attachedChatId, requestedCategoryId);
        } catch (error) {
          setNotice(error instanceof Error ? `Chat created, but group assignment failed: ${error.message}` :
            "Chat created, but group assignment failed.");
        }
      }
    } catch (error) {
      if (!accepted) draftStore.restoreDraft(submittedKey, input);
      if (selectionEpoch.current === epoch) setNotice(error instanceof Error ? error.message : "Agent execution could not be started.");
    } finally {
      finishSend(pendingKey);
    }
  }

  async function waitForAttachedChat(executionId: string) {
    for (let attempt = 0; attempt < 80; attempt++) {
      const execution = await apiJson<Execution>("", `/v1/executions/${encodeURIComponent(executionId)}`);
      if (execution.chatId)
        return execution.chatId;
      if (execution.isTerminal)
        throw new Error(execution.error || `Execution ended as ${execution.status} before a chat was attached.`);
      await new Promise((resolve) => window.setTimeout(resolve, 250));
    }
    throw new Error("The agent execution did not attach a chat in time.");
  }

  async function stopExecution(executionId: string) {
    if (stoppingExecutionId)
      return;
    setStoppingExecutionId(executionId);
    setNotice(null);
    try {
      await apiJson<Execution>("", `/v1/executions/${encodeURIComponent(executionId)}/cancel`, {
        method: "POST",
      });
      if (selectedChatId)
        await loadSelected(selectedChatId);
    } catch (error) {
      setNotice(error instanceof Error ? error.message : "Agent execution could not be stopped.");
    } finally {
      setStoppingExecutionId(null);
    }
  }

  async function retryModelTurn(chatId: string, retry: AgentModelRetry) {
    if (retry.pending || selectedChatIdRef.current !== chatId || !startSend(draftKey))
      return;
    const epoch = selectionEpoch.current;
    setNotice(null);
    try {
      const execution = await apiJson<Execution>(
        "", `/v1/executions/${encodeURIComponent(retry.executionId)}/messages/${encodeURIComponent(retry.messageId)}/retry`,
        { method: "POST" },
      );
      if (selectionEpoch.current !== epoch || selectedChatIdRef.current !== chatId)
        return;
      setModelRetryState({ chatId, retry: { ...retry, pending: true, error: null } });
      const next = executionsRef.current.map((item) => item.executionId === execution.executionId ? execution : item);
      executionsRef.current = next;
      setExecutions(next);
    } catch (error) {
      if (selectionEpoch.current === epoch)
        setNotice(error instanceof Error ? error.message : "The model reply could not be retried.");
    } finally {
      finishSend(draftKey);
    }
  }

  async function shellAction(executionId: string, action: "kill" | "restart") {
    if (shellActionExecutionId)
      return;
    setShellActionExecutionId(executionId);
    setNotice(null);
    try {
      await apiJson<Execution>("", `/v1/executions/${encodeURIComponent(executionId)}/${action}`, {
        method: "POST",
      });
      if (selectedChatId)
        await loadSelected(selectedChatId);
    } catch (error) {
      setNotice(error instanceof Error ? error.message : `Shell execution could not be ${action === "kill" ? "killed" : "restarted"}.`);
    } finally {
      setShellActionExecutionId(null);
    }
  }

  async function togglePause() {
    if (!selectedChat || togglingPause)
      return;
    setTogglingPause(true);
    setNotice(null);
    try {
      const updated = await apiJson<AgentChat>("", `/v1/agent-chats/${encodeURIComponent(selectedChat.chatId)}`,
        {
          method: "PATCH",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({ paused: !selectedChat.paused }),
        },
      );
      setChats((current) => current.map((chat) =>
        chat.chatId === updated.chatId ? updated : chat));
      await loadSelected(updated.chatId);
    } catch (error) {
      setNotice(error instanceof Error ? error.message : "Agent state could not be changed.");
    } finally {
      setTogglingPause(false);
    }
  }

  function selectChat(chatId: string) {
    ++selectionEpoch.current;
    selectedChatIdRef.current = chatId;
    setChatMenuId(null);
    setHistoryLoadedChatId(null);
    setCreating(false);
    setSelectedChatId(chatId);
    messagesRef.current = [];
    executionsRef.current = [];
    setMessages([]);
    setExecutions([]);
    setNotice(null);
  }


  function selectCategoryFilter(value: string) {
    setCategoryFilter(value);
    setNewChatCategoryId(value === "all" || value === "uncategorized" ? "" : value);
  }

  function beginCategoryEdit() {
    setNewCategoryName(selectedGroup?.name ?? "");
    setEditingCategory(selectedGroup ?? "new");
  }

  async function saveCategory(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const name = newCategoryName.trim();
    if (!editingCategory || !name || savingCategory) return;
    setSavingCategory(true);
    try {
      if (editingCategory === "new") {
        const category = await apiJson<AgentCategory>("", "/v1/categories", {
          method: "POST", headers: { "Content-Type": "application/json" },
          body: JSON.stringify({ name }),
        });
        setCategories((current) => [...current, category]);
      } else {
        const category = await apiJson<AgentCategory>("",
          `/v1/categories/${encodeURIComponent(editingCategory.categoryId)}`, {
            method: "PUT", headers: { "Content-Type": "application/json" },
            body: JSON.stringify({ name }),
          });
        setCategories((current) => current.map((item) =>
          item.categoryId === category.categoryId ? category : item));
      }
      setEditingCategory(null);
      setNewCategoryName("");
    } catch (error) {
      setNotice(error instanceof Error ? error.message : "Could not save group.");
    } finally {
      setSavingCategory(false);
    }
  }

  async function deleteCategory(category: AgentCategory) {
    try {
      await apiJsonOrEmpty("", `/v1/categories/${encodeURIComponent(category.categoryId)}`, {
        method: "DELETE",
      });
      setCategories((current) => current.filter((item) => item.categoryId !== category.categoryId));
      setChats((current) => current.map((chat) =>
        chat.categoryId === category.categoryId ? { ...chat, categoryId: null } : chat));
      if (categoryFilter === category.categoryId) setCategoryFilter("all");
      if (newChatCategoryId === category.categoryId) setNewChatCategoryId("");
    } catch (error) {
      setNotice(error instanceof Error ? error.message : "Could not delete group.");
    }
  }

  async function setChatCategory(chatId: string, categoryId: string) {
    const updated = await apiJson<{ categoryId?: string | null }>("",
      `/v1/chats/${encodeURIComponent(chatId)}`, {
        method: "PATCH",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ categoryId: categoryId || null }),
      });
    setChats((current) => current.map((chat) =>
      chat.chatId === chatId ? { ...chat, categoryId: updated.categoryId ?? null } : chat));
  }

  async function renameChat(chat: AgentChat, value: string) {
    const title = value.trim();
    if (!title || title === displayTitle(chat)) return;
    try {
      await apiJson("", `/v1/chats/${encodeURIComponent(chat.chatId)}`, {
        method: "PATCH",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ title }),
      });
      setChats((current) => current.map((item) =>
        item.chatId === chat.chatId ? { ...item, title } : item));
    } catch (error) {
      setNotice(error instanceof Error ? error.message : "Could not rename agent.");
    }
  }

  async function assignCategory(chatId: string, categoryId: string) {
    try {
      await setChatCategory(chatId, categoryId);
      setChatMenuId(null);
    } catch (error) {
      setNotice(error instanceof Error ? error.message : "Could not assign group.");
    }
  }

  function openConversationManager() {
    setManagerSearch("");
    setSelectedChatIds(new Set());
    setChatMenuId(null);
    setShowConversationManager(true);
  }

  function toggleManagedChat(id: string) {
    setSelectedChatIds((current) => {
      const next = new Set(current);
      if (next.has(id)) next.delete(id); else next.add(id);
      return next;
    });
  }

  function toggleAllManagedChats() {
    setSelectedChatIds((current) => {
      const next = new Set(current);
      for (const chat of managedChats) {
        if (allManagedSelected) next.delete(chat.chatId);
        else next.add(chat.chatId);
      }
      return next;
    });
  }

  async function deleteConversations(targets: AgentChat[]) {
    const ids = [...new Set(targets.map((chat) => chat.chatId))];
    if (ids.length === 0 || deletingChats) return;
    setDeletingChats(true);
    setNotice(null);
    try {
      if (ids.length === 1)
        await apiJsonOrEmpty("", `/v1/chats/${encodeURIComponent(ids[0])}`, { method: "DELETE" });
      else
        await apiJson<{ deletedChatIds: string[] }>("", "/v1/chats", {
          method: "DELETE",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({ chatIds: ids }),
        });
      // Delayed list and transcript requests cannot restore a deleted conversation.
      ++chatRefreshEpoch.current;
      const deleted = new Set(ids);
      ids.forEach((id) => deletedChatIdsRef.current.add(id));
      const remaining = chats.filter((chat) => !deleted.has(chat.chatId));
      setChats(remaining);
      setSelectedChatIds((current) => new Set([...current].filter((id) => !deleted.has(id))));
      setChatMenuId(null);
      const activeId = selectedChatIdRef.current;
      if (activeId && deleted.has(activeId)) {
        if (remaining.length > 0) selectChat(remaining[0].chatId);
        else beginNewChat();
      }
      setNotice(`${ids.length} conversation${ids.length === 1 ? "" : "s"} deleted.`);
      await refreshChats();
    } catch (error) {
      setNotice(error instanceof Error ? error.message : "Could not delete conversations.");
    } finally {
      setDeletingChats(false);
    }
  }

  const composerDisabled = sending || !!activeExecution || !!selectedChat?.paused;
  const composerPlaceholder = selectedChat?.paused
    ? "Resume this agent to continue"
    : activeExecution
      ? "Agent execution is running"
      : creating
        ? "Describe the task for this agent"
        : "Continue this agent";

  return (
    <div className="agent-shell">
      {showConversationManager && (
        <div className="agent-modal-backdrop" onClick={() => setShowConversationManager(false)}>
          <section className="agent-conversation-manager" role="dialog" aria-modal="true"
            aria-labelledby="agent-manager-title" aria-describedby="agent-manager-summary"
            onClick={(event) => event.stopPropagation()}
            onKeyDown={(event) => { if (event.key === "Escape") setShowConversationManager(false); }}>
            <header>
              <div>
                <h2 id="agent-manager-title">Manage agents</h2>
                <p id="agent-manager-summary">{managedChats.length} of {filteredChats.length} shown · {chats.length} total agents</p>
              </div>
            </header>
            <label className="agent-manager-search">Filter displayed conversations
              <input type="search" name="agent-manager-search" autoComplete="off"
                value={managerSearch} autoFocus
                onChange={(event) => setManagerSearch(event.target.value)}
                placeholder="Title, policy, connection, origin, group" />
            </label>
            <div className="agent-manager-select-all">
              <label><input type="checkbox" checked={allManagedSelected}
                onChange={toggleAllManagedChats} disabled={managedChats.length === 0 || deletingChats} />
                Select all shown</label>
              <span>{managedChats.filter((chat) => selectedChatIds.has(chat.chatId)).length} selected</span>
            </div>
            {notice && <p className="agent-manager-notice" role="alert">{notice}</p>}
            <div className="agent-manager-list">
              {managedChats.map((chat) => (
                <div className="agent-manager-row" key={chat.chatId}>
                  <label>
                    <input type="checkbox" disabled={deletingChats}
                      checked={selectedChatIds.has(chat.chatId)}
                      onChange={() => toggleManagedChat(chat.chatId)} />
                    <span className="agent-manager-chat-copy">
                      <strong title={displayTitle(chat)}>{displayTitle(chat)}</strong>
                      <small>{activityLabel(chat.updatedAt)} · {categoryById.get(chat.categoryId ?? "")?.name ?? "Uncategorized"}</small>
                    </span>
                  </label>
                  <button type="button" className="agent-manager-delete" disabled={deletingChats}
                    aria-label={`Delete ${displayTitle(chat)}`}
                    onClick={() => void deleteConversations([chat])}>Delete</button>
                </div>
              ))}
              {managedChats.length === 0 && <p>No agents match the current filters.</p>}
            </div>
            <footer>
              <button type="button" disabled={deletingChats ||
                  !managedChats.some((chat) => selectedChatIds.has(chat.chatId))}
                onClick={() => void deleteConversations(
                  managedChats.filter((chat) => selectedChatIds.has(chat.chatId)))}>
                Delete selected</button>
              <button type="button" disabled={deletingChats || managedChats.length === 0}
                onClick={() => void deleteConversations(managedChats)}>Delete all shown</button>
              <button type="button" onClick={() => setShowConversationManager(false)}>Close</button>
            </footer>
          </section>
        </div>
      )}
      <aside className="agent-sidebar">
        <div className="agent-brand-row">
          <div className="agent-brand-mark">M</div>
          <div><strong>MEŽS Agent</strong><span>Policy-controlled chats</span></div>
          <span className={`health-dot ${apiReady ? "online" : ""}`} title={apiReady ? "MEŽS Agent API online" : "MEŽS Agent API unavailable"} />
        </div>

        <div className="agent-group-filter">
          {editingCategory ? (
            <form className="agent-group-editor" onSubmit={(event) => void saveCategory(event)}>
              <input autoFocus name="group-name" autoComplete="off" value={newCategoryName}
                aria-label={editingCategory === "new" ? "New group name" : "Rename group"}
                placeholder={editingCategory === "new" ? "New group name" : "Group name"}
                onChange={(event) => setNewCategoryName(event.target.value)}
                onKeyDown={(event) => { if (event.key === "Escape" && !savingCategory) setEditingCategory(null); }}
                disabled={savingCategory} />
              <button type="submit" aria-label="Save group" title="Save group"
                disabled={!newCategoryName.trim() || savingCategory}>
                <Check aria-hidden="true" size={17} strokeWidth={2} />
              </button>
              <button type="button" aria-label="Cancel editing group" title="Cancel"
                disabled={savingCategory} onClick={() => setEditingCategory(null)}>
                <X aria-hidden="true" size={17} strokeWidth={2} />
              </button>
            </form>
          ) : (
            <>
              <select id="agent-category-filter" aria-label="Filter agents by group"
                value={categoryFilter} onChange={(event) => selectCategoryFilter(event.target.value)}>
                <option value="all">All groups ({chats.length})</option>
                {categories.map((category) => (
                  <option key={category.categoryId} value={category.categoryId}>
                    {category.name} ({chats.filter((chat) => chat.categoryId === category.categoryId).length})
                  </option>
                ))}
                <option value="uncategorized">
                  Uncategorized ({chats.filter((chat) => !chat.categoryId).length})
                </option>
              </select>
              <button type="button"
                aria-label={selectedGroup ? `Rename group ${selectedGroup.name}` : "Create group"}
                title={selectedGroup ? "Rename group" : "Create group"}
                onClick={beginCategoryEdit}>
                {selectedGroup
                  ? <Pencil aria-hidden="true" size={17} strokeWidth={1.8} />
                  : <Plus aria-hidden="true" size={18} strokeWidth={2} />}
              </button>
              <button type="button" disabled={!selectedGroup}
                aria-label={selectedGroup ? `Delete group ${selectedGroup.name}` : "Delete group"}
                title={selectedGroup ? "Delete group" : "Select a group to delete"}
                onClick={() => { if (selectedGroup) void deleteCategory(selectedGroup); }}>
                <Trash2 aria-hidden="true" size={17} strokeWidth={1.8} />
              </button>
            </>
          )}
        </div>

        <div className="agent-sidebar-tools">
          <input type="search" name="agent-chat-search" autoComplete="off"
            aria-label="Search agents" placeholder="Search agents"
            value={search} onChange={(event) => setSearch(event.target.value)} />
          <button type="button" className="agent-sidebar-new" aria-label="New agent"
            title="New agent" onClick={beginNewChat}>
            <Plus aria-hidden="true" size={18} strokeWidth={2} />
          </button>
          <button type="button" aria-label="Manage agents" title="Manage agents"
            onClick={openConversationManager}>
            <Settings aria-hidden="true" size={18} strokeWidth={1.8} />
          </button>
        </div>
        <span className="section-label">Agents · {filteredChats.length} of {chats.length}</span>
        <nav className="agent-chat-list" aria-label="Agents">
          {filteredChats.map((chat) => (
            <div className="agent-chat-entry" key={chat.chatId}
              ref={chatMenuId === chat.chatId ? openChatMenuRef : null}
              onBlur={(event) => {
                if (chatMenuId === chat.chatId && !event.currentTarget.contains(event.relatedTarget))
                  setChatMenuId((current) => current === chat.chatId ? null : current);
              }}
              onKeyDown={(event) => {
                if (event.key === "Escape" && chatMenuId === chat.chatId) {
                  event.stopPropagation();
                  setChatMenuId(null);
                }
              }}>
              <button type="button"
                className={`agent-chat-row ${selectedChatId === chat.chatId && !creating ? "selected" : ""}`}
                onClick={() => selectChat(chat.chatId)}>
                <span className="agent-chat-title">{displayTitle(chat)}</span>
                <span className="agent-chat-meta">
                  <span className="agent-chat-context"><AgentStatus chat={chat} readExecutions={readExecutions} /> · {policyNames.get(chat.policyId) ?? chat.policyId} · {chat.originSource}</span>
                  <time dateTime={chat.updatedAt} title={new Date(chat.updatedAt).toLocaleString()}>
                    {activityLabel(chat.updatedAt)}
                  </time>
                </span>
                {chat.paused && <i>paused</i>}
              </button>
              <button type="button" className="agent-chat-menu-toggle"
                aria-label={`Options for ${displayTitle(chat)}`}
                aria-expanded={chatMenuId === chat.chatId}
                onClick={() => {
                  if (chatMenuId === chat.chatId) setChatMenuId(null);
                  else {
                    setChatRenameDraft(displayTitle(chat));
                    setChatMenuId(chat.chatId);
                  }
                }}>⋯</button>
              {chatMenuId === chat.chatId && (
                <div className="agent-chat-menu">
                  <input className="agent-chat-menu-title" type="text" autoFocus
                    aria-label={`Rename ${displayTitle(chat)}`} title="Rename agent"
                    value={chatRenameDraft}
                    onChange={(event) => setChatRenameDraft(readChatRenameValue(event.currentTarget))}
                    onBlur={(event) => { void renameChat(chat, event.currentTarget.value); }}
                    onKeyDown={(event) => {
                      if (event.key === "Enter") {
                        event.preventDefault();
                        event.currentTarget.blur();
                      }
                    }} />
                  <select className="agent-chat-menu-group" value={chat.categoryId ?? ""}
                    aria-label={`Group for ${displayTitle(chat)}`}
                    onChange={(event) => void assignCategory(chat.chatId, event.target.value)}>
                    <option value="">Uncategorized</option>
                    {categories.map((category) => (
                      <option key={category.categoryId} value={category.categoryId}>{category.name}</option>
                    ))}
                  </select>
                  <button type="button" className="agent-chat-menu-delete"
                    disabled={deletingChats}
                    onClick={() => void deleteConversations([chat])}>Delete</button>
                </div>
              )}
            </div>
          ))}
          {filteredChats.length === 0 &&
            <p className="agent-empty-sidebar">{chats.length === 0 ? "No agents yet." : "No matching agents."}</p>}
        </nav>

        <div className="agent-sidebar-footer">
          <span className={`status-pill ${apiReady ? "ready" : "offline"}`}>
            {apiReady ? "API ready" : "API offline"}
          </span>
        </div>
      </aside>

      <main className="agent-main-panel">
        {creating || !selectedChat ? (
          <>
            <header className="agent-header">
              <div>
                <span className="eyebrow">Manual execution</span>
                <h1>New agent</h1>
              </div>
            </header>

            <DraftChatComposer
              draftStore={draftStore}
              draftKey={draftKey}
              onSubmit={submit}
              placeholder={composerPlaceholder}
              disabled={!policyId || !connectionId}
              busy={sending}
              notice={notice}
              onDismissNotice={() => setNotice(null)}
              topContent={selectedPolicy ? (
                <details
                  className="agent-policy-overview"
                  open={policyDetailsOpen}
                  onToggle={(event) => setPolicyDetailsOpen(event.currentTarget.open)}
                >
                  <summary>
                    <span>
                      <strong>{selectedPolicy.name}</strong>
                      <small>
                        {selectedPolicy.connectionId} · {selectedPolicy.defaultModel || "Integration default"}
                      </small>
                    </span>
                    <span>{policyDetailsOpen ? "Hide details" : "Show details"}</span>
                  </summary>
                  {selectedPolicy.modelInstructions && <pre>{selectedPolicy.modelInstructions}</pre>}
                </details>
              ) : undefined}
              sideControls={(
                <div className="agent-composer-settings">
                  <label className="target-picker-field" htmlFor="agent-policy">
                    <span>Policy</span>
                    <select
                      id="agent-policy"
                      value={policyId}
                      onChange={(event) => selectPolicy(event.target.value)}
                      disabled={sending}
                    >
                      {orderedPolicies.map((policy) => (
                        <option key={policy.id} value={policy.id}>{policy.name}</option>
                      ))}
                    </select>
                  </label>
                  <ConnectionModelPicker
                    className="agent-target-picker agent-target-picker-composer"
                    connections={connections}
                    connectionId={connectionId}
                    models={models}
                    modelId={modelId}
                    onConnectionChange={selectTargetConnection}
                    onModelChange={selectModel}
                    connectionLabel="Integration"
                    modelLabel="Model / effort"
                    connectionDisabled={sending}
                    modelDisabled={sending}
                    modelsLoading={modelsLoading}
                  />
                </div>
              )}
              disclaimer="Agent actions are governed by the selected policy and recorded in execution history."
            />
          </>
        ) : (
          <>
            <header className="agent-header">
              <div>
                <span className="eyebrow">{selectedChat.originSource} · {selectedPolicy?.name ?? selectedChat.policyId}</span>
                <h1>{displayTitle(selectedChat)}</h1>
                <div className="agent-header-meta">
                  <AgentStatus chat={selectedChat} readExecutions={readExecutions} focusable />
                  <span>{selectedChat.connectionId || selectedPolicy?.connectionId || "connection unavailable"}</span>
                  <span>·</span>
                  <span>{shortId(selectedChat.chatId)}</span>
                  {activeShellExecution && (
                    <span className="agent-active-command">
                      SH {activeShellExecution.status === "KillRequested" ? "stopping" : activeShellExecution.status.toLocaleLowerCase()} {elapsedLabel(activeShellExecution) ?? ""}
                    </span>
                  )}
                </div>
              </div>
              <div className="agent-header-actions">
                <a
                  className="agent-secondary agent-download"
                  href={`/v1/agent-chats/${encodeURIComponent(selectedChat.chatId)}/debug-log`}
                  download
                >Download log</a>
                {activeExecution && activeExecution.status !== "CancelRequested" && (
                  <button
                    type="button"
                    className="agent-danger"
                    onClick={() => void stopExecution(activeExecution.executionId)}
                    disabled={!!stoppingExecutionId}
                  >
                    {stoppingExecutionId === activeExecution.executionId ? "Stopping…" : "Stop"}
                  </button>
                )}
                <button
                  type="button"
                  className={selectedChat.paused ? "agent-primary" : "agent-secondary"}
                  onClick={() => void togglePause()}
                  disabled={togglingPause}
                >
                  {togglingPause ? "Updating…" : selectedChat.paused ? "Resume" : "Pause"}
                </button>
              </div>
            </header>

            {selectedChat.paused && <div className="agent-paused-banner">This agent is paused. New executions are blocked until it is resumed.</div>}

            <ChatTranscript
              messages={sharedMessages}
              revisionItems={executions}
              historyReady={historyLoadedChatId === selectedChat.chatId}
              busy={!!activeExecution}
              busyLabel={agentBusyLabel}
              autoScroll
              autoScrollResetKey={selectedChat.chatId}
              emptyState={<div className="agent-empty-chat">No conversation messages yet.</div>}
              getAuthorLabel={(message) => message.role === "assistant" ? "Agent" : originLabel(message.origin)}
              getAvatarLabel={(message) => message.role === "assistant" ? "M" : originAvatar(message.origin)}
              getErrorRetry={(message) => modelRetry?.messageId === message.messageId
                ? () => void retryModelTurn(selectedChat.chatId, modelRetry) : undefined}
              replayDisabled={sending || !!activeExecution || !!modelRetry?.pending || selectedChat.paused}
              renderMessageFooter={(message) => {
                const rawMessage = messageById.get(message.messageId);
                const protocol = protocolByMessageId.get(message.messageId);
                const commandStates = protocolCommandsByMessageId.get(message.messageId) ?? [];
                const evidence = commandEvidenceByMessageId.get(message.messageId) ?? [];
                const startPrompt = rawMessage && isStartPolicyPrompt(rawMessage)
                  ? rawMessage.content
                  : null;
                const hasProtocol = !!protocol &&
                  (protocol.commands.length > 0 || protocol.completionClaimed);
                if (!startPrompt && evidence.length === 0 && !hasProtocol) return null;

                return (
                  <>
                    {startPrompt && (
                      <details className="agent-start-prompt">
                        <summary>
                          <div><strong>Start policy prompt</strong><span>{selectedChat.policyId}</span></div>
                          <code>{policyPromptPreview(startPrompt)}</code>
                        </summary>
                        <div className="agent-start-prompt-body">
                          <span>Exact prompt sent to the model for the first agent turn</span>
                          <pre>{startPrompt}</pre>
                        </div>
                      </details>
                    )}

                    {evidence.length > 0 && (
                      <div className="agent-command-results">
                        {evidence.map((result, index) => {
                          const output = evidenceOutput(result);
                          const error = evidenceError(result);
                          const request = evidenceRequest(result);
                          const status = evidenceStatus(result);
                          const exitCode = evidenceExitCode(result);
                          return (
                            <details className="agent-command-evidence agent-command-result" key={`${result.executionId ?? result.command}-${index}`}>
                              <summary>
                                <div className="agent-command-result-heading">
                                  <strong>{result.command}</strong>
                                  <span>{status}</span>
                                  {exitCode !== undefined && <span>exit {exitCode}</span>}
                                </div>
                                <code>{compactPreview(output || error || request)}</code>
                              </summary>
                              <div className="agent-command-result-body">
                                {result.executionId && (
                                  <div className="agent-command-result-meta">
                                    <span>execution</span><code>{result.executionId}</code>
                                  </div>
                                )}
                                {request && (
                                  <section>
                                    <span>Command</span>
                                    <pre>{request}</pre>
                                  </section>
                                )}
                                {output && (
                                  <section>
                                    <span>Output</span>
                                    <pre>{output}</pre>
                                  </section>
                                )}
                                {error && (
                                  <section className="agent-command-result-error">
                                    <span>Error</span>
                                    <pre>{error}</pre>
                                  </section>
                                )}
                                {!request && !output && !error && <p>No command evidence was returned.</p>}
                              </div>
                            </details>
                          );
                        })}
                      </div>
                    )}

                    {hasProtocol && protocol && (
                      <div className="agent-protocol-events">
                        {commandStates.map((command, index) => {
                          const execution = command.execution;
                          const status = execution?.status ?? (activeExecution ? "Pending" : "Not executed");
                          return (
                            <details className="agent-protocol-card agent-command-evidence agent-command-request" key={`${command.name}-${index}`}>
                              <summary>
                                <div className="agent-command-request-heading">
                                  <strong>{command.name}</strong>
                                  <span className={execution ? `agent-execution-status ${statusTone(execution)}` : "agent-execution-status muted"}>
                                    {status}
                                  </span>
                                  {execution?.exitCode !== undefined && <span>exit {execution.exitCode}</span>}
                                  {execution && !execution.isTerminal && elapsedLabel(execution) && <span>{elapsedLabel(execution)}</span>}
                                </div>
                                <code>{compactPreview(command.body, "Agent command requested")}</code>
                              </summary>
                              <div className="agent-command-request-body">
                                {command.body && <pre>{command.body}</pre>}
                                {execution && (
                                  <div className="agent-command-request-meta">
                                    <span>execution</span><code>{execution.executionId}</code>
                                  </div>
                                )}
                                {execution?.restartedFromId && (
                                  <div className="agent-command-request-meta">
                                    <span>restarted from</span><code>{execution.restartedFromId}</code>
                                  </div>
                                )}
                                {execution?.restartedAsId && (
                                  <div className="agent-command-request-meta">
                                    <span>restarted as</span><code>{execution.restartedAsId}</code>
                                  </div>
                                )}
                                {execution?.result && (
                                  <section>
                                    <span>Latest result</span>
                                    <pre>{execution.result}</pre>
                                  </section>
                                )}
                                {execution?.error && (
                                  <section className="agent-command-result-error">
                                    <span>Error</span>
                                    <pre>{execution.error}</pre>
                                  </section>
                                )}
                                {execution?.kind === "Shell" && (
                                  <div className="agent-header-actions">
                                    {!execution.isTerminal && execution.status !== "KillRequested" && (
                                      <button
                                        type="button"
                                        className="agent-danger agent-command-stop"
                                        onClick={() => void shellAction(execution.executionId, "kill")}
                                        disabled={!!shellActionExecutionId}
                                      >
                                        {shellActionExecutionId === execution.executionId ? "Updating…" : "Kill shell"}
                                      </button>
                                    )}
                                    <button
                                      type="button"
                                      className="agent-secondary"
                                      onClick={() => void shellAction(execution.executionId, "restart")}
                                      disabled={!!shellActionExecutionId}
                                    >
                                      {shellActionExecutionId === execution.executionId ? "Updating…" : "Restart shell"}
                                    </button>
                                  </div>
                                )}
                                <small>Execution evidence and result are retained in Executor history.</small>
                              </div>
                            </details>
                          );
                        })}
                        {protocol.completionClaimed && (
                          <div className="agent-protocol-card agent-done-card">
                            <div><strong>DONE</strong><span>Completion claimed</span></div>
                          </div>
                        )}
                      </div>
                    )}
                  </>
                );
              }}
            />

            <DraftChatComposer
              draftStore={draftStore}
              draftKey={draftKey}
              onSubmit={submit}
              placeholder={composerPlaceholder}
              disabled={composerDisabled}
              busy={sending}
              notice={notice ?? modelRetry?.error}
              onDismissNotice={() => setNotice(null)}
              sideControls={(
                <div className="agent-composer-settings">
                  <div className="target-picker-field">
                    <span>Policy</span>
                    <div className="agent-policy-readonly" title="Policy is fixed after the chat starts">
                      <span>{selectedPolicy?.name ?? selectedChat.policyId}</span>
                      <svg viewBox="0 0 20 20" aria-hidden="true">
                        <rect x="5.5" y="9" width="9" height="7" rx="1.5" />
                        <path d="M7.5 9V6.8a2.5 2.5 0 0 1 5 0V9" />
                      </svg>
                    </div>
                  </div>
                  <ConnectionModelPicker
                    className="agent-target-picker agent-target-picker-composer"
                    connections={connections}
                    connectionId={connectionId}
                    models={models}
                    modelId={modelId}
                    onConnectionChange={selectTargetConnection}
                    onModelChange={selectModel}
                    connectionLabel="Integration"
                    modelLabel="Model / effort"
                    connectionDisabled={sending || !!activeExecution}
                    modelDisabled={sending || !!activeExecution}
                    modelsLoading={modelsLoading}
                  />
                </div>
              )}
              disclaimer="Agent actions are governed by policy and recorded in execution history."
            />

            <details className="agent-execution-details">
              <summary>Execution history {shellExecutions.length > 0 && <span>{shellExecutions.length} shell</span>}</summary>
              <div className="agent-execution-list">
                {executions.map((execution) => (
                  <article className="agent-execution-row" key={execution.executionId}>
                    <div className="agent-execution-topline">
                      <strong>{execution.commandName ?? execution.kind}</strong>
                      <span className={`agent-execution-status ${statusTone(execution)}`}>{execution.status}</span>
                      {execution.exitCode !== undefined && <span>exit {execution.exitCode}</span>}
                      {!execution.isTerminal && elapsedLabel(execution) && <span>{elapsedLabel(execution)}</span>}
                      <time>{formatTime(execution.createdAt)}</time>
                    </div>
                    {execution.kind === "Shell" ? <pre className="agent-command-code">{execution.request}</pre> : <code>{execution.request}</code>}
                    {execution.restartedFromId && <small>restarted from {execution.restartedFromId}</small>}
                    {execution.restartedAsId && <small>restarted as {execution.restartedAsId}</small>}
                    {execution.result && <pre>{execution.result}</pre>}
                    {execution.error && <pre className="agent-error-output">{execution.error}</pre>}
                    {execution.kind === "Shell" && (
                      <div className="agent-header-actions">
                        {!execution.isTerminal && execution.status !== "KillRequested" && (
                          <button
                            type="button"
                            className="agent-danger"
                            onClick={() => void shellAction(execution.executionId, "kill")}
                            disabled={!!shellActionExecutionId}
                          >Kill</button>
                        )}
                        <button
                          type="button"
                          className="agent-secondary"
                          onClick={() => void shellAction(execution.executionId, "restart")}
                          disabled={!!shellActionExecutionId}
                        >Restart</button>
                      </div>
                    )}
                  </article>
                ))}
                {executions.length === 0 && <p>No execution records yet.</p>}
              </div>
            </details>
            <RequestHistory key={selectedChat.chatId} chatId={selectedChat.chatId} connectionId={connectionId} />
          </>
        )}
      </main>
    </div>
  );
}

