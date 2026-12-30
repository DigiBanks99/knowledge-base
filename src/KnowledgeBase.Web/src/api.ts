// Calls to the knowledge base API. All calls are same-origin; the sign-in cookie travels with them.
//
// The types come from api.generated.ts, which `pnpm run generate:api` generates from the API's OpenAPI document
// (src/KnowledgeBase.Agent/openapi.json, written by the API's build). Never write an API type by hand here: a
// response or event the API changes should fail the type check, not the page at runtime.

import type {
  AgentRunTriggerKind,
  AskQuestionEventType,
  AskQuestionRequest,
  ConversationMessage,
  ConversationStreamEvent,
  DenyListState,
  Effort,
  FindingState,
  LogLevel,
  ModelProvider,
  ResultMark,
  SubjectKind,
  paths,
} from './api.generated'

export type {
  AgentProviderSetting,
  AgentRun,
  AuthorGuidance,
  ChangeEvent,
  Conversation,
  ConversationMessage,
  DenyListEntry,
  DenyListState,
  Effort,
  FetchedPage,
  JudgedResult,
  LogEntry,
  LogLevel,
  ModelProvider,
  NoteState,
  ResultMark,
  ReviewFinding,
  StatusSignalState,
  StreamChangesEventType,
  SubjectKind,
  TopicState,
  TopicSummary,
  WikiNode,
} from './api.generated'

type Method = 'get' | 'post' | 'put' | 'delete'

/** The paths that answer to `M`. */
type PathOf<M extends Method> = { [P in keyof paths]: paths[P][M] extends undefined ? never : P }[keyof paths]

type Operation<P extends keyof paths, M extends Method> = NonNullable<paths[P][M]>

/** What a successful call answers with: the JSON of its 200 or 201 response, or nothing (202, 204). */
type Answer<O> = O extends { responses: { 200: { content: { 'application/json': infer T } } } }
  ? T
  : O extends { responses: { 201: { content: { 'application/json': infer T } } } }
    ? T
    : void

/** The path parameters, query and body an operation takes, each required only when the operation requires it. */
type Options<O> = (O extends { parameters: { path: infer Path } } ? { path: Path } : unknown) &
  (O extends { parameters: { query: infer Query } }
    ? { query: Query }
    : O extends { parameters: { query?: infer Query } }
      ? [NonNullable<Query>] extends [never]
        ? unknown
        : { query?: Query }
      : unknown) &
  (O extends { requestBody: { content: { 'application/json': infer Body } } } ? { body: Body } : unknown)

type Arguments<O> = object extends Options<O> ? [options?: Options<O>] : [options: Options<O>]

interface RequestOptions {
  path?: Record<string, string>
  query?: Record<string, string | number | boolean | null | undefined>
  body?: unknown
}

export class ApiError extends Error {
  readonly status: number

  constructor(status: number, message: string) {
    super(message)
    this.status = status
  }
}

/** Sends the user to sign in, returning them to the current page afterwards. */
export function signIn(): void {
  const returnUrl = encodeURIComponent(window.location.pathname + window.location.search)
  window.location.assign(`/auth/login?returnUrl=${returnUrl}`)
}

/** Fills a path's `{parameters}` and appends the query parameters that have a value. */
function url(template: string, { path, query }: RequestOptions): string {
  const filled = template.replace(/\{(\w+)\}/g, (_, name: string) => encodeURIComponent(path?.[name] ?? ''))
  const search = new URLSearchParams()
  for (const [name, value] of Object.entries(query ?? {})) {
    if (value !== undefined && value !== null && value !== '') search.set(name, String(value))
  }
  const queryString = search.toString()
  return queryString ? `${filled}?${queryString}` : filled
}

async function request<M extends Method, P extends PathOf<M>>(
  method: M,
  path: P,
  ...[options]: Arguments<Operation<P, M>>
): Promise<Answer<Operation<P, M>>> {
  const { body } = (options ?? {}) as RequestOptions
  const response = await fetch(url(path, (options ?? {}) as RequestOptions), {
    method: method.toUpperCase(),
    body: body === undefined ? undefined : JSON.stringify(body),
    headers: {
      // Marks the request as coming from this app; the API rejects state-changing requests without it (CSRF).
      'X-Requested-With': 'knowledgebase',
      ...(body === undefined ? {} : { 'Content-Type': 'application/json' }),
    },
  })

  if (response.status === 401) {
    signIn()
    throw new ApiError(401, 'Signing in…')
  }

  if (!response.ok) {
    let message = response.statusText
    try {
      const problem = await response.json()
      message = problem.detail ?? problem.title ?? message
    } catch {
      // Not a problem-details body.
    }
    throw new ApiError(response.status, message)
  }

  return response.status === 204 || response.status === 202
    ? (undefined as Answer<Operation<P, M>>)
    : ((await response.json()) as Answer<Operation<P, M>>)
}

const get = <P extends PathOf<'get'>>(path: P, ...options: Arguments<Operation<P, 'get'>>) =>
  request('get', path, ...options)
const post = <P extends PathOf<'post'>>(path: P, ...options: Arguments<Operation<P, 'post'>>) =>
  request('post', path, ...options)
const put = <P extends PathOf<'put'>>(path: P, ...options: Arguments<Operation<P, 'put'>>) =>
  request('put', path, ...options)
const del = <P extends PathOf<'delete'>>(path: P, ...options: Arguments<Operation<P, 'delete'>>) =>
  request('delete', path, ...options)

