/** `associative` competes and fades; `authoritative` never fades, and is always returned whole. */
export type Grade = 'associative' | 'authoritative'

export interface MemoryWrite {
  /** Whose memory this is. Nothing is ever read, linked or superseded across two of them. */
  taskKey: string
  /** A division inside the task, such as a topic or a conversation. */
  scope: string
  /** The words. The same words in the same scope are one entry, and writing them again refreshes it. */
  content: string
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
  /** Reads from the entry to its target, such as `reminds-of`. */
  kind: string
  symmetric?: boolean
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

export interface MemoryQuery {
  taskKey: string
  /** Every scope of the task when left out. */
  scope?: string
  /** What was used or written last when left out. */
  query?: string
  /** 10 when left out. */
  limit?: number
  /** `headline` when left out: a recall is a cheap index, and `expand` opens an entry. */
  detail?: 'headline' | 'full'
  /** `current` when left out. */
  validity?: Reading
  lens?: Lens
}

export interface ExpandOptions {
  /** How many ties away to go: 1 when left out, 2 at most. */
  hops?: number
  detail?: 'headline' | 'full'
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

export interface MemoryItem {
  id: number
  headline: string
  /** There when asked for with `detail: 'full'`, when authoritative, and on the entry an `expand` opened. */
  content?: string
  grade: Grade
  /** 0 to 1, by place among what the query matched. 0 for what a tie brought. */
  relevance: number
  /** 0 to 1: how well it is still remembered. */
  retrievability: number
  /** How many ties it has. */
  degree: number
  metadata?: Record<string, string>
  validity?: Validity
  /** Goes up when the entry itself changes, never because it was read. */
  revision: number
  reach?: Reach
}

export interface MemoryRecall {
  items: MemoryItem[]
}
