/** `associative` competes and fades; `authoritative` never fades, and is always returned whole. */
export type Grade = 'associative' | 'authoritative'

export interface MemoryWrite {
  /** Whose memory this is. Nothing is ever read, linked or superseded across two of them. */
  taskKey: string
  /** A division inside the task, such as a topic or a conversation. */
  scope: string
  /**
   * The words. The same words in the same scope are one entry, and writing them again refreshes it. Once it has ended, or when
   * the write speaks of another time than it held, they are a new entry, which holds from now unless it says otherwise.
   */
  content: string
  /** Which happening these words are, such as the id of a message. Words with one stand beside the same words without it. */
  occurrence?: string
  /** What a recall shows of the entry. The start of the content when left out. */
  headline?: string
  /** `associative` when left out. */
  grade?: Grade
  /** Yours to read back: who said it, when, where. Replaced whole when given again. */
  metadata?: Record<string, string>
  /** When it began to hold in the world, which need not be when it was written. */
  validFrom?: Date
  /** When it stopped holding. */
  validTo?: Date
  /** The entries this one replaces. They end where it starts, and stay readable as history. */
  supersedes?: number[]
  /** What this entry has to do with others, as the writer knows it. */
  links?: MemoryLink[]
}

export interface MemoryLink {
  to: number
  /** Reads from the entry to its target, such as `reminds-of`, `disputes` or `amends`. It ends neither of them. */
  kind: string
  symmetric?: boolean
}

export interface WriteResult {
  id: number
  /** Whether it can be found by meaning. False without an `embedder`, or when it failed: `reindex` makes up for it. */
  embedded: boolean
  /** Whether the model said what it is about, be it nothing. False without `ask`, or when it failed: writing it again asks again. */
  annotated: boolean
}

/**
 * How an entry's memory is read.
 *
 * `lookup` finds and changes nothing. `wander` finds, then follows every tie from what it found. Without a lens, a recall
 * also brings what is tied to what it found, and what it returns is remembered better for having been used.
 */
export type Lens = 'lookup' | 'wander'

/** `current` reads what holds now, a date what held then, `history` everything. */
export type Reading = 'current' | 'history' | Date

/** How much of an entry to return beside its headline: nothing, the passage that matched, or all of it. */
export type Detail = 'headline' | 'matching' | 'full'

export interface MemoryQuery {
  taskKey: string
  /**
   * Where to look: every scope of the task when left out. What is found may be tied to an entry of another scope, which then
   * comes as well; only `lens: 'lookup'` stays inside.
   */
  scope?: string
  /** What was used or written last when left out. */
  query?: string
  /** 10 when left out. */
  limit?: number
  /** `headline` when left out: a recall is a cheap index, and `expand` opens an entry. */
  detail?: Detail
  /** The longest passage `matching` returns: 400 characters when left out. */
  passageLength?: number
  /** Leaves out what does not fit in so many characters, though never the first entry or an authoritative one. */
  charBudget?: number
  /** `current` when left out. */
  validity?: Reading
  lens?: Lens
}

export interface ExpandOptions {
  /** How many ties away to go: 1 when left out, 2 at most. */
  hops?: number
  detail?: 'headline' | 'full'
  charBudget?: number
  validity?: Reading
  lens?: Lens
  /** Follow these kinds of tie only. */
  kinds?: string[]
  /** Find nothing when the entry belongs to another task. */
  taskKey?: string
}

/** When a fact held. An entry whose writer stated none of this has no validity, and always holds. */
export interface Validity {
  from?: Date
  /** The first instant it no longer held. */
  end?: Date
  supersededBy?: number
  endedReason?: string
}

/** The way that led to an entry nothing in the query named. */
export interface Reach {
  steps: number
  /** The entry the way began at. */
  origin: number
  /** The entry before this one, and the tie between them. */
  from: number
  kind: string
  weight: number
}

export interface Passage {
  text: string
  /** Where it begins in the content, and how long the whole content is. */
  start: number
  contentLength: number
}

export interface MemoryItem {
  id: number
  headline: string
  /** There when asked for with `detail: 'full'`, when authoritative, and on the entry an `expand` opened. */
  content?: string
  /** What matched, with `detail: 'matching'`. Missing when the words of the query are not in the content. */
  passage?: Passage
  grade: Grade
  /** 0 to 1: how much of the query's words the entry holds, a rare word counting for more. It says nothing of meaning. */
  score?: number
  /** 0 to 1, by place among what the words matched, or by nearness in meaning. 0 for what a tie or a subject brought. */
  relevance: number
  /** 0 to 1: how well it is still remembered. */
  retrievability: number
  /** How many ties it has. */
  degree: number
  metadata?: Record<string, string>
  occurrence?: string
  validity?: Validity
  /** What a writer said this entry has to do with others of the same recall. */
  links?: { to: number; kind: string }[]
  /** Goes up when the entry itself changes, never because it was read. */
  revision: number
  reach?: Reach
}

export interface MemoryRecall {
  items: MemoryItem[]
}

export interface WalkOptions {
  /** How many of what the last step found to open next: 3 when left out. */
  seedsPerStep?: number
  /** How many ties away each of them is opened: 1 when left out. */
  hops?: number
  /** The most entries to hold: twice what the recall returned when left out. */
  maxItems?: number
  /** Chooses what to open next in place of the first few found. What you choose is remembered better for it. */
  choose?: (step: WalkStep) => Iterable<MemoryItem>
}

export interface WalkStep {
  /** 1 is the recall itself. */
  number: number
  /** All that is held so far, and what this step added. */
  items: MemoryItem[]
  newItems: MemoryItem[]
  /** How many entries held as headlines this step opened. */
  opened: number
}

/** An entry a write may be a new version of, for the writer to confirm. */
export interface UpdateCandidate {
  item: MemoryItem
  byWords: boolean
  byMeaning: boolean
}

export interface MemoryCounts {
  entries: number
  authoritative: number
  /** Faded so far that `prune` is about them. */
  faded: number
  links: number
  subjects: number
}

export interface Embedder {
  /**
   * The name of the model. Vectors of two models cannot be compared, so change it whenever the model changes; then `reindex`
   * embeds again what is stored.
   */
  model: string
  /** Turns each text into a vector. Some models take what is stored and what is asked differently. */
  embed: (texts: string[], role: 'document' | 'query') => Promise<ArrayLike<number>[]>
}

/** Has a language model answer, in words. */
export type Ask = (prompt: { system: string; user: string }) => Promise<string>