export const api = {
  me: () => get('/api/me'),

  notes: () => get('/api/notes'),
  note: (name: string) => get('/api/notes/{name}', { path: { name } }),
  captureNote: (content: string) => post('/api/notes', { body: { content } }),
  retryNote: (name: string) => post('/api/notes/{name}/retry', { path: { name } }),

  runs: (
    filter: { agent?: string; triggerKind?: AgentRunTriggerKind; trigger?: string; topic?: string; limit?: number } = {},
  ) => get('/api/runs', { query: filter }),

  findings: (state: FindingState) => get('/api/review', { query: { state } }),
  reports: () => get('/api/review/reports'),
  requestReview: () => post('/api/review', { body: { reviewDate: new Date().toISOString() } }),

  wikiTree: () => get('/api/wiki/tree'),
  wikiPage: (path: string) => get('/api/wiki/page', { query: { path } }),

  status: () => get('/api/status'),

  logs: (filter: { level?: LogLevel; area?: string; search?: string; limit?: number } = {}) =>
    get('/api/logs', { query: filter }),

  agentProviders: () => get('/api/agents/providers'),
  setAgentProvider: (agent: string, provider: ModelProvider) =>
    put('/api/agents/providers', { body: { agent, provider } }),
  setAgentEffort: (agent: string, effort: Effort) => put('/api/agents/effort', { body: { agent, effort } }),

  denyList: () => get('/api/research/deny-list'),
  setDenyListState: (name: string, state: DenyListState) =>
    put('/api/research/deny-list/state', { body: { name, state } }),
  addDenyListEntry: (name: string, kind: SubjectKind, state: DenyListState) =>
    post('/api/research/deny-list', { body: { name, kind, state } }),
  topics: () => get('/api/research/topics'),
  setTopicMuted: (slug: string, muted: boolean) =>
    put('/api/research/topics/{slug}/muted', { path: { slug }, body: { muted } }),
  researchNow: (slug: string) => post('/api/research/topics/{slug}/research', { path: { slug } }),
  clarifyTopic: (slug: string, answer: string) =>
    post('/api/research/topics/{slug}/clarify', { path: { slug }, body: { answer } }),
  rejectTopic: (slug: string, reason: string | null) =>
    post('/api/research/topics/{slug}/reject', { path: { slug }, body: { reason } }),
  approveTopic: (slug: string) => post('/api/research/topics/{slug}/approve', { path: { slug } }),
  recurateTopic: (slug: string) => post('/api/research/topics/{slug}/recurate', { path: { slug } }),
  editTopicCuration: (slug: string, brief: string, queries: string[]) =>
    put('/api/research/topics/{slug}/curation', { path: { slug }, body: { brief, queries } }),
  topicResults: (slug: string) => get('/api/research/topics/{slug}/results', { path: { slug } }),
  judgedResults: (slug: string) => get('/api/research/topics/{slug}/judged', { path: { slug } }),
  markResult: (slug: string, searchedAt: string, url: string, mark: ResultMark | null) =>
    put('/api/research/topics/{slug}/results/mark', { path: { slug }, body: { searchedAt, url, mark } }),
  researchQuality: () => get('/api/research/quality'),
  topicRuns: (slug: string, page: number) =>
    get('/api/research/topics/{slug}/runs', { path: { slug }, query: { page } }),

  conversations: () => get('/api/conversations'),
  conversation: (id: string) => get('/api/conversations/{id}', { path: { id } }),
  createConversation: () => post('/api/conversations'),
  deleteConversation: (id: string) => del('/api/conversations/{id}', { path: { id } }),
}

export interface AskHandlers {
  onDelta: (text: string) => void
  onDone: (message: ConversationMessage) => void
  onError: (message: string) => void
}

/**
 * Asks the Librarian a question and streams the answer. The endpoint is a POST that answers with server-sent
 * events, which EventSource cannot send, so the stream is read and parsed directly.
 */
export async function ask(conversationId: string, text: string, handlers: AskHandlers, signal: AbortSignal) {
  const response = await fetch(url('/api/conversations/{id}/messages', { path: { id: conversationId } }), {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', 'X-Requested-With': 'knowledgebase' },
    body: JSON.stringify({ text } satisfies AskQuestionRequest),
    signal,
  })

  if (response.status === 401) {
    signIn()
    return
  }
  if (!response.ok || !response.body) {
    let message = response.statusText
    try {
      message = (await response.json()).detail ?? message
    } catch {
      // Not a problem-details body.
    }
    handlers.onError(message)
    return
  }

  // One handler per event the API sends; a new event type fails the type check until it is handled here.
  const handle: Record<AskQuestionEventType, (payload: ConversationStreamEvent) => void> = {
    delta: (payload) => handlers.onDelta(payload.text ?? ''),
    done: (payload) => {
      if (payload.message) handlers.onDone(payload.message)
    },
    error: (payload) => handlers.onError(payload.error ?? 'The Librarian could not answer.'),
  }

  const reader = response.body.pipeThrough(new TextDecoderStream()).getReader()
  let buffer = ''
  for (;;) {
    const { value, done } = await reader.read()
    if (done) break
    buffer += value

    let boundary: number
    while ((boundary = buffer.indexOf('\n\n')) >= 0) {
      const block = buffer.slice(0, boundary)
      buffer = buffer.slice(boundary + 2)

      let event = 'message'
      const data: string[] = []
      for (const line of block.split('\n')) {
        if (line.startsWith('event:')) event = line.slice(6).trim()
        else if (line.startsWith('data:')) data.push(line.slice(5).trimStart())
      }
      if (data.length === 0 || !(event in handle)) continue

      handle[event as AskQuestionEventType](JSON.parse(data.join('\n')) as ConversationStreamEvent)
    }
  }
}
